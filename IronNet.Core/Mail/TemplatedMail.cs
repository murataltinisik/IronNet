namespace IronNet.Core.Mail;

/// <summary>A mail built from a template file and a model (see ITemplatedMailService).</summary>
public class TemplatedMail
{
    public List<string> To { get; set; } = [];
    public List<string> Cc { get; set; } = [];
    public List<string> Bcc { get; set; } = [];

    /// <summary>The template's file name without extension, e.g. "PasswordReset".</summary>
    public string Template { get; set; } = string.Empty;

    /// <summary>
    /// Values the template reads ({{ Name }}, {{#each Items}}). Serialized to
    /// JSON, so anonymous objects, records and dictionaries all work.
    /// </summary>
    public object? Model { get; set; }

    /// <summary>The recipient's language ("tr"); null uses the default language.</summary>
    public string? Language { get; set; }
}

/// <summary>The output of a rendered template.</summary>
public sealed record RenderedMail(string Subject, string HtmlBody, string TextBody);
