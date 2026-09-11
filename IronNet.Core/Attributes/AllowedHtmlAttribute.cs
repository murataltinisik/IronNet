namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a string property as allowed to contain specific HTML tags,
/// overriding the default behavior of XssSanitizationBehavior which
/// strips all HTML from string properties. Properties without this
/// attribute continue to have all HTML/script content removed entirely.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public class AllowedHtmlAttribute : Attribute
{
    /// <summary>
    /// The HTML tag names permitted for this property (e.g. "b", "i", "a").
    /// Tags not in this list are stripped, but the tag's text content is kept.
    /// </summary>
    public string[] Tags { get; }

    public AllowedHtmlAttribute(params string[] tags) => Tags = tags;
}