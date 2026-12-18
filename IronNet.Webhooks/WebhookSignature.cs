using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace IronNet.Webhooks;

/// <summary>
/// The signature scheme of IronNet webhooks, in the widely used
/// "t=timestamp,v1=hmac" form:
/// <c>X-Webhook-Signature: t=1767225600,v1=5f2b…</c>, where v1 is
/// hex(HMAC-SHA256(secret, "{t}.{raw body}")). The timestamp is signed too,
/// so an attacker who captured a request cannot replay it after the
/// tolerance window. Several v1 values may be present while a secret is rotated.
/// </summary>
public static class WebhookSignature
{
    public const string HeaderName = "X-Webhook-Signature";

    /// <summary>Builds the header value for <paramref name="payload"/>.</summary>
    public static string Create(string payload, string secret, DateTimeOffset timestamp)
    {
        long t = timestamp.ToUnixTimeSeconds();
        return $"t={t},v1={Compute(payload, secret, t)}";
    }

    /// <summary>
    /// True when <paramref name="header"/> carries a valid signature by any of
    /// <paramref name="secrets"/> and its timestamp is within
    /// <paramref name="tolerance"/> of <paramref name="now"/>.
    /// </summary>
    public static bool Verify(string payload, string? header, IEnumerable<string> secrets, DateTimeOffset now, TimeSpan tolerance)
    {
        if (string.IsNullOrWhiteSpace(header)) return false;

        long? timestamp = null;
        var signatures = new List<string>();

        foreach (string part in header.Split(','))
        {
            string[] pair = part.Trim().Split('=', 2);
            if (pair.Length != 2) continue;

            if (pair[0] == "t" && long.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out long t)) timestamp = t;
            else if (pair[0] == "v1") signatures.Add(pair[1]);
        }

        if (timestamp is null || signatures.Count == 0) return false;
        if (Math.Abs(now.ToUnixTimeSeconds() - timestamp.Value) > tolerance.TotalSeconds) return false;

        foreach (string secret in secrets.Where(s => !string.IsNullOrEmpty(s)))
        {
            byte[] expected = Encoding.ASCII.GetBytes(Compute(payload, secret, timestamp.Value));
            foreach (string signature in signatures)
            {
                if (CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(signature.ToLowerInvariant())))
                    return true;
            }
        }

        return false;
    }

    private static string Compute(string payload, string secret, long timestamp)
    {
        byte[] mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        return Convert.ToHexStringLower(mac);
    }
}
