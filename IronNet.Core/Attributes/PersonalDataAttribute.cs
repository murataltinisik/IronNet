namespace IronNet.Core.Attributes;

/// <summary>How a personal data property is erased.</summary>
public enum ErasureMode
{
    /// <summary>null when the property is nullable, "[erased]" for strings, the default value otherwise.</summary>
    Auto,
    Null,
    /// <summary>"[erased]".</summary>
    Redact,
    /// <summary>"erased-{random}", for unique columns such as e-mail or user name.</summary>
    Unique,
    /// <summary>Exported but kept on erasure (a legal retention duty, e.g. invoice addresses).</summary>
    Keep
}

/// <summary>
/// Personal data (KVKK/GDPR): exported for the data subject, erased on request,
/// and masked in the change history.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class PersonalDataAttribute(ErasureMode erasure = ErasureMode.Auto) : Attribute
{
    public ErasureMode Erasure { get; } = erasure;
}

/// <summary>
/// The property that says whose data a row is: the user's id on the user
/// entity, or a foreign key such as Order.CustomerId. Rows of entities without
/// one cannot be found for a data subject. On a class it names the property,
/// for inherited ones such as Id: <c>[DataSubject(nameof(Id))]</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true)]
public sealed class DataSubjectAttribute(string? property = null) : Attribute
{
    public string? Property { get; } = property;
}

/// <summary>Erasure deletes the subject's rows of this entity (permanently) instead of anonymizing them.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class EraseByDeletingAttribute : Attribute;
