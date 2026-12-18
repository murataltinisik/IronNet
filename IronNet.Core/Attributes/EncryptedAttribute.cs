namespace IronNet.Core.Attributes;

/// <summary>
/// The string property is stored encrypted (AES-256-GCM through IEncryptionService)
/// and decrypted when read; code sees plain text. Each write produces different
/// ciphertext, so the column cannot be searched or indexed: add a
/// <see cref="BlindIndexAttribute"/> property next to it for equality lookups.
/// Turn on with <c>modelBuilder.ApplyIronNetEncryption(encryption)</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class EncryptedAttribute : Attribute
{
    /// <summary>
    /// For columns that already hold plain text: values that are not
    /// IronNet ciphertext are read as they are, and encrypted on the next save.
    /// Turn it off once every row has been re-saved.
    /// </summary>
    public bool AllowPlaintext { get; set; }
}

/// <summary>
/// The property holds a keyed hash (HMAC-SHA256) of another property, filled in
/// on every save. It makes an encrypted column findable by exact value without
/// decrypting: <c>db.Users.Where(u => u.IdentityNumberIndex == indexer.Compute(input))</c>.
/// Requires <c>UseIronNetEncryption(sp)</c> on the DbContext options.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class BlindIndexAttribute(string sourceProperty) : Attribute
{
    /// <summary>The property whose value is hashed (usually an [Encrypted] one).</summary>
    public string SourceProperty { get; } = sourceProperty;

    /// <summary>Compare case-sensitively; by default "ab" and "AB" give the same index.</summary>
    public bool CaseSensitive { get; set; }
}
