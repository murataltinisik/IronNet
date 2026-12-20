using IronNet.Core.Exceptions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.AI;

/// <summary>The model's answer could not be used (no text, not the asked shape). Answered with 502.</summary>
public sealed class AiResponseException(string message) : SafeException(message)
{
    public override int StatusCode => 502;
}

/// <summary>Everyday model calls without building chat messages yourself.</summary>
public interface IAiAssistant
{
    /// <summary>One question, one answer. <paramref name="instructions"/> become the system prompt.</summary>
    Task<string> AskAsync(string prompt, string? instructions = null, CancellationToken cancellationToken = default);
    /// <summary>
    /// Typed data from free text (an invoice mail into an <c>InvoiceDraft</c>): the type's JSON schema is sent as
    /// the response format. Validate the result as you would user input.
    /// </summary>
    Task<T> ExtractAsync<T>(string text, string? instructions = null, CancellationToken cancellationToken = default);
    /// <summary>Uses the light model when configured.</summary>
    Task<string> SummarizeAsync(string text, int maxWords = 100, string? language = null, CancellationToken cancellationToken = default);
    /// <summary>One of <paramref name="labels"/>, exactly as given. Uses the light model when configured.</summary>
    Task<string> ClassifyAsync(string text, IReadOnlyList<string> labels, string? instructions = null, CancellationToken cancellationToken = default);
    /// <summary>Keeps placeholders like {0} and markup. Uses the light model when configured.</summary>
    Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken cancellationToken = default);
}

public sealed class AiAssistant(IChatClient chat, [FromKeyedServices(AiKeys.Light)] IChatClient? light = null) : IAiAssistant
{
    private IChatClient Light => light ?? chat;

    private static List<ChatMessage> Messages(string? instructions, string prompt)
    {
        var messages = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(instructions)) messages.Add(new ChatMessage(ChatRole.System, instructions));
        messages.Add(new ChatMessage(ChatRole.User, prompt));
        return messages;
    }

    private static string Text(ChatResponse response)
        => string.IsNullOrWhiteSpace(response.Text) ? throw new AiResponseException("The model returned no text.") : response.Text.Trim();

    public async Task<string> AskAsync(string prompt, string? instructions = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        return Text(await chat.GetResponseAsync(Messages(instructions, prompt), cancellationToken: cancellationToken));
    }

    public async Task<T> ExtractAsync<T>(string text, string? instructions = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        string system = (instructions is null ? "" : instructions + "\n\n")
            + "Extract the requested data from the user's text. Use only what the text says; leave a field empty when the text does not give it.";
        var response = await chat.GetResponseAsync<T>(Messages(system, text), cancellationToken: cancellationToken);
        return response.TryGetResult(out var result) && result is not null
            ? result
            : throw new AiResponseException("The model's answer was not the expected data.");
    }

    public async Task<string> SummarizeAsync(string text, int maxWords = 100, string? language = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        string system = $"Summarize the user's text in at most {maxWords} words. Keep names, numbers and dates exact. "
            + (language is null ? "Write in the text's language." : $"Write in {language}.")
            + " Answer with the summary only.";
        return Text(await Light.GetResponseAsync(Messages(system, text), cancellationToken: cancellationToken));
    }

    private sealed record Choice(string Label);

    public async Task<string> ClassifyAsync(string text, IReadOnlyList<string> labels, string? instructions = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (labels.Count == 0) throw new ArgumentException("Give at least one label.", nameof(labels));
        string system = (instructions is null ? "" : instructions + "\n\n")
            + "Choose the one label that fits the user's text best. Labels: " + string.Join(", ", labels.Select(l => $"\"{l}\""));
        var response = await Light.GetResponseAsync<Choice>(Messages(system, text), cancellationToken: cancellationToken);
        string? label = response.TryGetResult(out var choice) ? choice?.Label : response.Text;
        // Models sometimes change the case or add quotes; anything else is refused rather than guessed.
        return labels.FirstOrDefault(l => string.Equals(l, label?.Trim().Trim('"', '\''), StringComparison.OrdinalIgnoreCase))
            ?? throw new AiResponseException("The model chose none of the labels.");
    }

    public async Task<string> TranslateAsync(string text, string targetLanguage, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        string system = $"Translate the user's text into {targetLanguage}. Keep placeholders such as {{0}}, markup, code and names unchanged. "
            + "Answer with the translation only.";
        return Text(await Light.GetResponseAsync(Messages(system, text), cancellationToken: cancellationToken));
    }
}

public static class AiKeys
{
    /// <summary>Service key of the light-model IChatClient (registered only when LightModel is set).</summary>
    public const string Light = "ironnet-ai-light";
}
