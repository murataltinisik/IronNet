<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Web

## Registration

- `void AddIronNetWeb(this IServiceCollection services)`: Registers the HTTP-context services (IP, cookies, headers, user agent, current user, API key context) with default options.
- `void AddIronNetWeb(this IServiceCollection services, IConfiguration configuration)`: Same as `AddIronNetWeb`, and binds the options from configuration: "IronNet:Services:Proxy" (trusted proxies), "IronNet:Services:Cookie", "IronNet:Services:Claims" and "IronNet:Services:Preconditions" (If-Match).
