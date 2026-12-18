using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using IronNet.Core.Exceptions;

namespace IronNet.Core.Querying;

/// <summary>
/// Turns a filter string into a LINQ predicate. Grammar (keywords are case-insensitive):
/// <code>
/// expression := and ("or" and)*
/// and        := unary ("and" unary)*
/// unary      := "not" unary | "(" expression ")" | comparison
/// comparison := field op value | field "in" "(" value ("," value)* ")"
/// op         := eq | ne | gt | ge | lt | le | contains | startswith | endswith
/// value      := 'text' ('' escapes a quote) | number | true | false | null
/// </code>
/// Example: <c>status eq 'Active' and (total ge 100 or customer contains 'ltd')</c>.
/// Values are converted to the field's type (dates and GUIDs as text, enums
/// by name or number) and sent to the database as parameters, never as SQL text.
/// </summary>
internal sealed class FilterParser<T>
{
    private enum Kind { Identifier, Text, Number, LParen, RParen, Comma, End }

    private sealed record Token(Kind Kind, string Value, int Position);

    private static readonly MethodInfo StringContains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
    private static readonly MethodInfo StringStartsWith = typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;
    private static readonly MethodInfo StringEndsWith = typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!;
    private static readonly MethodInfo StringCompare = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;

    private readonly List<Token> _tokens;
    private readonly QueryFields<T> _fields;
    private readonly ParameterExpression _parameter = Expression.Parameter(typeof(T), "x");
    private int _index;
    private int _conditions;
    private int _depth;

    private FilterParser(List<Token> tokens, QueryFields<T> fields)
    {
        _tokens = tokens;
        _fields = fields;
    }

    public static Expression<Func<T, bool>> Parse(string filter, QueryFields<T> fields)
    {
        if (filter.Length > fields.MaxFilterLength)
            throw new InvalidFilterException($"The filter is longer than {fields.MaxFilterLength} characters.");

        var parser = new FilterParser<T>(Tokenize(filter), fields);
        Expression body = parser.ParseOr();
        if (parser.Current.Kind != Kind.End)
            throw parser.Error($"Unexpected '{parser.Current.Value}'");

        return Expression.Lambda<Func<T, bool>>(body, parser._parameter);
    }

    private Token Current => _tokens[_index];

    private InvalidFilterException Error(string message, Token? token = null)
        => new($"{message} at position {(token ?? Current).Position}.");

    private bool AcceptKeyword(string keyword)
    {
        if (Current.Kind == Kind.Identifier && Current.Value.Equals(keyword, StringComparison.OrdinalIgnoreCase))
        {
            _index++;
            return true;
        }
        return false;
    }

    private Token Expect(Kind kind, string what)
    {
        if (Current.Kind != kind) throw Error($"Expected {what}");
        return _tokens[_index++];
    }

    private Expression ParseOr()
    {
        Expression left = ParseAnd();
        while (AcceptKeyword("or")) left = Expression.OrElse(left, ParseAnd());
        return left;
    }

    private Expression ParseAnd()
    {
        Expression left = ParseUnary();
        while (AcceptKeyword("and")) left = Expression.AndAlso(left, ParseUnary());
        return left;
    }

    private Expression ParseUnary()
    {
        if (AcceptKeyword("not")) return Expression.Not(ParseUnary());

        if (Current.Kind == Kind.LParen)
        {
            if (++_depth > 10) throw Error("Too many nested parentheses");
            _index++;
            Expression inner = ParseOr();
            Expect(Kind.RParen, "')'");
            _depth--;
            return inner;
        }

        return ParseComparison();
    }

    private Expression ParseComparison()
    {
        Token fieldToken = Expect(Kind.Identifier, "a field name");
        var field = _fields.Find(fieldToken.Value);
        if (field is not { CanFilter: true }) throw Error($"Filtering on '{fieldToken.Value}' is not allowed", fieldToken);

        if (++_conditions > _fields.MaxConditions)
            throw Error($"At most {_fields.MaxConditions} conditions are allowed", fieldToken);

        Expression member = new ParameterReplacer(field.Selector.Parameters[0], _parameter).Visit(field.Selector.Body);
        Type type = field.Type;

        Token opToken = Expect(Kind.Identifier, "an operator");
        string op = opToken.Value.ToLowerInvariant();

        if (op == "in")
        {
            Expect(Kind.LParen, "'('");
            var values = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
            do values.Add(ConvertValue(ParseValue(), type)); while (Current.Kind == Kind.Comma && ++_index > 0);
            Expect(Kind.RParen, "')'");

            return Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [type], Parameter(values, values.GetType()), member);
        }

        Token valueToken = Current;
        object? value = ConvertValue(ParseValue(), type);

        if (op is "contains" or "startswith" or "endswith")
        {
            if (type != typeof(string)) throw Error($"'{op}' works only on text fields", opToken);
            if (value is null) throw Error($"'{op}' needs a text value", valueToken);
            var method = op == "contains" ? StringContains : op == "startswith" ? StringStartsWith : StringEndsWith;
            return Expression.Call(member, method, Parameter(value, typeof(string)));
        }

