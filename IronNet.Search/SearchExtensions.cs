using System.Runtime.CompilerServices;
using IronNet.Core.Common;
using IronNet.Core.Options;
using IronNet.Core.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IronNet.Search;

public enum SearchProvider { Memory, Meilisearch }

/// <summary>Bound from "IronNet:Services:Search".</summary>
public class SearchOptions : IValidatedOptions
{
    public SearchProvider Provider { get; set; } = SearchProvider.Memory;
    public string? Url { get; set; }
    /// <summary>A key with search and document rights (not the master key).</summary>
    public string? ApiKey { get; set; }
    /// <summary>Put before index names, so environments can share a server ("staging_").</summary>
    public string IndexPrefix { get; set; } = "";
    public int MaxPageSize { get; set; } = 100;

    public IEnumerable<string> Validate() => new OptionErrors()
        .When(Provider == SearchProvider.Meilisearch && !Uri.TryCreate(Url, UriKind.Absolute, out _), "Url: an absolute URL is required for Meilisearch.")
        .Between(MaxPageSize, 1, 1000, "MaxPageSize")
        .When(IndexPrefix.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-'), "IndexPrefix: letters, digits, '_' and '-' only.");
}

public sealed class SearchBuilder(IServiceCollection services, SearchProvider provider)
{
    internal HashSet<Type> Synced { get; } = [];

    public IServiceCollection Services => services;

    /// <summary>An index for <typeparamref name="T"/> (ISearchIndex&lt;T&gt;).</summary>
    public SearchBuilder Index<T>() where T : class
    {
        if (provider == SearchProvider.Meilisearch) services.AddHttpClient<ISearchIndex<T>, MeilisearchIndex<T>>().RemoveAllLoggers();
        else services.AddSingleton<ISearchIndex<T>, InMemorySearchIndex<T>>();
        return this;
    }

    /// <summary>
    /// An index for entity <typeparamref name="T"/> that follows the database: saved
    /// entities are indexed and deleted or soft-deleted ones removed after SaveChanges
    /// (add <c>UseIronNetSearch(sp)</c> to the DbContext options).
    /// </summary>
    public SearchBuilder Sync<T>() where T : class
    {
        Index<T>();
        Synced.Add(typeof(T));
        services.AddSingleton(new SearchSyncedType(typeof(T)));
        return this;
    }
}

public sealed record SearchSyncedType(Type Type);

public static class SearchExtensions
{
    public static SearchBuilder AddIronNetSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<SearchOptions>(configuration, "IronNet:Services:Search");
        var provider = configuration.GetSection("IronNet:Services:Search").GetValue("Provider", SearchProvider.Memory);
        return new SearchBuilder(services, provider);
    }

    public static DbContextOptionsBuilder UseIronNetSearch(this DbContextOptionsBuilder builder, IServiceProvider services)
        => builder.AddInterceptors(new SearchSyncInterceptor(services));
}

/// <summary>
/// Sends the changes of synced entities to their index after a successful
/// SaveChanges. A search server that is down does not fail the save: the
/// error is logged and ReindexAsync repairs the index later.
/// </summary>
public sealed class SearchSyncInterceptor(IServiceProvider services) : SaveChangesInterceptor
{
    private sealed record Pending(Type Type, object Entity, bool Remove);

    private static readonly ConditionalWeakTable<DbContext, List<Pending>> Changes = new();
    private HashSet<Type>? _synced;

    private HashSet<Type> Synced => _synced ??= services.GetServices<SearchSyncedType>().Select(s => s.Type).ToHashSet();

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Capture(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capture(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await FlushAsync(eventData.Context, cancellationToken);
        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        FlushAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return base.SavedChanges(eventData, result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is not null) Changes.Remove(eventData.Context);
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null) Changes.Remove(eventData.Context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void Capture(DbContext? context)
    {
        if (context is null || Synced.Count == 0) return;
        var pending = Changes.GetOrCreateValue(context);
        foreach (var entry in context.ChangeTracker.Entries())
        {
            var type = entry.Entity.GetType();
            if (!Synced.Contains(type)) continue;
            switch (entry.State)
            {
                case EntityState.Added or EntityState.Modified:
                    // Soft delete arrives as a modification with IsDeleted set.
                    pending.Add(new Pending(type, entry.Entity, entry.Entity is ISoftDelete { IsDeleted: true }));
                    break;
                case EntityState.Deleted:
                    pending.Add(new Pending(type, entry.Entity, true));
                    break;
            }
        }
    }

    private async Task FlushAsync(DbContext? context, CancellationToken cancellationToken)
    {
        if (context is null || !Changes.TryGetValue(context, out var pending)) return;
        Changes.Remove(context);
        foreach (var group in pending.GroupBy(p => p.Type))
        {
            try
            {
                await (Task)typeof(SearchSyncInterceptor).GetMethod(nameof(SendAsync), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .MakeGenericMethod(group.Key)
                    .Invoke(this, [group.ToList(), cancellationToken])!;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                services.GetService<ILogger<SearchSyncInterceptor>>()?.LogError(ex, "Search index of {Type} could not be updated; reindex it", group.Key.Name);
            }
        }
    }

    private async Task SendAsync<T>(List<Pending> changes, CancellationToken cancellationToken) where T : class
    {
        var index = services.GetRequiredService<ISearchIndex<T>>();
        var map = SearchDocument<T>.Instance;
        // The last change of an entity wins.
        var last = changes.GroupBy(c => map.IdOf((T)c.Entity)).Select(g => g.Last()).ToList();
        await index.RemoveAsync(last.Where(c => c.Remove).Select(c => map.IdOf((T)c.Entity)), cancellationToken);
        await index.IndexAsync(last.Where(c => !c.Remove).Select(c => (T)c.Entity), cancellationToken);
    }
}
