using IronNet.Core.Options;
namespace IronNet.Caching.Redis;

/// <summary>Bound from "IronNet:Services:Redis".</summary>
public class RedisOptions : IValidatedOptions
{
    /// <summary>Name of the connection string in "ConnectionStrings".</summary>
    public string ConnectionStringName { get; set; } = "RedisServer";

    /// <summary>
    /// Prepended to every key, e.g. "shop:". Set it when several applications
    /// (or environments) share one Redis, otherwise their keys collide and
    /// one app's RemoveByPrefix deletes another's data.
    /// </summary>
    public string KeyPrefix { get; set; } = string.Empty;

    /// <summary>
    /// How long RememberAsync waits for another request that is already
    /// computing the same key before computing it itself.
    /// </summary>
    public int StampedeWaitMilliseconds { get; set; } = 5000;

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(ConnectionStringName, "ConnectionStringName")
        .AtLeast(StampedeWaitMilliseconds, 0, "StampedeWaitMilliseconds");
}
