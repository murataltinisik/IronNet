using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Interfaces;
using Konscious.Security.Cryptography;

namespace IronNet.Security.Hashing;

/// <summary>
/// Provides secure password hashing and verification using Argon2id,
/// the Password Hashing Competition's winning algorithm and OWASP's
/// current recommended choice. Argon2id is memory-hard, making it
/// significantly more resistant to GPU/ASIC-accelerated brute-force
/// attacks than traditional algorithms like BCrypt or PBKDF2.
/// </summary>
public class HashService : IHashService
{
    // Degree of parallelism (number of threads). Higher values increase
    // resistance to parallel attacks but also increase CPU usage.
    private const int DegreeOfParallelism = 8;

    // Memory cost in KB. This is Argon2's defining feature — a higher
    // value makes GPU/ASIC attacks dramatically more expensive since
    // those architectures have limited fast memory per core.
    private const int MemorySize = 65536; // 64 MB

    // Number of iterations over the memory. Higher values increase
    // computation time, further slowing down brute-force attempts.
    private const int Iterations = 4;

    private const int SaltSize = 16;
    private const int HashSize = 32;

    public string Hash(string value)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = ComputeHash(value, salt);

        // Store salt + hash together so Verify can later extract both
        // without needing separate storage.
        byte[] result = new byte[SaltSize + HashSize];
        Buffer.BlockCopy(salt, 0, result, 0, SaltSize);
        Buffer.BlockCopy(hash, 0, result, SaltSize, HashSize);

        return Convert.ToBase64String(result);
    }

    public bool Verify(string value, string hash)
    {
        byte[] fullHash = Convert.FromBase64String(hash);

        byte[] salt = new byte[SaltSize];
        Buffer.BlockCopy(fullHash, 0, salt, 0, SaltSize);

        byte[] storedHash = new byte[HashSize];
        Buffer.BlockCopy(fullHash, SaltSize, storedHash, 0, HashSize);

        byte[] computedHash = ComputeHash(value, salt);

        // Constant-time comparison prevents timing attacks.
        return CryptographicOperations.FixedTimeEquals(storedHash, computedHash);
    }

    private static byte[] ComputeHash(string value, byte[] salt)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(value))
        {
            Salt = salt,
            DegreeOfParallelism = DegreeOfParallelism,
            MemorySize = MemorySize,
            Iterations = Iterations
        };

        return argon2.GetBytes(HashSize);
    }
}