using IronNet.Core.Options;

namespace IronNet.Authentication.Passkeys;

/// <summary>Bound from "IronNet:Services:Passkeys".</summary>
public class PasskeyOptions : IValidatedOptions
{
    /// <summary>The site's domain ("example.com"); passkeys only work on it and its subdomains.</summary>
    public string RelyingPartyId { get; set; } = string.Empty;
    /// <summary>Shown by the browser and the password manager.</summary>
    public string RelyingPartyName { get; set; } = string.Empty;
    /// <summary>Exact origins of the client pages ("https://app.example.com").</summary>
    public List<string> Origins { get; set; } = [];
    /// <summary>"required": the authenticator must check PIN/biometrics; "preferred": when it can.</summary>
    public string UserVerification { get; set; } = "required";
    public int TimeoutSeconds { get; set; } = 300;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Required(RelyingPartyId, "RelyingPartyId")
        .Required(RelyingPartyName, "RelyingPartyName")
        .When(Origins.Count == 0, "Origins: at least one origin is required.")
        .When(UserVerification is not ("required" or "preferred" or "discouraged"), "UserVerification: required, preferred or discouraged.")
        .Between(TimeoutSeconds, 30, 1800, "TimeoutSeconds");
}

/// <summary>A registered passkey.</summary>
public class PasskeyCredential
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public byte[] CredentialId { get; set; } = [];
    /// <summary>COSE_Key as sent by the authenticator.</summary>
    public byte[] PublicKey { get; set; } = [];
    public uint SignCount { get; set; }
    /// <summary>Synced passkey (iCloud Keychain, Google Password Manager…).</summary>
    public bool BackedUp { get; set; }
    public string? Transports { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>PublicKeyCredential.toJSON() of navigator.credentials.create().</summary>
public sealed class PasskeyAttestation
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public AttestationData Response { get; set; } = new();

    public sealed class AttestationData
    {
        public string ClientDataJSON { get; set; } = string.Empty;
        public string AttestationObject { get; set; } = string.Empty;
        public List<string>? Transports { get; set; }
    }
}

/// <summary>PublicKeyCredential.toJSON() of navigator.credentials.get().</summary>
public sealed class PasskeyAssertion
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public AssertionData Response { get; set; } = new();

    public sealed class AssertionData
    {
        public string ClientDataJSON { get; set; } = string.Empty;
        public string AuthenticatorData { get; set; } = string.Empty;
        public string Signature { get; set; } = string.Empty;
        public string? UserHandle { get; set; }
    }
}

/// <summary>Result of a passkey login: the verified user and the credential used.</summary>
public sealed record PasskeyLoginResult(string UserId, Guid CredentialId);
