namespace IronNet.Core.Attributes;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public class CacheRemoveAttribute : Attribute
{
    public bool IsPrefix { get; set; }
    public string CacheKey { get; set; }
    
    public CacheRemoveAttribute(string cacheKey)
    {
        CacheKey = cacheKey;
    }
    
    public CacheRemoveAttribute(string cacheKey, bool isPrefix = false)
    {
        CacheKey = cacheKey;
        IsPrefix = isPrefix;
    }
}