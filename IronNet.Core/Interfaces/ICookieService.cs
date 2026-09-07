namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for reading, writing, and removing HTTP cookies.
/// Implementations depend on the current HTTP request/response context,
/// making this service only usable within a web request pipeline.
/// </summary>
public interface ICookieService
{
    /// <summary>
    /// Retrieves the value of the cookie with the given key, or <c>null</c>
    /// if no such cookie exists.
    /// </summary>
    string? Get(string key);

    /// <summary>
    /// Sets a cookie with the given key and value, optionally expiring
    /// after the specified duration. If no expiration is provided, the
    /// cookie is treated as a session cookie (removed when the browser closes).
    /// </summary>
    void Set(string key, string value, TimeSpan? expiration = null);

    /// <summary>
    /// Removes the cookie with the given key, if it exists.
    /// </summary>
    void Remove(string key);

    /// <summary>
    /// Determines whether a cookie with the given key exists.
    /// </summary>
    bool Has(string key);
}