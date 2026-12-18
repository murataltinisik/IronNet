using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Interfaces;
using Konscious.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace IronNet.Security.Hashing;

/// <summary>
/// Argon2id password hashing.
/// <para>
/// New hashes use the standard PHC string format,
/// <c>$argon2id$v=19$m=65536,t=4,p=4$&lt;salt&gt;$&lt;hash&gt;</c>, so the
/// parameters travel with the hash and can be raised over time. Hashes from
/// earlier versions (Base64 of salt|hash, m=64MB t=4 p=8) still verify and
/// are reported by <see cref="NeedsRehash"/>.
/// </para>
/// </summary>
public class HashService : IHashService
{
    private const int SaltSize = 16;
    private const int HashSize = 32;

    private const int LegacyMemorySize = 65536;
    private const int LegacyIterations = 4;
    private const int LegacyParallelism = 8;

    private readonly HashingOptions _options;
    private readonly SemaphoreSlim _concurrency;

    public HashService() : this(Microsoft.Extensions.Options.Options.Create(new HashingOptions())) { }

    public HashService(IOptions<HashingOptions> options)
    {
        _options = options.Value;
        int slots = _options.MaxConcurrentHashes > 0 ? _options.MaxConcurrentHashes : Environment.ProcessorCount;
        _concurrency = new SemaphoreSlim(slots, slots);
    }

    public string Hash(string value)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = ComputeHash(value, salt, _options.MemorySizeKb, _options.Iterations, _options.DegreeOfParallelism);

        return $"$argon2id$v=19$m={_options.MemorySizeKb},t={_options.Iterations},p={_options.DegreeOfParallelism}" +
               $"${ToPhcBase64(salt)}${ToPhcBase64(hash)}";
    }

    /// <summary>Returns false (never throws) for a malformed stored hash.</summary>
    public bool Verify(string value, string hash)
    {
        if (!TryParse(hash, out var parsed)) return false;

        byte[] computed = ComputeHash(value, parsed.Salt, parsed.Memory, parsed.Iterations, parsed.Parallelism, parsed.Hash.Length);
        return CryptographicOperations.FixedTimeEquals(parsed.Hash, computed);
    }

    public bool NeedsRehash(string hash)
    {
        if (!hash.StartsWith("$argon2id$", StringComparison.Ordinal)) return true;
        if (!TryParse(hash, out var parsed)) return true;

        return parsed.Memory < _options.MemorySizeKb
               || parsed.Iterations < _options.Iterations
               || parsed.Parallelism != _options.DegreeOfParallelism;
    }

    private byte[] ComputeHash(string value, byte[] salt, int memory, int iterations, int parallelism, int length = HashSize)
    {
        _concurrency.Wait();
        try
        {
            using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(value))
            {
                Salt = salt,
                DegreeOfParallelism = parallelism,
                MemorySize = memory,
                Iterations = iterations
            };

            return argon2.GetBytes(length);
        }
        finally
        {
            _concurrency.Release();
        }
    }

    private readonly record struct ParsedHash(byte[] Salt, byte[] Hash, int Memory, int Iterations, int Parallelism);

    private static bool TryParse(string stored, out ParsedHash parsed)
    {
        parsed = default;
        if (string.IsNullOrEmpty(stored)) return false;

        try
        {
            if (!stored.StartsWith('$'))
            {
                // Legacy: Base64(salt[16] | hash[32]) with fixed parameters.
                byte[] full = Convert.FromBase64String(stored);
                if (full.Length != SaltSize + HashSize) return false;

                parsed = new ParsedHash(full[..SaltSize], full[SaltSize..], LegacyMemorySize, LegacyIterations, LegacyParallelism);
                return true;
            }

            // $argon2id$v=19$m=..,t=..,p=..$salt$hash
            string[] parts = stored.Split('$');
            if (parts.Length != 6 || parts[1] != "argon2id") return false;

            int memory = 0, iterations = 0, parallelism = 0;
            foreach (string pair in parts[3].Split(','))
            {
                string[] kv = pair.Split('=');
                if (kv.Length != 2 || !int.TryParse(kv[1], out int number)) return false;
                switch (kv[0])
                {
                    case "m": memory = number; break;
                    case "t": iterations = number; break;
                    case "p": parallelism = number; break;
                }
            }

            if (memory <= 0 || iterations <= 0 || parallelism <= 0) return false;

            parsed = new ParsedHash(FromPhcBase64(parts[4]), FromPhcBase64(parts[5]), memory, iterations, parallelism);
            return parsed.Hash.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // PHC strings use Base64 without padding.
    private static string ToPhcBase64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private static byte[] FromPhcBase64(string value)
        => Convert.FromBase64String(value.PadRight(value.Length + (4 - value.Length % 4) % 4, '='));
}
