namespace IronNet.Core.Attributes;

/// <summary>
/// Records every insert, update and delete of this entity as an EntityChange
/// row (who, when, which fields, old and new values). Enable with
/// UseIronNetChangeHistory and ApplyIronNetChangeHistory. Properties marked
/// [SensitiveData] are recorded as changed but without their values;
/// [IgnoreChanges] properties are not recorded at all.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class TrackChangesAttribute : Attribute;

/// <summary>Leaves a property out of the change history (e.g. counters, caches).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class IgnoreChangesAttribute : Attribute;
