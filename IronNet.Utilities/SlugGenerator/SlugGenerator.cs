using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using IronNet.Core.Interfaces;

namespace IronNet.Utilities.SlugGenerator;

/// <summary>
/// Default implementation of <see cref="ISlugGenerator"/> using .NET's
/// built-in normalization and regular expressions — no external
/// dependencies required.
/// </summary>
public class SlugGenerator : ISlugGenerator
{
    public string Generate(string value, int? maxLength = null, char separator = '-')
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        // Normalize to decompose accented characters (e.g. "ü" -> "u" + combining mark),
        // then strip the combining marks so "Müsait" becomes "Musait" instead of
        // being dropped or garbled.
        string normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();

        foreach (char c in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        string cleaned = builder.ToString().Normalize(NormalizationForm.FormC);

        // Lowercase, then replace any run of non-alphanumeric characters
        // (spaces, punctuation, etc.) with the separator.
        string lower = cleaned.ToLowerInvariant();
        string slug = Regex.Replace(lower, @"[^a-z0-9]+", separator.ToString());

        // Trim leading/trailing separators that may result from punctuation
        // at the start or end of the original text.
        slug = slug.Trim(separator);

        if (maxLength.HasValue && slug.Length > maxLength.Value)
        {
            slug = slug[..maxLength.Value].Trim(separator);
        }

        return slug;
    }
}