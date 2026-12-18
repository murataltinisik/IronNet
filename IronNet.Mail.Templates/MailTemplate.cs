using System.Net;
using System.Text;
using System.Text.Json;

namespace IronNet.Mail.Templates;

/// <summary>
/// A parsed template in a deliberately small, logic-less language (a
/// Mustache/Handlebars subset). Templates can only read values, never run
/// code, so a template edited by a non-developer cannot break or attack the
/// application.
/// <list type="bullet">
/// <item><c>{{ Name }}</c>, <c>{{ Order.Total }}</c> — HTML-encoded value (dotted paths, case-insensitive).</item>
/// <item><c>{{{ Html }}}</c> — the value unencoded; only for trusted HTML.</item>
/// <item><c>{{#if X}} … {{else}} … {{/if}}</c>, <c>{{#unless X}} … {{/unless}}</c> — false, null, 0, "" and [] are false.</item>
/// <item><c>{{#each Items}} {{ Name }} {{ @index }} {{ this }} {{/each}}</c> — loops; names resolve in the item first, then outside it.</item>
/// <item><c>{{! comment }}</c> — removed.</item>
/// </list>
/// </summary>
public sealed class MailTemplate
{
    private abstract record Node;
    private sealed record TextNode(string Text) : Node;
    private sealed record ValueNode(string Path, bool Encode) : Node;
    private sealed record IfNode(string Path, bool Negate, List<Node> Then, List<Node> Else) : Node;
    private sealed record EachNode(string Path, List<Node> Body) : Node;

    private readonly List<Node> _nodes;

    private MailTemplate(List<Node> nodes) => _nodes = nodes;

    /// <summary>Parses <paramref name="source"/>; throws FormatException with the position of a syntax error.</summary>
    public static MailTemplate Parse(string source)
    {
        int position = 0;
        var nodes = ParseBlock(source, ref position, endTag: null);
        return new MailTemplate(nodes);
    }

    /// <summary>Renders with <paramref name="model"/> (usually a JSON object).</summary>
    public string Render(JsonElement model)
    {
        var output = new StringBuilder();
        Write(_nodes, new Scope(model, null, -1), output);
        return output.ToString();
    }

    private static List<Node> ParseBlock(string source, ref int position, string? endTag)
    {
        var nodes = new List<Node>();
        List<Node>? elseNodes = null;
        var current = nodes;

        while (position < source.Length)
        {
            int open = source.IndexOf("{{", position, StringComparison.Ordinal);
            if (open < 0)
            {
                current.Add(new TextNode(source[position..]));
                position = source.Length;
                break;
            }

            if (open > position) current.Add(new TextNode(source[position..open]));

            bool triple = source.AsSpan(open).StartsWith("{{{");
            string closeToken = triple ? "}}}" : "}}";
            int close = source.IndexOf(closeToken, open + (triple ? 3 : 2), StringComparison.Ordinal);
            if (close < 0) throw new FormatException($"Unclosed '{{{{' at position {open}.");

            string tag = source[(open + (triple ? 3 : 2))..close].Trim();
            position = close + closeToken.Length;

            if (triple) { current.Add(new ValueNode(tag, Encode: false)); continue; }
            if (tag.StartsWith('!')) continue;

            if (tag.StartsWith("#if ") || tag.StartsWith("#unless "))
            {
                bool negate = tag.StartsWith("#unless ");
                string path = tag[(negate ? 8 : 4)..].Trim();
                string end = negate ? "/unless" : "/if";
                var block = ParseBlock(source, ref position, end);
                var (then, otherwise) = SplitElse(block);
                current.Add(new IfNode(path, negate, then, otherwise));
                continue;
            }

            if (tag.StartsWith("#each "))
            {
                current.Add(new EachNode(tag[6..].Trim(), ParseBlock(source, ref position, "/each")));
                continue;
            }

            if (tag == "else")
            {
                if (endTag != "/if" && endTag != "/unless") throw new FormatException($"'{{{{else}}}}' outside an if block at position {open}.");
                elseNodes = [];
                current.Add(new ElseMarker());
                current = elseNodes;
                continue;
            }

            if (tag.StartsWith('/'))
            {
                if (tag != endTag) throw new FormatException($"Unexpected '{{{{{tag}}}}}' at position {open}" + (endTag is null ? "." : $", expected '{{{{{endTag}}}}}'."));
                if (elseNodes is not null) nodes.AddRange(elseNodes);
                return nodes;
            }

            if (tag.StartsWith('#')) throw new FormatException($"Unknown block '{{{{{tag}}}}}' at position {open}.");

            current.Add(new ValueNode(tag, Encode: true));
        }

        if (endTag is not null) throw new FormatException($"Missing '{{{{{endTag}}}}}'.");
        return nodes;
    }

