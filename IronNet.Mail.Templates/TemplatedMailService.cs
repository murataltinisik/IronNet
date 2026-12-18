using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.Mail;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IronNet.Mail.Templates;

/// <summary>
/// Loads templates from disk, renders them and sends through IMailService.
/// Lookup: the requested language, then the default language. The subject is
/// the template's first line when it starts with "Subject:", otherwise its
/// &lt;title&gt;. The plain-text part is <c>{Template}.txt</c> when present,
/// otherwise derived from the HTML.
/// </summary>
public sealed partial class TemplatedMailService : ITemplatedMailService
{
    private static readonly ConcurrentDictionary<string, (DateTime Modified, MailTemplate Template)> Cache = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly MailTemplateOptions _options;
    private readonly IServiceProvider _services;
    private readonly string _root;

    public TemplatedMailService(IOptions<MailTemplateOptions> options, IServiceProvider services)
    {
        _options = options.Value;
        _services = services;
        _root = Path.GetFullPath(_options.TemplatesPath);
    }

    public async Task<RenderedMail> RenderAsync(string template, object? model, string? language = null, CancellationToken cancellationToken = default)
    {
        if (!SafeName().IsMatch(template)) throw new ArgumentException($"Invalid template name '{template}'.", nameof(template));

        string lang = ResolveLanguage(template, language);
        JsonElement data = BuildModel(model);

        string html = (await LoadAsync(Path.Combine(_root, lang, template + ".html"), cancellationToken))!.Render(data);

        string subject;
        var subjectLine = SubjectLine().Match(html);
        if (subjectLine.Success)
        {
            subject = WebUtility.HtmlDecode(subjectLine.Groups[1].Value.Trim());
            html = html[(subjectLine.Index + subjectLine.Length)..];
        }
        else
        {
            var title = TitleTag().Match(html);
            subject = title.Success ? WebUtility.HtmlDecode(title.Groups[1].Value.Trim()) : template;
        }

        string body = html.Trim();
        if (await LoadAsync(Path.Combine(_root, lang, _options.LayoutName + ".html"), cancellationToken) is { } layout)
        {
            // The layout gets the same model plus the rendered body and subject.
            var layoutModel = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
            {
                ["body"] = body,
                ["subject"] = subject,
                ["model"] = data,
                ["App"] = _options.Globals
            }, Json);
            body = layout.Render(Merge(layoutModel, data));
        }

        string text = await LoadAsync(Path.Combine(_root, lang, template + ".txt"), cancellationToken) is { } textTemplate
            ? textTemplate.Render(data).Trim()
            : HtmlToText(html);

        return new RenderedMail(subject, body, text);
    }

    public async Task SendAsync(TemplatedMail mail, CancellationToken cancellationToken = default)
    {
        if (mail.To.Count == 0) throw new ArgumentException("A templated mail needs at least one recipient.", nameof(mail));

        var rendered = await RenderAsync(mail.Template, mail.Model, mail.Language, cancellationToken);
        var mailService = _services.GetRequiredService<IMailService>();

        await mailService.SendAsync(new SmtpMailMessage
        {
            To = mail.To,
            Cc = mail.Cc,
            Bcc = mail.Bcc,
            Subject = rendered.Subject,
            Body = rendered.HtmlBody,
            TextBody = rendered.TextBody,
            IsHtml = true
        }, cancellationToken);
    }

    public async Task<Guid> QueueAsync(TemplatedMail mail, DateTimeOffset? sendAt = null, CancellationToken cancellationToken = default)
    {
        var queue = _services.GetService<IBackgroundJobQueue>()
                    ?? throw new InvalidOperationException("Queued mail needs background jobs: call services.AddIronNetBackgroundJobs(...).");

        // Validate now, not minutes later in a job nobody watches.
        ResolveLanguage(mail.Template, mail.Language);

        var job = new SendTemplatedMailJob
        {
            To = mail.To,
            Cc = mail.Cc,
            Bcc = mail.Bcc,
            Template = mail.Template,
            Language = mail.Language,
            ModelJson = mail.Model is null ? null : JsonSerializer.Serialize(mail.Model, mail.Model.GetType(), Json)
        };

        return await queue.EnqueueAsync(job, sendAt, cancellationToken);
    }

    private string ResolveLanguage(string template, string? language)
    {
        foreach (string? candidate in new[] { language, language?.Split('-')[0], _options.DefaultLanguage })
        {
            if (string.IsNullOrWhiteSpace(candidate) || !SafeName().IsMatch(candidate)) continue;
            if (File.Exists(Path.Combine(_root, candidate, template + ".html"))) return candidate;
        }

        throw new FileNotFoundException($"Mail template '{template}' was not found for language '{language ?? _options.DefaultLanguage}' under '{_root}'.");
    }

    private JsonElement BuildModel(object? model)
    {
        JsonElement data = model switch
        {
            null => JsonSerializer.SerializeToElement(new { }, Json),
            JsonElement element => element,
            _ => JsonSerializer.SerializeToElement(model, model.GetType(), Json)
        };

        return Merge(data, JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["App"] = _options.Globals }, Json));
    }

    /// <summary>Adds the properties of <paramref name="extra"/> to <paramref name="data"/> (data wins on conflicts).</summary>
    private static JsonElement Merge(JsonElement data, JsonElement extra)
    {
        if (data.ValueKind != JsonValueKind.Object) return extra;

        var merged = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in extra.EnumerateObject()) merged[p.Name] = p.Value;
        foreach (var p in data.EnumerateObject()) merged[p.Name] = p.Value;
        return JsonSerializer.SerializeToElement(merged, Json);
    }

    private async Task<MailTemplate?> LoadAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return null;

        DateTime modified = File.GetLastWriteTimeUtc(path);
        if (_options.CacheTemplates && Cache.TryGetValue(path, out var cached) && cached.Modified == modified)
            return cached.Template;

        var template = MailTemplate.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        if (_options.CacheTemplates) Cache[path] = (modified, template);
        return template;
    }

    /// <summary>Readable plain text from HTML: links keep their URL, blocks become lines.</summary>
    public static string HtmlToText(string html)
    {
        string text = StyleOrScript().Replace(html, string.Empty);
        text = TitleTag().Replace(text, string.Empty);
        text = Link().Replace(text, m => $"{m.Groups[2].Value} ({m.Groups[1].Value})");
        text = BlockEnd().Replace(text, "\n");
        text = Tag().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        text = SpaceRun().Replace(text, " ");
        text = BlankLines().Replace(text, "\n\n");
        return string.Join('\n', text.Split('\n').Select(l => l.Trim())).Trim();
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}$")] private static partial Regex SafeName();
    [GeneratedRegex(@"^\s*Subject:(.*)\r?\n", RegexOptions.IgnoreCase)] private static partial Regex SubjectLine();
    [GeneratedRegex(@"<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex TitleTag();
    [GeneratedRegex(@"<(style|script)\b.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex StyleOrScript();
    [GeneratedRegex(@"<a\b[^>]*href=""([^""]*)""[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex Link();
    [GeneratedRegex(@"<br\s*/?>|</(p|div|h[1-6]|li|tr)>", RegexOptions.IgnoreCase)] private static partial Regex BlockEnd();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();
    [GeneratedRegex(@"[ \t]+")] private static partial Regex SpaceRun();
    [GeneratedRegex(@"\n\s*\n\s*\n+")] private static partial Regex BlankLines();
}
