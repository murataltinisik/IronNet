using System.Collections.Immutable;
using IronNet.Analyzers;
using IronNet.Core.Attributes;
using MediatR;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace IronNet.Tests;

public class AnalyzerTests
{
    private static readonly MetadataReference[] References = BuildReferences();

    private static MetadataReference[] BuildReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).ToList();
        paths.Add(typeof(CacheableAttribute).Assembly.Location);
        paths.Add(typeof(IRequest).Assembly.Location);
        paths.Add(typeof(IPipelineBehavior<,>).Assembly.Location);
        return paths.Distinct().Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
    }

    private static async Task<Diagnostic[]> Analyze(string code)
    {
        const string usings = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using IronNet.Core.Attributes;
            using IronNet.Core.Interfaces;
            using IronNet.Core.Recaptcha;
            using MediatR;

            """;
        var compilation = CSharpCompilation.Create("Snippet", [CSharpSyntaxTree.ParseText(usings + code)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var analyzed = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new IronNetAnalyzer()));
        return (await analyzed.GetAnalyzerDiagnosticsAsync()).OrderBy(d => d.Location.SourceSpan.Start).ToArray();
    }

    private static string[] Ids(Diagnostic[] diagnostics) => diagnostics.Select(d => d.Id).ToArray();

    [Fact]
    public async Task Unknown_cache_key_placeholders_are_reported()
    {
        var diagnostics = await Analyze("""
            public class Base { public int Page { get; set; } }

            [Cacheable("Products:{Page}:{Size}:{Secret}")]
            public class ListProducts : Base, IRequest<string>
            {
                public int Size { get; set; }
                private string Secret { get; set; } = "";
            }
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("IRN001", diagnostic.Id);
        Assert.Contains("'{Secret}'", diagnostic.GetMessage());
    }

    [Fact]
    public async Task Removals_without_a_cached_key_are_reported()
    {
        var diagnostics = await Analyze("""
            [Cacheable("Products:{Id}")] public class GetProduct : IRequest<string> { public int Id { get; set; } }
            [Cacheable("Products:list:{Page}")] public class ListProducts : IRequest<string> { public int Page { get; set; } }

            [CacheRemove("Products:{Id}")]
            [CacheRemove("Products:list", IsPrefix = true)]
            [CacheRemove("Products:", true)]
            [CacheRemove("Product:{Id}")]
            [CacheRemove("Orders", IsPrefix = true)]
            public class UpdateProduct : IRequest<string> { public int Id { get; set; } }
            """);

        Assert.Equal(["IRN002", "IRN002"], Ids(diagnostics));
        Assert.Contains("Product:{Id}", diagnostics[0].GetMessage());
        Assert.Contains("Orders", diagnostics[1].GetMessage());
    }

    [Fact]
    public async Task Attributes_without_their_interface_are_reported()
    {
        var diagnostics = await Analyze("""
            [Idempotent] public class Pay : IRequest<string> { }
            [Idempotent] public class PayOk : IRequest<string>, IIdempotentRequest { public string IdempotencyKey { get; set; } = ""; }
            [RequireRecaptcha] public class Register : IRequest<string> { }
            [RequireRecaptcha] public class RegisterOk : IRequest<string>, IRecaptchaRequest { public string RecaptchaToken { get; set; } = ""; }
            """);

        Assert.Equal(["IRN003", "IRN004"], Ids(diagnostics));
        Assert.Equal(DiagnosticSeverity.Error, diagnostics[1].Severity);
    }

    [Fact]
    public async Task Anonymous_access_with_requirements_is_reported()
    {
        var diagnostics = await Analyze("""
            [AllowAnonymousRequest, RequirePermission("Users.Delete"), RequireRole("ADMIN")]
            public class DeleteUser : IRequest<string> { }
            """);

        Assert.Equal(["IRN005", "IRN005"], Ids(diagnostics));
        Assert.Contains("[RequireRole]", diagnostics[0].GetMessage() + diagnostics[1].GetMessage());
    }

    [Fact]
    public async Task Behaviors_that_skip_requests_are_reported()
    {
        var diagnostics = await Analyze("""
            public class OldAudit<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
                where TRequest : IRequest<TResponse>
                where TResponse : class
            {
                public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken) => next(cancellationToken);
            }

            public class Fine<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
            {
                public Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken) => next(cancellationToken);
            }

            public class Ping : IRequest<string> { }
            public class OnlyPing : IPipelineBehavior<Ping, string>
            {
                public Task<string> Handle(Ping request, RequestHandlerDelegate<string> next, CancellationToken cancellationToken) => next(cancellationToken);
            }
            """);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("IRN006", diagnostic.Id);
        Assert.Contains("value type", diagnostic.GetMessage());
        Assert.Contains("return nothing", diagnostic.GetMessage());
    }

    [Fact]
    public void The_framework_behaviors_have_no_skipping_constraints()
    {
        foreach (Type behavior in typeof(IronNet.Behaviors.ValidationBehavior<,>).Assembly.GetTypes()
                     .Where(t => t.IsGenericTypeDefinition && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IPipelineBehavior<,>))))
        {
            Type[] parameters = behavior.GetGenericArguments();
            Assert.All(parameters, p => Assert.Empty(p.GetGenericParameterConstraints()));
            Assert.False(parameters[1].GenericParameterAttributes.HasFlag(System.Reflection.GenericParameterAttributes.ReferenceTypeConstraint), behavior.Name);
        }
    }

    [Fact]
    public void Prefix_matching_follows_placeholders()
    {
        Assert.True(IronNetAnalyzer.CanStartWith("Products:{Id}:details", "Products:"));
        Assert.True(IronNetAnalyzer.CanStartWith("Products:{Id}:details", "Products:{Id}:de"));
        Assert.True(IronNetAnalyzer.CanStartWith("Products:{Id}:details", "Products:42"));
        Assert.False(IronNetAnalyzer.CanStartWith("Products:{Id}:details", "Orders:"));
    }
}
