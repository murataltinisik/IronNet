using IronNet.Behaviors;
using IronNet.Behaviors.Options;
using IronNet.Caching.Memory;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Security.Encryption;
using IronNet.Security.Totp;
using IronNet.Security.TwoFactor;
using MediatR;
using Microsoft.Extensions.Options;

namespace IronNet.Tests;

public class TwoFactorServiceTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly TotpService _totp = new();
    private readonly TwoFactorService _service;

    public TwoFactorServiceTests()
        => _service = new TwoFactorService(_totp,
            new EncryptionService(Options.Create(new EncryptionOptions { Key = "test-key" })),
            new MemoryCacheService(), _clock);

    [Fact]
    public async Task A_code_is_accepted_once()
    {
        var setup = _service.BeginSetup("Shop", "ali@x.io");
        Assert.StartsWith("otpauth://totp/", setup.ProvisioningUri);

        string code = _totp.GenerateCode(setup.Secret, _clock.Now);
        Assert.True(await _service.VerifyCodeAsync("u1", setup.Secret, code));
        Assert.False(await _service.VerifyCodeAsync("u1", setup.Secret, code));
        Assert.False(await _service.VerifyCodeAsync("u1", setup.Secret, "000000x"));
    }

    [Fact]
    public void Recovery_codes_match_once_case_and_dash_insensitive()
    {
        var set = _service.GenerateRecoveryCodes(5);
        Assert.Equal(5, set.Codes.Distinct().Count());
        Assert.DoesNotContain(set.Codes[0], string.Join(",", set.Hashes));

        Assert.Equal(2, _service.VerifyRecoveryCode(set.Codes[2].ToLowerInvariant().Replace("-", ""), set.Hashes));
        Assert.Equal(-1, _service.VerifyRecoveryCode("AAAA-BBBB", set.Hashes));
    }

    [Fact]
    public void Remembered_device_is_bound_to_user_stamp_and_time()
    {
        string token = _service.IssueRememberDeviceToken("u1", "stamp-1", TimeSpan.FromDays(30));

        Assert.True(_service.IsDeviceRemembered(token, "u1", "stamp-1"));
        Assert.False(_service.IsDeviceRemembered(token, "u2", "stamp-1"));
        Assert.False(_service.IsDeviceRemembered(token, "u1", "stamp-2"));
        Assert.False(_service.IsDeviceRemembered(token + "x", "u1", "stamp-1"));

        _clock.Now = _clock.Now.AddDays(31);
        Assert.False(_service.IsDeviceRemembered(token, "u1", "stamp-1"));
    }
}

public class TwoFactorAndPermissionVersionBehaviorTests
{
    private sealed class User(bool mfa, string role = "USER", string? pv = null) : ICurrentUserService
    {
        public string? FamilyId => null;
        public bool IsAuthenticated => true;
        public string? UserId => "u1";
        public bool IsInRole(string r) => r == role;
        public bool HasPermission(string permission) => false;
        public IReadOnlyCollection<string> Roles => [role];
        public IReadOnlyCollection<string> Permissions => [];
        public string? GetClaim(string claimType) => claimType == "pv" ? pv : null;
        public bool IsTwoFactorAuthenticated => mfa;
    }

    private sealed class Echo : ILocalizationService
    {
        public string CurrentLocale => "en";
        public void SetLocale(string language) { }
        public string Translate(string key, string language, params object[] args) => key;
        public string Translate(string key, params object[] args) => key;
    }

    [RequireTwoFactor] public class CreateApiKey : IRequest<string>;
    public class ListOrders : IRequest<string>;
    [AllowWithoutTwoFactor] public class SetupTwoFactor : IRequest<string>;

    private static Task<string> Run<T>(ICurrentUserService user, T request, params string[] roles) where T : IRequest<string>
        => new TwoFactorBehavior<T, string>(user, new Echo(), Options.Create(new TwoFactorOptions { RequiredForRoles = roles }))
            .Handle(request, _ => Task.FromResult("ok"), default);

    [Fact]
    public async Task Two_factor_by_attribute_and_by_role()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => Run(new User(mfa: false), new CreateApiKey()));
        Assert.Equal("ok", await Run(new User(mfa: true), new CreateApiKey()));

        Assert.Equal("ok", await Run(new User(false), new ListOrders()));
        await Assert.ThrowsAsync<ForbiddenException>(() => Run(new User(false, "ADMIN"), new ListOrders(), "ADMIN"));
        Assert.Equal("ok", await Run(new User(false, "ADMIN"), new SetupTwoFactor(), "ADMIN"));
    }

    [Fact]
    public async Task Outdated_permission_version_is_rejected()
    {
        var versions = new PermissionVersionService(new MemoryCacheService());
        string issued = await versions.GetVersionAsync("u1");

        Task<string> Run(string? pv) => new PermissionVersionBehavior<ListOrders, string>(new User(true, pv: pv), versions, new Echo())
            .Handle(new ListOrders(), _ => Task.FromResult("ok"), default);

        Assert.Equal("ok", await Run(issued));
        Assert.Equal("ok", await Run(null)); // tokens without the claim are not checked

        await versions.InvalidateUserAsync("u1");
        await Assert.ThrowsAsync<UnauthenticatedException>(() => Run(issued));

        string renewed = await versions.GetVersionAsync("u1");
        Assert.Equal("ok", await Run(renewed));

        await versions.InvalidateAllAsync();
        await Assert.ThrowsAsync<UnauthenticatedException>(() => Run(renewed));
    }
}
