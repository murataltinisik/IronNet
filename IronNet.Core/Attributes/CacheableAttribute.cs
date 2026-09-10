namespace IronNet.Core.Attributes;

[AttributeUsage(AttributeTargets.Class)]
public class CacheableAttribute : Attribute
{
    public string CacheKey { get; set; }
    public int ExpirationInMinutes { get; set; } 
    
    public CacheableAttribute(string cacheKey, int expirationInMinutes = 60)
    {
        CacheKey = cacheKey;
        ExpirationInMinutes = expirationInMinutes;
    }
}