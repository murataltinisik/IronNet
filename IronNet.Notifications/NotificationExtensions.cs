using IronNet.Core.Jobs;
using IronNet.Core.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.Notifications;

public sealed class NotificationBuilder(IServiceCollection services)
{
    public IServiceCollection Services { get; } = services;

    /// <summary>Notifications and preferences in the application's DbContext; call <c>ApplyIronNetNotifications</c> in OnModelCreating.</summary>
    public NotificationBuilder UseEntityFramework<TContext>() where TContext : DbContext
    {
        Services.Replace(ServiceDescriptor.Scoped<INotificationStore, EfNotificationStore<TContext>>());
        return this;
    }

    /// <summary>Real-time delivery over SignalR; map the hub with <c>app.MapIronNetNotifications()</c>.</summary>
    public NotificationBuilder UseSignalR()
    {
        Services.AddSignalR();
        Services.Replace(ServiceDescriptor.Singleton<IUserIdProvider, NotificationUserIdProvider>());
        Services.Replace(ServiceDescriptor.Singleton<INotificationRealtime, SignalRNotificationRealtime>());
        return this;
    }

    /// <summary>Sends e-mail notifications through IMailService / ITemplatedMailService.</summary>
    public NotificationBuilder AddEmail() => AddChannel<EmailNotificationChannel>();

    /// <summary>Text messages through the registered ISmsSender (IronNet.Messaging: AddIronNetNetgsm, AddIronNetTwilio…).</summary>
    public NotificationBuilder AddSms() => AddChannel<SmsNotificationChannel>();

    /// <summary>Push through the registered IPushSender (AddIronNetFcm); register an IPushTokenCleanup to drop dead tokens.</summary>
    public NotificationBuilder AddPush() => AddChannel<PushNotificationChannel>();

    /// <summary>Adds an SMS, push or custom channel.</summary>
    public NotificationBuilder AddChannel<TChannel>() where TChannel : class, INotificationChannel
    {
        Services.TryAddEnumerable(ServiceDescriptor.Scoped<INotificationChannel, TChannel>());
        return this;
    }

    /// <summary>Who to e-mail/text/push: the application maps a user id to contact details.</summary>
    public NotificationBuilder UseRecipients<TResolver>() where TResolver : class, INotificationRecipientResolver
    {
        Services.Replace(ServiceDescriptor.Scoped<INotificationRecipientResolver, TResolver>());
        return this;
    }
}

public static class NotificationExtensions
{
    /// <summary>
    /// <code>
    /// services.AddIronNetNotifications(configuration, n => n
    ///     .UseEntityFramework&lt;AppDbContext&gt;()
    ///     .UseSignalR()
    ///     .AddEmail()
    ///     .UseRecipients&lt;UserRecipients&gt;());
    /// </code>
    /// Without UseEntityFramework notifications are kept in memory.
    /// </summary>
    public static IServiceCollection AddIronNetNotifications(this IServiceCollection services, IConfiguration? configuration, Action<NotificationBuilder>? configure = null)
    {
        if (configuration is not null) services.AddIronNetOptions<NotificationOptions>(configuration, "IronNet:Services:Notifications");
        else services.AddOptions<NotificationOptions>();

        services.TryAddSingleton<INotificationStore, InMemoryNotificationStore>();
        services.TryAddScoped<NotificationDelivery>();
        services.TryAddScoped<INotificationService, NotificationService>();
        services.TryAddScoped<IBackgroundJobHandler<NotificationDeliveryJob>, NotificationDeliveryJobHandler>();

        configure?.Invoke(new NotificationBuilder(services));
        return services;
    }

    /// <summary>Maps the SignalR hub (default "/hubs/notifications").</summary>
    public static IEndpointConventionBuilder MapIronNetNotifications(this IEndpointRouteBuilder endpoints, string pattern = "/hubs/notifications")
        => endpoints.MapHub<NotificationHub>(pattern);

    /// <summary>Maps the "Notifications" and "NotificationPreferences" tables. Add a migration afterwards.</summary>
    public static ModelBuilder ApplyIronNetNotifications(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NotificationRecord>(b =>
        {
            b.ToTable("Notifications");
            b.HasKey(n => n.Id);
            b.Property(n => n.UserId).HasMaxLength(128).IsRequired();
            b.Property(n => n.Type).HasMaxLength(200).IsRequired();
            b.Property(n => n.Title).HasMaxLength(500).IsRequired();
            b.Property(n => n.Link).HasMaxLength(2000);
            b.HasIndex(n => new { n.UserId, n.ReadAt });
            b.HasIndex(n => new { n.UserId, n.CreatedAt });
            b.HasIndex(n => n.CreatedAt);
        });
        modelBuilder.Entity<NotificationPreference>(b =>
        {
            b.ToTable("NotificationPreferences");
            b.HasKey(p => new { p.UserId, p.Type });
            b.Property(p => p.UserId).HasMaxLength(128);
            b.Property(p => p.Type).HasMaxLength(200);
        });
        return modelBuilder;
    }
}
