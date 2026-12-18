using System.Collections.Concurrent;
using IronNet.Core.Messaging;

namespace IronNet.Testing;

/// <summary>Records text messages instead of sending them.</summary>
public sealed class TestSmsSender : ISmsSender
{
    private readonly ConcurrentQueue<SmsMessage> _sent = new();

    public IReadOnlyList<SmsMessage> Sent => _sent.ToArray();

    /// <summary>Set to make the next sends fail, as a refused gateway would.</summary>
    public bool Fail { get; set; }

    public Task<SmsResult> SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        if (Fail) throw new MessagingException("TestSmsSender: failing on purpose.");
        _sent.Enqueue(message);
        return Task.FromResult(new SmsResult(Guid.NewGuid().ToString("N")));
    }
}

/// <summary>Records push notifications; tokens in <see cref="DeadTokens"/> are reported invalid.</summary>
public sealed class TestPushSender : IPushSender
{
    private readonly ConcurrentQueue<PushMessage> _sent = new();

    public IReadOnlyList<PushMessage> Sent => _sent.ToArray();
    public HashSet<string> DeadTokens { get; } = [];

    public Task<PushResult> SendAsync(PushMessage message, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue(message);
        var dead = message.Tokens.Where(DeadTokens.Contains).ToList();
        return Task.FromResult(new PushResult(message.Tokens.Count - dead.Count, dead));
    }
}
