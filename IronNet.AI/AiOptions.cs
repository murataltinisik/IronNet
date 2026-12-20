using IronNet.Core.Options;

namespace IronNet.AI;

public enum AiProvider
{
    /// <summary>Claude through the official Anthropic SDK.</summary>
    Anthropic,
    /// <summary>OpenAI, or any OpenAI-compatible server when <see cref="AiOptions.Endpoint"/> is set (Azure OpenAI's v1 endpoint, vLLM, LM Studio, OpenRouter).</summary>
    OpenAI,
    /// <summary>A local or remote Ollama server.</summary>
    Ollama,
}

/// <summary>Options "IronNet:Services:AI".</summary>
public sealed class AiOptions : IValidatedOptions
{
    public AiProvider Provider { get; set; } = AiProvider.Anthropic;
    /// <summary>Keep it in a vault or an environment variable. Unset for Anthropic, the SDK reads ANTHROPIC_API_KEY.</summary>
    public string? ApiKey { get; set; }
    /// <summary>Required for OpenAI and Ollama; Anthropic defaults to claude-opus-5-5.</summary>
    public string? Model { get; set; }
    /// <summary>
    /// A cheaper model for summaries, classification and translation (claude-haiku-5-5, gpt-…-mini).
    /// Unset, everything uses <see cref="Model"/>.
    /// </summary>
    public string? LightModel { get; set; }
    /// <summary>Base URL of an OpenAI-compatible server or of Ollama (default http://localhost:11434); for Anthropic, a proxy.</summary>
    public string? Endpoint { get; set; }
    public int MaxOutputTokens { get; set; } = 16_000;
    /// <summary>Embeddings for semantic search; Anthropic has none, so they come from OpenAI or Ollama.</summary>
    public AiEmbeddingOptions Embeddings { get; set; } = new();
    /// <summary>Search text is cut into chunks of about this many characters…</summary>
    public int ChunkCharacters { get; set; } = 1_500;
    /// <summary>…that overlap by this many, so a sentence on a border is found from both sides.</summary>
    public int ChunkOverlap { get; set; } = 200;

    internal string ChatModel => Model ?? (Provider == AiProvider.Anthropic ? "claude-opus-5-5" : "");

    public IEnumerable<string> Validate()
    {
        var errors = new OptionErrors()
            .When(Provider != AiProvider.Anthropic && string.IsNullOrWhiteSpace(Model), $"{nameof(Model)}: required for {Provider}")
            .When(Provider == AiProvider.OpenAI && string.IsNullOrWhiteSpace(ApiKey) && string.IsNullOrWhiteSpace(Endpoint),
                $"{nameof(ApiKey)}: required for OpenAI (or set {nameof(Endpoint)} for a local server)")
            .When(Endpoint is not null && !Uri.TryCreate(Endpoint, UriKind.Absolute, out _), $"{nameof(Endpoint)}: not an absolute URL")
            .AtLeast(MaxOutputTokens, 1, nameof(MaxOutputTokens))
            .AtLeast(ChunkCharacters, 200, nameof(ChunkCharacters))
            .When(ChunkOverlap < 0 || ChunkOverlap >= ChunkCharacters, $"{nameof(ChunkOverlap)}: must be at least 0 and below {nameof(ChunkCharacters)}");
        if (Embeddings.Provider is { } provider)
        {
            errors.When(provider == AiProvider.Anthropic, "Embeddings:Provider: Anthropic has no embeddings; use OpenAI or Ollama")
                .When(string.IsNullOrWhiteSpace(Embeddings.Model), "Embeddings:Model: required");
        }
        return errors;
    }
}

public sealed class AiEmbeddingOptions
{
    /// <summary>OpenAI or Ollama; unset, semantic search is not available.</summary>
    public AiProvider? Provider { get; set; }
    /// <summary>text-embedding-3-small, nomic-embed-text, bge-m3 (good for Turkish)…</summary>
    public string? Model { get; set; }
    /// <summary>Unset, the chat's key is used when the provider is the same.</summary>
    public string? ApiKey { get; set; }
    public string? Endpoint { get; set; }
}
