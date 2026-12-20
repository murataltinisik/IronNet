using IronNet.Core.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IronNet.AI;

public sealed class IronNetAiBuilder(IServiceCollection services)
{
    public IServiceCollection Services { get; } = services;

    /// <summary>Embeddings in your database ("VectorEntries"); add <c>ApplyIronNetVectors()</c> to the model and a migration.</summary>
    public IronNetAiBuilder AddEfVectorStore<TContext>() where TContext : DbContext
    {
        Services.Replace(ServiceDescriptor.Scoped<IVectorStore, EfVectorStore<TContext>>());
        return this;
    }
}

public static class AiExtensions
{
    public static ModelBuilder ApplyIronNetVectors(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VectorEntry>(b =>
        {
            b.ToTable("VectorEntries");
            b.HasKey(e => e.Id);
            b.Property(e => e.Collection).HasMaxLength(100).IsRequired();
            b.Property(e => e.SourceId).HasMaxLength(200).IsRequired();
            b.Property(e => e.Text).IsRequired();
            b.Property(e => e.Vector).IsRequired();
            b.HasIndex(e => new { e.Collection, e.SourceId });
        });
        return modelBuilder;
    }

    /// <summary>
    /// The configured model (options "IronNet:Services:AI") as <see cref="IChatClient"/> with logging and tool calls,
    /// the light model under <see cref="AiKeys.Light"/>, <see cref="IAiAssistant"/>, and, when Embeddings are
    /// configured, <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/> and <see cref="ISemanticIndex"/> over an
    /// in-memory store (<c>.AddEfVectorStore&lt;AppDbContext&gt;()</c> for the database). Clients you register
    /// yourself before this call win.
    /// </summary>
    public static IronNetAiBuilder AddIronNetAI(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIronNetOptions<AiOptions>(configuration, "IronNet:Services:AI");
        services.TryAddSingleton(sp => Pipeline(sp, AiClients.Chat(Options(sp), Options(sp).ChatModel)));
        var light = configuration.GetSection("IronNet:Services:AI")["LightModel"];
        if (!string.IsNullOrWhiteSpace(light))
            services.TryAddKeyedSingleton<IChatClient>(AiKeys.Light, (sp, _) => Pipeline(sp, AiClients.Chat(Options(sp), Options(sp).LightModel!)));
        services.TryAddScoped<IAiAssistant>(sp => new AiAssistant(sp.GetRequiredService<IChatClient>(), sp.GetKeyedService<IChatClient>(AiKeys.Light)));

        if (!string.IsNullOrWhiteSpace(configuration.GetSection("IronNet:Services:AI:Embeddings")["Provider"]))
        {
            services.TryAddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
            {
                var generator = AiClients.Embeddings(Options(sp))!;
                return sp.GetService<ILoggerFactory>() is { } logs ? generator.AsBuilder().UseLogging(logs).Build(sp) : generator;
            });
        }
        services.TryAddSingleton<IVectorStore, InMemoryVectorStore>();
        services.TryAddScoped<ISemanticIndex>(sp => new SemanticIndex(
            sp.GetService<IEmbeddingGenerator<string, Embedding<float>>>()
                ?? throw new InvalidOperationException("Semantic search needs embeddings: set IronNet:Services:AI:Embeddings:Provider and Model (OpenAI or Ollama)."),
            sp.GetRequiredService<IVectorStore>(), sp.GetRequiredService<IChatClient>(), sp.GetRequiredService<IOptions<AiOptions>>()));
        return new IronNetAiBuilder(services);
    }

    private static AiOptions Options(IServiceProvider sp) => sp.GetRequiredService<IOptions<AiOptions>>().Value;

    private static IChatClient Pipeline(IServiceProvider sp, IChatClient client)
    {
        var builder = client.AsBuilder().UseFunctionInvocation();
        if (sp.GetService<ILoggerFactory>() is { } logs) builder.UseLogging(logs);
        return builder.UseOpenTelemetry(sourceName: "IronNet.AI").Build(sp);
    }
}
