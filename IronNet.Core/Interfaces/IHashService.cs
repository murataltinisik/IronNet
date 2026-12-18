namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a technology-agnostic contract for one-way hashing and
/// verification of sensitive string values (most commonly passwords).
/// Implementations are expected to use a slow, salted hashing algorithm
/// (e.g. BCrypt, PBKDF2, Argon2) rather than a fast general-purpose
/// hash function, so hashed values remain resistant to brute-force attacks.
/// </summary>
public interface IHashService
{
    /// <summary>
    /// Produces a salted hash of the given value. Each call is expected
    /// to generate a unique hash even for the same input, since a fresh
    /// random salt is used internally.
    /// </summary>
    /// <param name="value">The plain-text value to hash (e.g. a password).</param>
    /// <returns>
    /// A string encoding both the salt and the derived hash, suitable
    /// for storage and later verification via <see cref="Verify"/>.
    /// </returns>
    public string Hash(string value);

    /// <summary>
    /// Verifies whether the given plain-text value matches a previously
    /// produced hash.
    /// </summary>
    /// <param name="value">The plain-text value to check (e.g. a login attempt's password).</param>
    /// <param name="hash">The previously stored hash, as returned by <see cref="Hash"/>.</param>
    /// <returns><c>true</c> if the value matches the hash; otherwise, <c>false</c>.</returns>
    public bool Verify(string value, string hash);

    /// <summary>
    /// Whether a stored hash was produced with older/weaker parameters than
    /// the current configuration (or in a legacy format). After a successful
    /// login, call it and, when true, store <see cref="Hash"/> of the password
    /// the user just typed; hashes are upgraded gradually without forcing a
    /// password reset. The default body returns false.
    /// </summary>
    public bool NeedsRehash(string hash) => false;
}
