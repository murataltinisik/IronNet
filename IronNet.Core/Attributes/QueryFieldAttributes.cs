namespace IronNet.Core.Attributes;

/// <summary>
/// Allows clients to filter on this property through the "filter" parameter
/// (see QueryFields&lt;T&gt;.FromAttributes). Properties without it cannot be
/// filtered on, so a client can never probe columns such as PasswordHash.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class FilterableAttribute : Attribute
{
    /// <summary>The name clients use; default is the property name in camelCase.</summary>
    public string? Name { get; init; }
}

/// <summary>Allows clients to sort by this property through the "sort" parameter.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SortableAttribute : Attribute
{
    public string? Name { get; init; }
}
