using IronNet.Core.Options;
namespace IronNet.Security.Hashing;

/// <summary>
/// Argon2id cost parameters, bound from "IronNet:Services:Hashing".
/// Raising them later is safe: stored hashes carry their own parameters,
/// and IHashService.NeedsRehash tells the login handler to upgrade a hash.
/// </summary>
public class HashingOptions : IValidatedOptions
{
    /// <summary>Memory per hash in KiB. 65536 = 64 MB (OWASP minimum is 19 MB).</summary>
    public int MemorySizeKb { get; set; } = 65536;

    /// <summary>Passes over the memory.</summary>
    public int Iterations { get; set; } = 4;

    /// <summary>Threads used by one hash.</summary>
    public int DegreeOfParallelism { get; set; } = 4;

    /// <summary>
    /// How many hashes may run at the same time in this process. Each one
    /// takes MemorySizeKb of RAM and several cores, so a burst of logins (or
    /// a login flood) would otherwise exhaust memory. Extra callers wait.
    /// 0 = number of CPU cores.
    /// </summary>
    public int MaxConcurrentHashes { get; set; }

    /// <summary>Checked at startup; see IValidatedOptions.</summary>
    public IEnumerable<string> Validate() => new OptionErrors()
        .AtLeast(MemorySizeKb, 8192, "MemorySizeKb")
        .AtLeast(Iterations, 1, "Iterations")
        .AtLeast(DegreeOfParallelism, 1, "DegreeOfParallelism")
        .AtLeast(MaxConcurrentHashes, 0, "MaxConcurrentHashes");
}
