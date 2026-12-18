using IronNet.Behaviors;
using IronNet.Core.Attributes;
using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using MediatR;

namespace IronNet.Tests;

public class AuthorizationTests
{
    [AllowApiKey]
    public class Export : IRequest<string>;

    private sealed class Anonymous : ICurrentUserService
    {
        public string? FamilyId => null;
        public bool IsAuthenticated => false;
        public string? UserId => null;
        public bool IsInRole(string role) => false;
        public bool HasPermission(string permission) => false;
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
    }

    private sealed class Echo : ILocalizationService
    {
        public string CurrentLocale => "en";
        public void SetLocale(string language) { }
        public string Translate(string key, string language, params object[] args) => key;
        public string Translate(string key, params object[] args) => key;
    }

    [Fact]
    public async Task Api_key_endpoint_is_closed_until_a_key_was_verified()
    {
        var context = new ApiKeyContext();
        var behavior = new AuthorizationBehavior<Export, string>(new Echo(), new Anonymous(), context);

        await Assert.ThrowsAsync<UnauthenticatedException>(() => behavior.Handle(new Export(), _ => Task.FromResult("data"), default));

        context.MarkAuthenticated("key-prefix");
        Assert.Equal("data", await behavior.Handle(new Export(), _ => Task.FromResult("data"), default));
    }
}
