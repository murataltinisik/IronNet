using System.Buffers.Binary;
using System.Formats.Cbor;
using System.Security.Cryptography;

namespace IronNet.Authentication.Passkeys;

/// <summary>Parsing and signature checks of WebAuthn structures.</summary>
internal static class WebAuthn
{
    public const byte UserPresent = 0x01;
    public const byte UserVerified = 0x04;
    public const byte BackupState = 0x10;
    public const byte AttestedData = 0x40;

    public sealed record AuthenticatorData(byte[] RpIdHash, byte Flags, uint SignCount, byte[]? CredentialId, byte[]? PublicKey);

    public static AuthenticatorData ParseAuthenticatorData(byte[] data)
    {
        if (data.Length < 37) throw Invalid();
        byte flags = data[32];
        uint count = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(33, 4));
        if ((flags & AttestedData) == 0) return new(data[..32], flags, count, null, null);

        // aaguid (16) | credential id length (2) | credential id | COSE key (CBOR) | extensions
        if (data.Length < 55) throw Invalid();
        int idLength = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(53, 2));
        if (idLength is 0 or > 1023 || data.Length < 55 + idLength + 1) throw Invalid();
        byte[] credentialId = data[55..(55 + idLength)];

        var reader = new CborReader(data.AsMemory(55 + idLength), CborConformanceMode.Lax);
        int start = 55 + idLength;
        reader.SkipValue();
        int keyLength = data.Length - start - reader.BytesRemaining;
        return new(data[..32], flags, count, credentialId, data[start..(start + keyLength)]);
    }

    /// <summary>Returns (fmt, authData) of an attestation object.</summary>
    public static byte[] AuthDataOfAttestation(byte[] attestationObject)
    {
        var reader = new CborReader(attestationObject, CborConformanceMode.Lax);
        int? entries = reader.ReadStartMap();
        byte[]? authData = null;
        for (int i = 0; entries is null ? reader.PeekState() != CborReaderState.EndMap : i < entries; i++)
        {
            string key = reader.ReadTextString();
            if (key == "authData") authData = reader.ReadByteString();
            else reader.SkipValue();
        }
        return authData ?? throw Invalid();
    }

    /// <summary>Supported keys: ES256 (P-256) and RS256. Throws for anything else.</summary>
    public static void EnsureSupported(byte[] coseKey) => Verify(coseKey, [], null);

    public static bool Verify(byte[] coseKey, byte[] data, byte[]? signature)
    {
        var key = ReadCoseKey(coseKey);
        switch (key.Alg)
        {
            case -7 when key.Kty == 2 && key.Crv == 1 && key.X is { Length: 32 } && key.Y is { Length: 32 }:
                using (var ecdsa = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key.X, Y = key.Y } }))
                    return signature is null || ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            case -257 when key.Kty == 3 && key.N is { Length: >= 256 } && key.E is not null:
                using (var rsa = RSA.Create(new RSAParameters { Modulus = key.N, Exponent = key.E }))
                    return signature is null || rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            default:
                throw new AuthenticationFailedException("This passkey type is not supported.");
        }
    }

    private sealed record CoseKey(int Kty, int Alg, int Crv, byte[]? X, byte[]? Y, byte[]? N, byte[]? E);

    private static CoseKey ReadCoseKey(byte[] cose)
    {
        try
        {
            var reader = new CborReader(cose, CborConformanceMode.Lax);
            int count = reader.ReadStartMap() ?? throw Invalid();
            int kty = 0, alg = 0, crv = 0;
            byte[]? x = null, y = null, n = null, e = null;
            for (int i = 0; i < count; i++)
            {
                int label = reader.ReadInt32();
                switch (label)
                {
                    case 1: kty = reader.ReadInt32(); break;
                    case 3: alg = reader.ReadInt32(); break;
                    // -1 is crv for EC2 and n for RSA.
                    case -1 when kty == 3: n = reader.ReadByteString(); break;
                    case -1: crv = reader.ReadInt32(); break;
                    case -2 when kty == 3: e = reader.ReadByteString(); break;
                    case -2: x = reader.ReadByteString(); break;
                    case -3: y = reader.ReadByteString(); break;
                    default: reader.SkipValue(); break;
                }
            }
            return new CoseKey(kty, alg, crv, x, y, n, e);
        }
        catch (CborContentException) { throw Invalid(); }
        catch (InvalidOperationException) { throw Invalid(); }
    }

    public static AuthenticationFailedException Invalid() => new("The passkey response is invalid.");
}
