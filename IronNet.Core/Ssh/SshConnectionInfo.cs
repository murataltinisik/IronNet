namespace IronNet.Core.Ssh;

/// <summary>
/// Represents the connection details for an SSH session, supplied by
/// the caller at the point of use rather than fixed in configuration.
/// <para>
/// Authentication: set <see cref="PrivateKey"/> to log in with a key (the
/// recommended way); <see cref="Password"/> may then be empty. When both are
/// given, the key is tried first and the password second.
/// </para>
/// <para>
/// Host verification: set <see cref="HostKeyFingerprint"/> to the server's
/// SHA-256 fingerprint (as printed by <c>ssh-keygen -lf</c>, e.g.
/// "SHA256:abc...") and connections to any other server are refused, which
/// stops man-in-the-middle attacks. Without it the first key presented is
/// accepted and a warning is logged.
/// </para>
/// </summary>
public record SshConnectionInfo(
    string Host,
    string Username,
    string Password,
    int Port = 22,
    int TimeoutInSeconds = 30
)
{
    /// <summary>Private key in OpenSSH/PEM format (the file's contents, not a path).</summary>
    public string? PrivateKey { get; init; }

    /// <summary>Passphrase of <see cref="PrivateKey"/>, if it is encrypted.</summary>
    public string? PrivateKeyPassphrase { get; init; }

    /// <summary>Expected server host key fingerprint, "SHA256:base64" form.</summary>
    public string? HostKeyFingerprint { get; init; }
}
