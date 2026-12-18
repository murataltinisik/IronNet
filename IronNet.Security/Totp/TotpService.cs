using System.Security.Cryptography;
using System.Text;
using IronNet.Core.Interfaces;

namespace IronNet.Security.Totp;

/// <summary>
/// RFC 6238 TOTP with the parameters every authenticator app supports:
/// HMAC-SHA1, 6 digits, 30-second steps.
/// </summary>
public class TotpService : ITotpService
{
    private const int Digits = 6;
    private const int StepSeconds = 30;
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public string GenerateSecret(int byteLength = 20)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(byteLength, 10);
        return ToBase32(RandomNumberGenerator.GetBytes(byteLength));
    }

    public string GenerateCode(string base32Secret, DateTimeOffset? timestamp = null)
        => ComputeCode(FromBase32(base32Secret), StepOf(timestamp ?? DateTimeOffset.UtcNow));

    public bool Verify(string base32Secret, string code, int allowedDriftSteps = 1, DateTimeOffset? timestamp = null)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;

        string typed = code.Replace(" ", string.Empty);
        if (typed.Length != Digits || !typed.All(char.IsAsciiDigit)) return false;

        byte[] key = FromBase32(base32Secret);
        long now = StepOf(timestamp ?? DateTimeOffset.UtcNow);
        byte[] typedBytes = Encoding.ASCII.GetBytes(typed);
        bool match = false;

        // Every step is checked (no early exit) so timing does not reveal which one matched.
        for (long step = now - allowedDriftSteps; step <= now + allowedDriftSteps; step++)
        {
            byte[] expected = Encoding.ASCII.GetBytes(ComputeCode(key, step));
            match |= CryptographicOperations.FixedTimeEquals(expected, typedBytes);
        }

        return match;
    }

    public string GetProvisioningUri(string issuer, string accountName, string base32Secret)
    {
        string label = Uri.EscapeDataString($"{issuer}:{accountName}");
        return $"otpauth://totp/{label}?secret={base32Secret}&issuer={Uri.EscapeDataString(issuer)}" +
               $"&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }

    private static long StepOf(DateTimeOffset time) => time.ToUnixTimeSeconds() / StepSeconds;

    private static string ComputeCode(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        for (int i = 7; i >= 0; i--)
        {
            counter[i] = (byte)(step & 0xFF);
            step >>= 8;
        }

        byte[] hash = HMACSHA1.HashData(key, counter);

        // Dynamic truncation (RFC 4226 section 5.3).
        int offset = hash[^1] & 0x0F;
        int binary = ((hash[offset] & 0x7F) << 24)
                     | (hash[offset + 1] << 16)
                     | (hash[offset + 2] << 8)
                     | hash[offset + 3];

        return (binary % 1_000_000).ToString("D6");
    }

    private static string ToBase32(byte[] data)
    {
        var builder = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;

        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                builder.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0) builder.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        return builder.ToString();
    }

    private static byte[] FromBase32(string value)
    {
        string clean = value.Trim().TrimEnd('=').Replace(" ", string.Empty).ToUpperInvariant();
        var output = new List<byte>(clean.Length * 5 / 8);
        int buffer = 0, bits = 0;

        foreach (char c in clean)
        {
            int index = Base32Alphabet.IndexOf(c);
            if (index < 0) throw new FormatException("The TOTP secret is not valid Base32.");

            buffer = (buffer << 5) | index;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }

        return output.ToArray();
    }
}
