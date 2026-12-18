namespace IronNet.Core.Interfaces;

/// <summary>
/// Keyed, deterministic hashes for looking up encrypted values. The key is
/// separate from the encryption key, so rotating the encryption key does not
/// change the indexes; without the key the hashes cannot be brute-forced
/// from a list of likely values (unlike a plain SHA-256 of a phone number).
/// </summary>
public interface IBlindIndexer
{
    /// <summary>
    /// The index of <paramref name="value"/>: trimmed and, unless
    /// <paramref name="caseSensitive"/>, upper-cased with the invariant culture first.
    /// </summary>
    string Compute(string value, bool caseSensitive = false);
}
