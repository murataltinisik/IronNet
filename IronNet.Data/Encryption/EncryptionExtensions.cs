using System.Reflection;
using System.Security.Cryptography;
using IronNet.Core.Attributes;
using IronNet.Core.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Data.Encryption;

public static class EncryptionExtensions
{
    /// <summary>
    /// Stores every [Encrypted] string property encrypted. Call at the end of
    /// OnModelCreating with the IEncryptionService the context received in its
    /// constructor. Encrypted columns get no length limit: ciphertext is longer
    /// than the text, so keep length rules in validation instead.
    /// </summary>
    public static ModelBuilder ApplyIronNetEncryption(this ModelBuilder modelBuilder, IEncryptionService encryption)
    {
        ArgumentNullException.ThrowIfNull(encryption);
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (property.PropertyInfo?.GetCustomAttribute<EncryptedAttribute>() is not { } attribute) continue;
                if (property.ClrType != typeof(string))
                    throw new InvalidOperationException($"[Encrypted] supports string properties only ({entity.DisplayName()}.{property.Name}).");

                property.SetValueConverter(new EncryptedConverter(encryption, attribute.AllowPlaintext));
                property.SetMaxLength(null);
            }
        }
        return modelBuilder;
    }

    /// <summary>Fills [BlindIndex] properties on save. Needs IBlindIndexer (AddIronNetSecurity).</summary>
    public static DbContextOptionsBuilder UseIronNetEncryption(this DbContextOptionsBuilder builder, IServiceProvider services)
        => builder.AddInterceptors(new BlindIndexInterceptor(services.GetRequiredService<IBlindIndexer>()));

    /// <inheritdoc cref="UseIronNetEncryption(DbContextOptionsBuilder, IServiceProvider)"/>
    public static DbContextOptionsBuilder<TContext> UseIronNetEncryption<TContext>(this DbContextOptionsBuilder<TContext> builder, IServiceProvider services)
        where TContext : DbContext
    {
        ((DbContextOptionsBuilder)builder).UseIronNetEncryption(services);
        return builder;
    }

    private sealed class EncryptedConverter(IEncryptionService encryption, bool allowPlaintext)
        : ValueConverter<string, string>(
            value => encryption.Encrypt(value),
            stored => Read(encryption, stored, allowPlaintext))
    {
        private static string Read(IEncryptionService encryption, string stored, bool allowPlaintext)
        {
            if (!allowPlaintext) return encryption.Decrypt(stored);
            try
            {
                return encryption.Decrypt(stored);
            }
            catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException)
            {
                // A value written before the column was encrypted.
                return stored;
            }
        }
    }
}

/// <summary>Computes [BlindIndex] properties from their source on insert and update.</summary>
internal sealed class BlindIndexInterceptor(IBlindIndexer indexer) : SaveChangesInterceptor
{
    // Attribute lookups once per property, not on every save.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<PropertyInfo, BlindIndexAttribute?> Indexes = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Apply(DbContext? context)
    {
        if (context is null) return;
        foreach (EntityEntry entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;

            foreach (var property in entry.Properties)
            {
                if (property.Metadata.PropertyInfo is not { } info
                    || Indexes.GetOrAdd(info, p => p.GetCustomAttribute<BlindIndexAttribute>()) is not { } index) continue;

                object? source = entry.Property(index.SourceProperty).CurrentValue;
                string? value = source is string text && text.Length > 0 ? indexer.Compute(text, index.CaseSensitive) : null;
                if (!Equals(property.CurrentValue, value)) property.CurrentValue = value;
            }
        }
    }
}
