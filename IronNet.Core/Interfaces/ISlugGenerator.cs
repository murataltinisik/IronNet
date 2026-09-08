namespace IronNet.Core.Interfaces;

/// <summary>
/// Defines a contract for converting arbitrary text into a URL-friendly
/// slug (e.g. "Hello World" -> "hello-world").
/// </summary>
public interface ISlugGenerator
{
    /// <summary>
    /// Converts the given value into a URL-friendly slug.
    /// </summary>
    /// <param name="value">The text to convert (e.g. a title or name).</param>
    /// <param name="maxLength">
    /// Optional maximum length for the resulting slug. If the generated
    /// slug exceeds this length, it is truncated. If <c>null</c>, no
    /// length limit is applied.
    /// </param>
    /// <param name="separator">
    /// The character used to replace spaces and other separators between
    /// words. Defaults to a hyphen ('-').
    /// </param>
    /// <returns>A lowercase, URL-safe slug derived from <paramref name="value"/>.</returns>
    string Generate(string value, int? maxLength = null, char separator = '-');
}