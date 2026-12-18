using IronNet.Core.Options;
namespace IronNet.Storage;

/// <summary>Bound from "IronNet:Services:Storage".</summary>
public class StorageOptions : IValidatedOptions
{
    /// <summary>Root folder for every stored file. Nothing outside it can be read, written or deleted.</summary>
    public string RootPath { get; set; } = "wwwroot/uploads";

    /// <summary>
    /// true: files keep their extension ("a.png"). false: the extension is
    /// masked ("a__png") so a file under a statically served folder is never
    /// executed or rendered by the web server.
    /// </summary>
    public bool IsSaveWithExtension { get; set; } = true;

    /// <summary>Largest accepted file in bytes; 0 = no limit. Default 10 MB.</summary>
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>
    /// When not empty, only these extensions are accepted (without the dot,
    /// case-insensitive), e.g. ["jpg", "png", "pdf"]. Prefer an allow-list
    /// for every upload endpoint.
    /// </summary>
    public string[] AllowedExtensions { get; set; } = [];

    /// <summary>
    /// Always rejected, even when listed in AllowedExtensions: files a web
    /// server or browser may execute (server scripts, executables, HTML/SVG
    /// that run script in the site's origin). Replace the list in
    /// configuration if one of them must really be accepted.
    /// </summary>
    public string[] BlockedExtensions { get; set; } =
    [
        "exe", "dll", "com", "bat", "cmd", "msi", "ps1", "sh", "cgi", "pl", "py",
        "php", "phtml", "php3", "php4", "php5", "asp", "aspx", "ashx", "asmx", "axd", "cshtml", "jsp",
        "html", "htm", "xhtml", "shtml", "svg", "js", "mjs", "hta", "config"
    ];

    /// <summary>
    /// Check the first bytes of every upload against its extension (a PNG
    /// must start like a PNG) and refuse executables under any name.
    /// </summary>
    public bool VerifyFileContent { get; set; } = true;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(RootPath, "RootPath")
        .AtLeast(MaxFileSizeBytes, 1, "MaxFileSizeBytes");
}
