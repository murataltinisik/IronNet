using System.Runtime.CompilerServices;
using IronNet.AI;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IronNet.Tests;

public class VectorDb(DbContextOptions<VectorDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyIronNetVectors();
}

public class AiTests
{
    private sealed class FakeChat(params string[] answers) : IChatClient
    {
        private readonly Queue<string> _answers = new(answers);
        public List<(List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls.Add((messages.ToList(), options));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _answers.Dequeue())));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    /// <summary>Words hashed into buckets: texts sharing words point the same way, so cosine works like a toy embedding.</summary>
    private sealed class WordEmbeddings : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int Calls { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var list = values.Select(v =>
            {
                var vector = new float[64];
                foreach (var word in v.ToLowerInvariant().Split([' ', '.', ',', '?', '\n'], StringSplitOptions.RemoveEmptyEntries))
                    vector[(int)((uint)StringComparer.Ordinal.GetHashCode(word) % 64)] += 1;
                return new Embedding<float>(vector);
            });
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static IConfiguration Config(params (string Key, string Value)[] values)
        => new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => KeyValuePair.Create("IronNet:Services:AI:" + v.Key, (string?)v.Value))).Build();

    [Theory]
    [InlineData("Anthropic", null, "claude-opus-5-5")]
    [InlineData("OpenAI", "gpt-5-mini", "gpt-5-mini")]
    [InlineData("Ollama", "qwen3:14b", "qwen3:14b")]
    public void Each_provider_is_built_from_configuration(string provider, string? model, string expected)
    {
        var values = new List<(string, string)> { ("Provider", provider), ("ApiKey", "test-key") };
        if (model is not null) values.Add(("Model", model));
        var services = new ServiceCollection();
        services.AddIronNetAI(Config([.. values]));
        using var sp = services.BuildServiceProvider();
        var chat = sp.GetRequiredService<IChatClient>();
        Assert.Equal(expected, chat.GetService<ChatClientMetadata>()?.DefaultModelId);
        Assert.Throws<InvalidOperationException>(() => sp.CreateScope().ServiceProvider.GetRequiredService<ISemanticIndex>());
    }

    [Fact]
    public void Options_are_checked()
    {
        Assert.Empty(new AiOptions().Validate());
        Assert.Contains(new AiOptions { Provider = AiProvider.OpenAI }.Validate(), e => e.StartsWith("Model"));
        Assert.Contains(new AiOptions { Provider = AiProvider.OpenAI, Model = "m" }.Validate(), e => e.StartsWith("ApiKey"));
        Assert.Empty(new AiOptions { Provider = AiProvider.OpenAI, Model = "m", Endpoint = "http://localhost:8000/v1" }.Validate());
        Assert.Contains(new AiOptions { Embeddings = { Provider = AiProvider.Anthropic, Model = "x" } }.Validate(), e => e.Contains("no embeddings"));
        Assert.Contains(new AiOptions { ChunkOverlap = 2000 }.Validate(), e => e.StartsWith("ChunkOverlap"));
    }

    [Fact]
    public void Embeddings_come_from_their_own_provider()
    {
        var services = new ServiceCollection();
        services.AddIronNetAI(Config(("ApiKey", "sk-ant"), ("Embeddings:Provider", "Ollama"), ("Embeddings:Model", "bge-m3")));
        using var sp = services.BuildServiceProvider();
        var generator = sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        Assert.Equal("bge-m3", generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId);
        Assert.NotNull(sp.CreateScope().ServiceProvider.GetRequiredService<ISemanticIndex>());
    }

    [Fact]
    public async Task The_assistant_asks_extracts_and_classifies()
    {
        var chat = new FakeChat("Merhaba!", "{\"number\":\"A-17\",\"total\":1250.5}", "{\"label\":\"refund\"}", "{\"label\":\"weather\"}");
        var assistant = new AiAssistant(chat);

        Assert.Equal("Merhaba!", await assistant.AskAsync("Selam", "Be brief."));
        Assert.Equal(ChatRole.System, chat.Calls[0].Messages[0].Role);
        Assert.Equal("Be brief.", chat.Calls[0].Messages[0].Text);

        var draft = await assistant.ExtractAsync<InvoiceDraft>("Fatura A-17, toplam 1.250,50 TL");
        Assert.Equal(new InvoiceDraft("A-17", 1250.5m), draft);
        Assert.IsType<ChatResponseFormatJson>(chat.Calls[1].Options?.ResponseFormat);

        Assert.Equal("Refund", await assistant.ClassifyAsync("Paramı geri istiyorum", ["Refund", "Shipping"]));
        await Assert.ThrowsAsync<AiResponseException>(() => assistant.ClassifyAsync("?", ["Refund", "Shipping"]));
    }

    public sealed record InvoiceDraft(string Number, decimal Total);

    [Fact]
    public async Task Light_work_goes_to_the_light_model()
    {
        var main = new FakeChat();
        var light = new FakeChat("Kısa özet.", "Hello {0}");
        var assistant = new AiAssistant(main, light);
        Assert.Equal("Kısa özet.", await assistant.SummarizeAsync("Uzun bir metin", 20));
        Assert.Contains("20 words", light.Calls[0].Messages[0].Text);
        Assert.Equal("Hello {0}", await assistant.TranslateAsync("Merhaba {0}", "English"));
        Assert.Empty(main.Calls);
    }

    [Fact]
    public void Text_is_chunked_with_overlap_at_borders()
    {
        Assert.Empty(TextChunker.Split("   "));
        Assert.Equal(["kısa"], TextChunker.Split("kısa"));

        var sentences = Enumerable.Range(1, 60).Select(i => $"Cümle {i} burada biter.").ToList();
        string text = string.Join(" ", sentences.Take(30)) + "\n\n" + string.Join(" ", sentences.Skip(30)) + " " + new string('x', 700);
        var chunks = TextChunker.Split(text, 300, 60);
        Assert.True(chunks.Count > 4);
        Assert.All(chunks, c => Assert.True(c.Length <= 300, $"{c.Length}"));
        Assert.All(sentences, s => Assert.Contains(chunks, c => c.Contains(s)));
        // The start of each chunk repeats the end of the one before it.
        string tail = chunks[0][^20..];
        Assert.Contains(tail, chunks[1]);
    }

    private static readonly string[] Docs =
    [
        "Cayma hakkı: ürünü teslimden sonra 14 gün içinde iade edebilirsiniz. İade kargosu ücretsizdir.",
        "Kargo: siparişler aynı gün Yurtiçi Kargo ile gönderilir, teslim süresi 1-3 iş günüdür.",
        "Garanti: elektronik ürünler iki yıl garantilidir, garanti belgesi kutudadır.",
    ];

    private static async Task Index(ISemanticIndex index)
    {
        for (int i = 0; i < Docs.Length; i++) await index.IndexAsync("faq", $"faq-{i}", Docs[i], new { i });
    }

    private static SemanticIndex NewIndex(IVectorStore store, FakeChat chat)
        => new(new WordEmbeddings(), store, chat, Options.Create(new AiOptions()));

    [Fact]
    public async Task Search_finds_by_meaning_and_answers_with_sources()
    {
        var chat = new FakeChat("14 gün içinde iade edebilirsiniz [faq-0].");
        var index = NewIndex(new InMemoryVectorStore(), chat);
        await Index(index);

        var hits = await index.SearchAsync("faq", "ürünü kaç gün içinde iade edebilirim", minScore: 0.1);
        Assert.Equal("faq-0", hits[0].Id);
        Assert.Equal("{\"i\":0}", hits[0].Metadata);

        var answer = await index.AnswerAsync("faq", "ürünü kaç gün içinde iade edebilirim");
        Assert.Contains("[faq-0]", answer.Text);
        Assert.Contains("<source id=\"faq-0\">", chat.Calls[0].Messages[0].Text);

        await index.IndexAsync("faq", "faq-0", "Bu sayfa taşındı.");
        Assert.DoesNotContain(await index.SearchAsync("faq", "iade gün", minScore: 0.2), h => h.Id == "faq-0");
        await index.RemoveAsync("faq", "faq-1");
        Assert.DoesNotContain(await index.SearchAsync("faq", "kargo teslim süresi", minScore: 0), h => h.Id == "faq-1");
        Assert.Empty(await index.SearchAsync("other", "kargo"));
    }

    [Fact]
    public async Task The_database_store_keeps_vectors()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<VectorDb>().UseSqlite(connection).Options;
        await using (var db = new VectorDb(options))
        {
            db.Database.EnsureCreated();
            await Index(NewIndex(new EfVectorStore<VectorDb>(db), new FakeChat()));
            // Indexing twice before saving leaves one set of chunks.
            await NewIndex(new EfVectorStore<VectorDb>(db), new FakeChat()).IndexAsync("faq", "faq-2", Docs[2]);
            await db.SaveChangesAsync();
            Assert.Equal(3, await db.Set<VectorEntry>().CountAsync());
        }
        await using (var db = new VectorDb(options))
        {
            var index = NewIndex(new EfVectorStore<VectorDb>(db), new FakeChat());
            var hits = await index.SearchAsync("faq", "garanti kaç yıl", minScore: 0.1);
            Assert.Equal("faq-2", hits[0].Id);
            Assert.Equal(Docs[2], hits[0].Text);
            await index.RemoveAsync("faq", "faq-2");
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.Set<VectorEntry>().CountAsync());
        }
    }
}
