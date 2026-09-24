using IronNet.Core.Interfaces;
using Microsoft.AspNetCore.Http;

namespace IronNet.Web.Header;

public class HttpHeaderService : IHttpHeaderService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpHeaderService(IHttpContextAccessor httpContextAccessor)
        => _httpContextAccessor = httpContextAccessor;

    public string? GetHeader(string name)
        => _httpContextAccessor.HttpContext?.Request.Headers[name].FirstOrDefault();
}