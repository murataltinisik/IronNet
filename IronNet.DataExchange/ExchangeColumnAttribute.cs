namespace IronNet.DataExchange;

/// <summary>
/// Describes how a property appears as a column in exported and imported
/// files. Properties without the attribute are still exchanged, under their
/// own name, in declaration order after the ordered ones.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ExchangeColumnAttribute : Attribute
{
    /// <summary>
    /// Column header. When an ILocalizationService is registered the header is
    /// treated as a language key ("Products.Name") and translated; an import
    /// accepts the translated text, the key itself and the property name.
    /// </summary>
    public string? Header { get; set; }

    /// <summary>Position of the column; lower comes first. Unordered columns follow in declaration order.</summary>
    public int Order { get; set; } = int.MaxValue;

    /// <summary>
    /// .NET format string for exported values ("yyyy-MM-dd", "0.00") and the
    /// exact format an imported date must have. Ignored for Excel numbers and
    /// dates, which are written as real numbers/dates.
    /// </summary>
    public string? Format { get; set; }

    /// <summary>Import only: the column must be present and every row must have a value.</summary>
    public bool Required { get; set; }
}

/// <summary>Leaves a property out of exported and imported files (e.g. password hashes, internal flags).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ExchangeIgnoreAttribute : Attribute;
