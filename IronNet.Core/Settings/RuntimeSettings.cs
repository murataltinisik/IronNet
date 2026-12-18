using IronNet.Core.Exceptions;

namespace IronNet.Core.Settings;

/// <summary>
/// Configuration values changed while the application runs (an admin panel,
/// not a redeploy). Overrides are stored in the database and placed on top of
/// appsettings and environment variables, so <c>IConfiguration</c>,
/// <c>IOptionsMonitor&lt;T&gt;</c> and <c>IOptionsSnapshot&lt;T&gt;</c> see them;
/// a singleton <c>IOptions&lt;T&gt;</c> keeps its startup value.
/// </summary>
public interface IRuntimeSettings
{
    /// <summary>The effective value: the override if there is one, otherwise the configuration.</summary>
    string? Get(string key);

    /// <summary>The effective value converted to <typeparamref name="T"/>.</summary>
    T? Get<T>(string key, T? fallback = default);

    /// <summary>The overrides stored in the database, by configuration key.</summary>
    IReadOnlyDictionary<string, RuntimeSettingValue> Overrides { get; }

    /// <summary>
    /// Stores an override, or removes it when <paramref name="value"/> is null.
    /// The key must be allowed (AllowedKeys, never secrets), and options bound
    /// to that section must still be valid with the new value.
    /// </summary>
    Task SetAsync(string key, string? value, CancellationToken cancellationToken = default);

    /// <summary>Reads the overrides again (other instances changed them).</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);
}

public sealed record RuntimeSettingValue(string Value, DateTime UpdatedAt, string? UpdatedBy);

/// <summary>The key may not be changed at runtime (not allowed, or a secret). 400.</summary>
public class RuntimeSettingNotAllowedException(string message) : SafeException(message);

/// <summary>The value would make the options of that section invalid. 400.</summary>
public class RuntimeSettingInvalidException(string message, IReadOnlyList<string> errors) : SafeException(message)
{
    public IReadOnlyList<string> Errors { get; } = errors;
}
