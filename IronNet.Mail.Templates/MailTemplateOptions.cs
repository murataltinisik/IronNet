using IronNet.Core.Options;
namespace IronNet.Mail.Templates;

/// <summary>Bound from "IronNet:Services:MailTemplates".</summary>
public class MailTemplateOptions : IValidatedOptions
{
    /// <summary>
    /// Folder of the templates, relative to the app's working directory:
    /// <c>{TemplatesPath}/{language}/{Template}.html</c>, optional
    /// <c>{Template}.txt</c> for the plain-text part and <c>_layout.html</c>
    /// per language.
    /// </summary>
    public string TemplatesPath { get; set; } = "Templates/Mail";

    /// <summary>Used when no language is given or the template does not exist in the requested one.</summary>
    public string DefaultLanguage { get; set; } = "en";

    /// <summary>
    /// Layout file name (without .html) that wraps every template; it places
    /// the template with <c>{{{ body }}}</c>. Missing file = no layout.
    /// </summary>
    public string LayoutName { get; set; } = "_layout";

    /// <summary>
    /// Keep parsed templates in memory. Turn off in development to see file
    /// edits without a restart.
    /// </summary>
    public bool CacheTemplates { get; set; } = true;

    /// <summary>Values every template can read as {{ App.X }}: product name, support address, logo URL…</summary>
    public Dictionary<string, string> Globals { get; set; } = [];

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(TemplatesPath, "TemplatesPath")
        .Required(DefaultLanguage, "DefaultLanguage");
}