        Expression constant = Parameter(value, type);

        if (type == typeof(string) && op is "gt" or "ge" or "lt" or "le")
        {
            // Strings have no > operator; compare through string.Compare, which EF translates.
            var compare = Expression.Call(StringCompare, member, constant);
            return Compare(op, compare, Expression.Constant(0), opToken);
        }

        return Compare(op, member, constant, opToken);
    }

    private Expression Compare(string op, Expression left, Expression right, Token opToken) => op switch
    {
        "eq" => Expression.Equal(left, right),
        "ne" => Expression.NotEqual(left, right),
        "gt" => Expression.GreaterThan(left, right),
        "ge" => Expression.GreaterThanOrEqual(left, right),
        "lt" => Expression.LessThan(left, right),
        "le" => Expression.LessThanOrEqual(left, right),
        _ => throw Error($"Unknown operator '{opToken.Value}'", opToken)
    };

    private (Kind Kind, string Value, Token Token) ParseValue()
    {
        Token token = Current;
        if (token.Kind is Kind.Text or Kind.Number) { _index++; return (token.Kind, token.Value, token); }
        if (token.Kind == Kind.Identifier && token.Value.ToLowerInvariant() is "true" or "false" or "null")
        {
            _index++;
            return (Kind.Identifier, token.Value.ToLowerInvariant(), token);
        }
        throw Error("Expected a value");
    }

    private object? ConvertValue((Kind Kind, string Value, Token Token) value, Type type)
    {
        Type target = Nullable.GetUnderlyingType(type) ?? type;
        bool nullable = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

        if (value is { Kind: Kind.Identifier, Value: "null" })
            return nullable ? null : throw Error("This field cannot be null", value.Token);

        try
        {
            if (target == typeof(string)) return value.Value;
            if (target == typeof(bool)) return value.Kind == Kind.Identifier ? value.Value == "true" : throw new FormatException();
            if (target == typeof(Guid)) return Guid.Parse(value.Value);
            if (target == typeof(DateTime)) return DateTime.Parse(value.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            if (target == typeof(DateTimeOffset)) return DateTimeOffset.Parse(value.Value, CultureInfo.InvariantCulture);
            if (target == typeof(DateOnly)) return DateOnly.Parse(value.Value, CultureInfo.InvariantCulture);
            if (target == typeof(TimeOnly)) return TimeOnly.Parse(value.Value, CultureInfo.InvariantCulture);
            if (target.IsEnum)
            {
                object parsed = Enum.Parse(target, value.Value, ignoreCase: true);
                return Enum.IsDefined(target, parsed) ? parsed : throw new FormatException();
            }
            if (value.Kind != Kind.Number) throw new FormatException();
            return Convert.ChangeType(value.Value, target, CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException or InvalidCastException)
        {
            throw Error($"'{value.Value}' is not a valid {target.Name}", value.Token);
        }
    }

    /// <summary>
    /// A captured value instead of a literal, so EF sends it as a SQL
    /// parameter: the query plan is reused and the value is never part of the SQL text.
    /// </summary>
    private static Expression Parameter(object? value, Type type)
    {
        var holder = Activator.CreateInstance(typeof(ValueHolder<>).MakeGenericType(type), value)!;
        return Expression.Property(Expression.Constant(holder), "Value");
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        int i = 0;

        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            int start = i;
            if (c == '(') { tokens.Add(new Token(Kind.LParen, "(", i++)); continue; }
            if (c == ')') { tokens.Add(new Token(Kind.RParen, ")", i++)); continue; }
            if (c == ',') { tokens.Add(new Token(Kind.Comma, ",", i++)); continue; }

            if (c == '\'')
            {
                var builder = new System.Text.StringBuilder();
                i++;
                while (true)
                {
                    if (i >= text.Length) throw new InvalidFilterException($"Unterminated text starting at position {start}.");
                    if (text[i] == '\'')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '\'') { builder.Append('\''); i += 2; continue; }
                        i++;
                        break;
                    }
                    builder.Append(text[i++]);
                }
                tokens.Add(new Token(Kind.Text, builder.ToString(), start));
                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                i++;
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.')) i++;
                tokens.Add(new Token(Kind.Number, text[start..i], start));
                continue;
            }

            if (char.IsAsciiLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '_' or '.')) i++;
                tokens.Add(new Token(Kind.Identifier, text[start..i], start));
                continue;
            }

            throw new InvalidFilterException($"Unexpected character '{c}' at position {i}.");
        }

        tokens.Add(new Token(Kind.End, "end of filter", text.Length));
        return tokens;
    }
}

/// <summary>Holds a filter value so it reaches the database as a parameter (outside the generic parser on purpose: a nested class would also be generic over T).</summary>
internal sealed class ValueHolder<TValue>(TValue value)
{
    public TValue Value { get; } = value;
}

/// <summary>Swaps one lambda parameter for another so expressions can be combined.</summary>
internal sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
}
