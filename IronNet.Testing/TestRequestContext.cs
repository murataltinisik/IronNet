using IronNet.Core.Interfaces;
using IronNet.Core.Recaptcha;

namespace IronNet.Testing;

/// <summary>The client address and user agent of test requests; change them to test rate limits per IP.</summary>
public sealed class TestIpService : IIpService
{
    public string? IpAddress { get; set; } = "203.0.113.10";
    public string? UserAgent { get; set; } = "IronNet.Testing";

    public string? GetIpAddress() => IpAddress;
    public string? GetUserAgent() => UserAgent;
}

/// <summary>
/// reCAPTCHA answers without calling Google: every token passes with score 0.9
/// unless the test sets <see cref="Result"/> or lists tokens in <see cref="RejectedTokens"/>.
/// </summary>
public sealed class TestRecaptcha : IRecaptchaService
{
    public RecaptchaResult Result { get; set; } = new(true, 0.9);
    public HashSet<string> RejectedTokens { get; } = [];
    public List<string> VerifiedTokens { get; } = [];

    public Task<RecaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken = default)
    {
        lock (VerifiedTokens) VerifiedTokens.Add(token);
        return Task.FromResult(RejectedTokens.Contains(token) ? new RecaptchaResult(false, 0) : Result);
    }
}

/// <summary>
/// A unit of work without a database, for hosts that test handlers with fakes.
/// It counts commits so a test can see whether a command saved.
/// </summary>
public sealed class TestUnitOfWork : IUnitOfWork
{
    private int _saves;

    public int SaveCount => _saves;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _saves);
        return Task.FromResult(0);
    }

    public void Dispose() { }
}
