using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using IronNet.Core.Attributes;
using IronNet.Data.History;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Data.Privacy;

/// <summary>Everything stored about a data subject, by entity.</summary>
public sealed class PersonalDataExport
{
    public string SubjectId { get; init; } = string.Empty;
    public DateTime ExportedAt { get; init; }
    public Dictionary<string, List<Dictionary<string, object?>>> Data { get; init; } = [];

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true });
}

public sealed class ErasureReport
{
    public Dictionary<string, int> Anonymized { get; } = [];
    public Dictionary<string, int> Deleted { get; } = [];
    /// <summary>Change history entries whose personal values were masked.</summary>
    public int HistoryScrubbed { get; set; }
}

/// <summary>
/// KVKK/GDPR data subject requests over the DbContext: the right of access
/// (<see cref="ExportAsync"/>) and the right to erasure (<see cref="EraseAsync"/>).
/// Entities take part through [DataSubject] and [PersonalData].
/// </summary>
public interface IPersonalDataService
{
    Task<PersonalDataExport> ExportAsync(string subjectId, CancellationToken cancellationToken = default);
    /// <summary>Anonymizes (or deletes, [EraseByDeleting]) the subject's rows in one SaveChanges.</summary>
    Task<ErasureReport> EraseAsync(string subjectId, CancellationToken cancellationToken = default);
}

public sealed class PersonalDataService<TContext>(TContext context, TimeProvider? clock = null) : IPersonalDataService where TContext : DbContext
{
    public const string Redacted = "[erased]";

    private sealed record Mapping(Type Type, PropertyInfo[] Subjects, (PropertyInfo Property, ErasureMode Mode)[] Personal, PropertyInfo[] Keys, bool Delete);

    private static readonly ConcurrentDictionary<Type, Mapping[]> Mappings = new();

    public async Task<PersonalDataExport> ExportAsync(string subjectId, CancellationToken cancellationToken = default)
    {
        var export = new PersonalDataExport { SubjectId = subjectId, ExportedAt = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime };

        foreach (var map in MappingsOf())
        {
            var rows = await RowsAsync(map, subjectId, tracking: false, cancellationToken);
            if (rows.Count == 0) continue;

            export.Data[map.Type.Name] = rows.Select(row =>
            {
                var values = new Dictionary<string, object?>();
                foreach (var p in map.Keys.Concat(map.Subjects).Concat(map.Personal.Select(x => x.Property)).Distinct())
                    values[p.Name] = p.GetValue(row);
                return values;
            }).ToList();
        }
        return export;
    }

