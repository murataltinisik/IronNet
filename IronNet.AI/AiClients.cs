using System.ClientModel;
using Anthropic;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

namespace IronNet.AI;

/// <summary>Builds the provider clients from options; no request is made here.</summary>
internal static class AiClients
{
    private const string OllamaDefault = "http://localhost:11434";

    public static IChatClient Chat(AiOptions options, string model) => options.Provider switch
    {
        AiProvider.Anthropic => AnthropicClient(options).AsIChatClient(model, defaultMaxOutputTokens: options.MaxOutputTokens),
        AiProvider.OpenAI => OpenAi(options.ApiKey, options.Endpoint).GetChatClient(model).AsIChatClient(),
        AiProvider.Ollama => new OllamaApiClient(new Uri(options.Endpoint ?? OllamaDefault), model),
        _ => throw new ArgumentOutOfRangeException(nameof(options), options.Provider, null),
    };

    public static IEmbeddingGenerator<string, Embedding<float>>? Embeddings(AiOptions options)
    {
        var e = options.Embeddings;
        if (e.Provider is not { } provider || string.IsNullOrWhiteSpace(e.Model)) return null;
        string? key = e.ApiKey ?? (provider == options.Provider ? options.ApiKey : null);
        string? endpoint = e.Endpoint ?? (provider == options.Provider ? options.Endpoint : null);
        return provider switch
        {
            AiProvider.OpenAI => OpenAi(key, endpoint).GetEmbeddingClient(e.Model).AsIEmbeddingGenerator(),
            AiProvider.Ollama => new OllamaApiClient(new Uri(endpoint ?? OllamaDefault), e.Model),
            _ => throw new InvalidOperationException("Anthropic has no embeddings; use OpenAI or Ollama."),
        };
    }

    private static AnthropicClient AnthropicClient(AiOptions options)
    {
        // Without a key the SDK resolves ANTHROPIC_API_KEY (or a signed-in profile) itself.
        bool key = !string.IsNullOrWhiteSpace(options.ApiKey), url = !string.IsNullOrWhiteSpace(options.Endpoint);
        return (key, url) switch
        {
            (true, true) => new AnthropicClient { ApiKey = options.ApiKey!, BaseUrl = options.Endpoint! },
            (true, false) => new AnthropicClient { ApiKey = options.ApiKey! },
            (false, true) => new AnthropicClient { BaseUrl = options.Endpoint! },
            _ => new AnthropicClient(),
        };
    }

    private static OpenAIClient OpenAi(string? key, string? endpoint)
    {
        // Local OpenAI-compatible servers accept any key, but the client refuses an empty one.
        var credential = new ApiKeyCredential(string.IsNullOrWhiteSpace(key) ? "unused" : key);
        return string.IsNullOrWhiteSpace(endpoint)
            ? new OpenAIClient(credential)
            : new OpenAIClient(credential, new OpenAIClientOptions { Endpoint = new Uri(endpoint) });
    }
}
