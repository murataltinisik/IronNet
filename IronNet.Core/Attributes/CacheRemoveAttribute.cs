namespace IronNet.Core.Attributes;

[AttributeUsage(AttributeTargets.Class)]
public class CacheRemoveAttribute : Attribute
{
    public bool IsPrefix { get; set; } = false;
    public string CacheKey { get; set; } = string.Empty;
}