    public async Task<ErasureReport> EraseAsync(string subjectId, CancellationToken cancellationToken = default)
    {
        var report = new ErasureReport();
        var touched = new Dictionary<string, (HashSet<string> Ids, HashSet<string> Fields)>();

        foreach (var map in MappingsOf())
        {
            var rows = await RowsAsync(map, subjectId, tracking: true, cancellationToken);
            if (rows.Count == 0) continue;

            foreach (var row in rows)
            {
                foreach (var (property, mode) in map.Personal)
                    if (mode != ErasureMode.Keep) property.SetValue(row, ErasedValue(property, mode));
                if (map.Delete) context.Remove(row);
            }

            (map.Delete ? report.Deleted : report.Anonymized)[map.Type.Name] = rows.Count;
            var entry = touched[map.Type.Name] = ([], map.Personal.Select(p => p.Property.Name).ToHashSet());
            foreach (var row in rows) entry.Ids.Add(string.Join(",", map.Keys.Select(k => k.GetValue(row)?.ToString())));
        }

        report.HistoryScrubbed = await ScrubHistoryAsync(touched, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return report;
    }

    /// <summary>History written before the fields were marked [PersonalData] still holds the values.</summary>
    private async Task<int> ScrubHistoryAsync(Dictionary<string, (HashSet<string> Ids, HashSet<string> Fields)> touched, CancellationToken cancellationToken)
    {
        if (touched.Count == 0 || context.Model.FindEntityType(typeof(EntityChange)) is null) return 0;

        int scrubbed = 0;
        foreach (var (entity, (ids, fields)) in touched)
        {
            var idList = ids.ToList();
            var changes = await context.Set<EntityChange>().Where(c => c.EntityName == entity && idList.Contains(c.EntityId)).ToListAsync(cancellationToken);
            foreach (var change in changes)
            {
                if (JsonNode.Parse(change.Changes) is not JsonArray items) continue;
                bool changed = false;
                foreach (var item in items.OfType<JsonObject>())
                {
                    if (!fields.Contains(item["field"]?.GetValue<string>() ?? "")) continue;
                    foreach (var side in new[] { "old", "new" })
                        if (item.ContainsKey(side) && item[side]?.ToJsonString() != "\"***\"") { item[side] = "***"; changed = true; }
                }
                if (changed) { change.Changes = items.ToJsonString(); scrubbed++; }
            }
        }
        return scrubbed;
    }

    private static object? ErasedValue(PropertyInfo property, ErasureMode mode)
    {
        Type type = property.PropertyType;
        bool nullable = !type.IsValueType && new NullabilityInfoContext().Create(property).WriteState != NullabilityState.NotNull
                        || Nullable.GetUnderlyingType(type) is not null;

        return mode switch
        {
            ErasureMode.Null => null,
            ErasureMode.Redact when type == typeof(string) => Redacted,
            ErasureMode.Unique when type == typeof(string) => $"erased-{Guid.NewGuid():N}",
            _ when nullable => null,
            _ when type == typeof(string) => Redacted,
            _ => type.IsValueType ? Activator.CreateInstance(type) : null
        };
    }

    private async Task<List<object>> RowsAsync(Mapping map, string subjectId, bool tracking, CancellationToken cancellationToken)
    {
        var method = typeof(PersonalDataService<TContext>).GetMethod(nameof(Query), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(map.Type);
        var task = (Task<List<object>>)method.Invoke(this, [map, subjectId, tracking, cancellationToken])!;
        return await task;
    }

    private async Task<List<object>> Query<TEntity>(Mapping map, string subjectId, bool tracking, CancellationToken cancellationToken) where TEntity : class
    {
        var row = Expression.Parameter(typeof(TEntity), "e");
        Expression? any = null;
        foreach (var subject in map.Subjects)
        {
            if (!TryConvert(subjectId, subject.PropertyType, out var value)) continue;
            Expression left = Expression.Property(row, subject);
            Expression right = Expression.Convert(Expression.Constant(value), subject.PropertyType);
            var match = Expression.Equal(left, right);
            any = any is null ? match : Expression.OrElse(any, match);
        }
        if (any is null) return [];

        // Soft-deleted rows and every tenant's rows are still the subject's data.
        IQueryable<TEntity> query = context.Set<TEntity>().IgnoreQueryFilters().Where(Expression.Lambda<Func<TEntity, bool>>(any, row));
        if (!tracking) query = query.AsNoTracking();
        return (await query.ToListAsync(cancellationToken)).Cast<object>().ToList();
    }

    private static bool TryConvert(string value, Type type, out object? result)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        try
        {
            result = type == typeof(string) ? value : TypeDescriptor.GetConverter(type).ConvertFromInvariantString(value);
            return result is not null;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
        {
            result = null;
            return false;
        }
    }

    private Mapping[] MappingsOf() => Mappings.GetOrAdd(typeof(TContext), _ => context.Model.GetEntityTypes()
        .Where(e => !e.IsOwned() && e.ClrType != typeof(EntityChange) && !e.HasSharedClrType)
        .Select(e =>
        {
            var properties = e.ClrType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            var named = e.ClrType.GetCustomAttributes<DataSubjectAttribute>(inherit: true).Select(a => a.Property).OfType<string>().ToHashSet();
            var subjects = properties.Where(p => p.IsDefined(typeof(DataSubjectAttribute)) || named.Contains(p.Name)).ToArray();
            foreach (var subject in subjects)
                if (e.FindProperty(subject.Name) is null)
                    throw new InvalidOperationException($"[DataSubject] {e.ClrType.Name}.{subject.Name} is not a mapped column.");
            var personal = properties.Select(p => (Property: p, Attribute: p.GetCustomAttribute<PersonalDataAttribute>()))
                .Where(x => x.Attribute is not null && x.Property.CanWrite).Select(x => (x.Property, x.Attribute!.Erasure)).ToArray();
            var keys = e.FindPrimaryKey()?.Properties.Select(k => k.PropertyInfo).OfType<PropertyInfo>().ToArray() ?? [];
            return new Mapping(e.ClrType, subjects, personal, keys, e.ClrType.IsDefined(typeof(EraseByDeletingAttribute), inherit: true));
        })
        .Where(m => m.Subjects.Length > 0)
        .ToArray());
}

public static class PersonalDataExtensions
{
    /// <summary>Registers <see cref="IPersonalDataService"/> over <typeparamref name="TContext"/>.</summary>
    public static IServiceCollection AddIronNetPersonalData<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddScoped<IPersonalDataService, PersonalDataService<TContext>>();
}