    private sealed record ElseMarker : Node;

    private static (List<Node> Then, List<Node> Else) SplitElse(List<Node> block)
    {
        int marker = block.FindIndex(n => n is ElseMarker);
        return marker < 0 ? (block, []) : (block[..marker], block[(marker + 1)..]);
    }

    private sealed record Scope(JsonElement Value, Scope? Parent, int Index);

    private static void Write(List<Node> nodes, Scope scope, StringBuilder output)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case TextNode text:
                    output.Append(text.Text);
                    break;

                case ValueNode value:
                    string rendered = ToText(Resolve(value.Path, scope));
                    output.Append(value.Encode ? WebUtility.HtmlEncode(rendered) : rendered);
                    break;

                case IfNode condition:
                    bool truthy = IsTruthy(Resolve(condition.Path, scope)) != condition.Negate;
                    Write(truthy ? condition.Then : condition.Else, scope, output);
                    break;

                case EachNode each:
                    if (Resolve(each.Path, scope) is { ValueKind: JsonValueKind.Array } array)
                    {
                        int index = 0;
                        foreach (var item in array.EnumerateArray())
                            Write(each.Body, new Scope(item, scope, index++), output);
                    }
                    break;
            }
        }
    }

    private static JsonElement? Resolve(string path, Scope scope)
    {
        if (path == "this" || path == ".") return scope.Value;
        if (path == "@index") return scope.Index >= 0 ? JsonDocument.Parse(scope.Index.ToString()).RootElement : null;
        if (path.StartsWith("this.")) path = path[5..];

        string[] parts = path.Split('.');

        // Inside a loop, names resolve on the item first and then outside it,
        // so {{ App.Name }} works within {{#each}} too.
        for (Scope? s = scope; s is not null; s = s.Parent)
        {
            if (TryWalk(s.Value, parts, out var found)) return found;
        }
        return null;
    }

    private static bool TryWalk(JsonElement start, string[] parts, out JsonElement result)
    {
        result = start;
        foreach (string part in parts)
        {
            if (result.ValueKind != JsonValueKind.Object) return false;

            bool matched = false;
            foreach (var property in result.EnumerateObject())
            {
                if (property.Name.Equals(part, StringComparison.OrdinalIgnoreCase))
                {
                    result = property.Value;
                    matched = true;
                    break;
                }
            }
            if (!matched) return false;
        }
        return true;
    }

    private static bool IsTruthy(JsonElement? value) => value switch
    {
        null => false,
        { ValueKind: JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined } => false,
        { ValueKind: JsonValueKind.String } v => v.GetString() is { Length: > 0 },
        { ValueKind: JsonValueKind.Number } v => v.GetDecimal() != 0,
        { ValueKind: JsonValueKind.Array } v => v.GetArrayLength() > 0,
        _ => true
    };

    private static string ToText(JsonElement? value) => value switch
    {
        null => string.Empty,
        { ValueKind: JsonValueKind.String } v => v.GetString() ?? string.Empty,
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => string.Empty,
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        { } v => v.GetRawText()
    };
}
