namespace IronNet.Core.Interfaces;

public interface IUserAgentService
{
    // Parses the device type from the User-Agent header (e.g. Desktop, Mobile, Tablet).
    string? GetDeviceType(string? userAgent);

    // Parses the browser name from the User-Agent header (e.g. Chrome, Safari, Firefox).
    string? GetBrowser(string? userAgent);

    // Parses the operating system from the User-Agent header (e.g. Windows, macOS, Android).
    string? GetOperatingSystem(string? userAgent);
}