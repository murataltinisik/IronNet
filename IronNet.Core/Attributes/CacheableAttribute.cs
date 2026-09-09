namespace IronNet.Core.Attributes;

[AttributeUsage(AttributeTargets.Class)]
public class CacheableAttribute : Attribute
{
    public string CacheKey { get; set; } = string.Empty;
    public int ExpirationInMinutes { get; set; } = 60;
}