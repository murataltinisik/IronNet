using IronNet.Core.Interfaces;

namespace IronNet.Web.UserAgent;

public class UserAgentService : IUserAgentService
{
    public string? GetDeviceType(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;

        if (userAgent.Contains("Mobile", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("Android", StringComparison.OrdinalIgnoreCase) && userAgent.Contains("Mobile", StringComparison.OrdinalIgnoreCase))
            return "Mobile";

        if (userAgent.Contains("iPad", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("Tablet", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("Android", StringComparison.OrdinalIgnoreCase) && !userAgent.Contains("Mobile", StringComparison.OrdinalIgnoreCase))
            return "Tablet";

        return "Desktop";
    }

    public string? GetBrowser(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;

        // Order matters — Edge and Opera both contain "Chrome", so check them first.
        if (userAgent.Contains("Edg/", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (userAgent.Contains("OPR/", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("Opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
        if (userAgent.Contains("Chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        // Safari must come after Chrome since Chrome's UA also contains "Safari".
        if (userAgent.Contains("Safari", StringComparison.OrdinalIgnoreCase)) return "Safari";
        if (userAgent.Contains("Firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (userAgent.Contains("MSIE", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("Trident", StringComparison.OrdinalIgnoreCase)) return "Internet Explorer";

        return "Unknown";
    }

    public string? GetOperatingSystem(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;

        if (userAgent.Contains("Windows NT", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (userAgent.Contains("Android", StringComparison.OrdinalIgnoreCase)) return "Android";
        // iOS check must come before macOS since iPad/iPhone UA strings also contain "Mac".
        if (userAgent.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
            userAgent.Contains("iPad", StringComparison.OrdinalIgnoreCase)) return "iOS";
        if (userAgent.Contains("Mac OS", StringComparison.OrdinalIgnoreCase)) return "macOS";
        if (userAgent.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return "Linux";

        return "Unknown";
    }
}