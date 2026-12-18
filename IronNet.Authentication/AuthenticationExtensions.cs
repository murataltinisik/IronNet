using IronNet.Authentication.ExternalLogins;
using IronNet.Authentication.Passkeys;
using IronNet.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Authentication;

public static class AuthenticationExtensions
{
    /// <summary>
    /// External logins from "IronNet:Services:ExternalLogins". With a DbContext the
    /// account links are stored there (map with <c>ApplyIronNetAuthentication</c>).
    /// </summary>
    public static IServiceCollection AddIronNetExternalLogins(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<ExternalLoginOptions>(configuration, "IronNet:Services:ExternalLogins");
        services.AddHttpClient(ExternalLoginService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.TryAddScoped<IExternalLoginService, ExternalLoginService>();
        return services;
    }

    public static IServiceCollection AddIronNetExternalLoginStore<TContext>(this IServiceCollection services) where TContext : DbContext
    {
        services.Replace(ServiceDescriptor.Scoped<IExternalLoginStore, EfExternalLoginStore<TContext>>());
        return services;
    }

    /// <summary>Passkeys from "IronNet:Services:Passkeys", stored in <typeparamref name="TContext"/>.</summary>
    public static IServiceCollection AddIronNetPasskeys<TContext>(this IServiceCollection services, IConfiguration configuration) where TContext : DbContext
    {
        services.AddIronNetPasskeys(configuration);
        services.Replace(ServiceDescriptor.Scoped<IPasskeyStore, EfPasskeyStore<TContext>>());
        return services;
    }

    /// <summary>Passkeys kept in memory (tests, demos) unless an IPasskeyStore is registered.</summary>
    public static IServiceCollection AddIronNetPasskeys(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<PasskeyOptions>(configuration, "IronNet:Services:Passkeys");
        services.TryAddSingleton<IPasskeyStore, InMemoryPasskeyStore>();
        services.TryAddScoped<IPasskeyService, PasskeyService>();
        return services;
    }

    /// <summary>Maps "ExternalLogins" and "Passkeys". Add a migration afterwards.</summary>
    public static ModelBuilder ApplyIronNetAuthentication(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ExternalLoginRecord>(b =>
        {
            b.ToTable("ExternalLogins");
            b.HasKey(l => new { l.Provider, l.Subject });
            b.Property(l => l.Provider).HasMaxLength(50);
            b.Property(l => l.Subject).HasMaxLength(200);
            b.Property(l => l.UserId).HasMaxLength(128).IsRequired();
            b.Property(l => l.Email).HasMaxLength(320);
            b.HasIndex(l => l.UserId);
        });
        modelBuilder.Entity<PasskeyCredential>(b =>
        {
            b.ToTable("Passkeys");
            b.HasKey(c => c.Id);
            b.Property(c => c.UserId).HasMaxLength(128).IsRequired();
            b.Property(c => c.CredentialId).HasMaxLength(1023).IsRequired();
            b.Property(c => c.PublicKey).IsRequired();
            b.Property(c => c.Name).HasMaxLength(100);
            b.Property(c => c.Transports).HasMaxLength(200);
            b.HasIndex(c => c.CredentialId).IsUnique();
            b.HasIndex(c => c.UserId);
        });
        return modelBuilder;
    }
}
