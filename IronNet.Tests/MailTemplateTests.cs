using System.Text.Json;
using IronNet.BackgroundJobs;
using IronNet.Core.Interfaces;
using IronNet.Core.Jobs;
using IronNet.Core.Mail;
using IronNet.Mail.Templates;
using Microsoft.Extensions.DependencyInjection;

namespace IronNet.Tests;

public class MailTemplateEngineTests
{
    private static string Render(string template, object model)
        => MailTemplate.Parse(template).Render(JsonSerializer.SerializeToElement(model));

    [Fact]
    public void Values_are_encoded_unless_triple_braced()
        => Assert.Equal("Hi &lt;b&gt;Ali&lt;/b&gt; <i>x</i>", Render("Hi {{ name }} {{{ Html }}}", new { Name = "<b>Ali</b>", Html = "<i>x</i>" }));

    [Fact]
    public void Conditions_loops_and_outer_scope()
        => Assert.Equal("[0:pen 2][1:ink 0]total!",
            Render("{{#each Items}}[{{@index}}:{{Name}} {{Qty}}]{{/each}}{{#if Paid}}total{{else}}due{{/if}}{{#unless Items}}none{{/unless}}{{#if Missing}}?{{/if}}!",
                new { Items = new[] { new { Name = "pen", Qty = 2 }, new { Name = "ink", Qty = 0 } }, Paid = true }));

    [Fact]
    public void Nested_paths_and_comments()
        => Assert.Equal("Istanbul", Render("{{! hidden }}{{ Address.City }}", new { Address = new { City = "Istanbul" } }));

    [Theory]
    [InlineData("{{#if x}}open")]
    [InlineData("{{/each}}")]
    [InlineData("{{ name ")]
    [InlineData("{{#each x}}{{/if}}")]
    public void Syntax_errors_are_reported(string template)
        => Assert.Throws<FormatException>(() => MailTemplate.Parse(template));

    [Fact]
    public void Html_to_text_keeps_links_and_lines()
        => Assert.Equal("Hello Ali\nReset: here (https://x.io/r)",
            TemplatedMailService.HtmlToText("<style>p{}</style><p>Hello <b>Ali</b></p><p>Reset: <a href=\"https://x.io/r\">here</a></p>"));
}

public sealed class TemplatedMailServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ironnet-mail").FullName;

    private sealed class CapturingMail : IMailService
    {
        public List<SmtpMailMessage> Sent { get; } = [];
        public Task SendAsync(SmtpMailMessage message, CancellationToken cancellationToken = default) { Sent.Add(message); return Task.CompletedTask; }
        public Task<BulkSmtpMailResult> SendBulkAsync(IEnumerable<string> recipients, string subject, string body, int batchSize = 20, TimeSpan? delayBetweenBatches = null, bool isHtml = true, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private ServiceProvider Build(CapturingMail mail, bool withJobs = false)
    {
        foreach (var (lang, subject) in new[] { ("en", "Reset your password"), ("tr", "Şifrenizi sıfırlayın") })
        {
            string dir = Directory.CreateDirectory(Path.Combine(_root, lang)).FullName;
            File.WriteAllText(Path.Combine(dir, "PasswordReset.html"), $"Subject: {subject}, {{{{ Name }}}}\n<p>{{{{ Name }}}}: <a href=\"{{{{ Link }}}}\">{{{{ App.Product }}}}</a></p>");
        }
        File.WriteAllText(Path.Combine(_root, "en", "_layout.html"), "<html><title>{{ subject }}</title><body>{{{ body }}}</body></html>");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IMailService>(mail);
        services.AddIronNetMailTemplates();
        services.Configure<MailTemplateOptions>(o => { o.TemplatesPath = _root; o.Globals["Product"] = "Shop"; });
        if (withJobs) services.AddIronNetBackgroundJobs(null, jobs => jobs.UseInMemory());
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Renders_with_language_layout_and_text_part()
    {
        var mail = new CapturingMail();
        var service = Build(mail).CreateScope().ServiceProvider.GetRequiredService<ITemplatedMailService>();

        await service.SendAsync(new TemplatedMail { To = ["a@x.io"], Template = "PasswordReset", Model = new { Name = "Ali", Link = "https://x.io/r?t=1&u=2" }, Language = "en-US" });

        var sent = Assert.Single(mail.Sent);
        Assert.Equal("Reset your password, Ali", sent.Subject);
        Assert.Equal("<html><title>Reset your password, Ali</title><body><p>Ali: <a href=\"https://x.io/r?t=1&amp;u=2\">Shop</a></p></body></html>", sent.Body);
        Assert.Equal("Ali: Shop (https://x.io/r?t=1&u=2)", sent.TextBody);

        var tr = await service.RenderAsync("PasswordReset", new { Name = "Ayşe" }, "tr");
        Assert.Equal("Şifrenizi sıfırlayın, Ayşe", tr.Subject);
        // No German template: falls back to the default language.
        Assert.Equal("Reset your password, x", (await service.RenderAsync("PasswordReset", new { Name = "x" }, "de")).Subject);
    }

    [Fact]
    public async Task Template_names_cannot_leave_the_folder()
        => await Assert.ThrowsAsync<ArgumentException>(() =>
            Build(new CapturingMail()).CreateScope().ServiceProvider.GetRequiredService<ITemplatedMailService>().RenderAsync("../secret", null));

    [Fact]
    public async Task Queued_mail_is_sent_by_the_worker()
    {
        var mail = new CapturingMail();
        var provider = Build(mail, withJobs: true);
        var service = provider.CreateScope().ServiceProvider.GetRequiredService<ITemplatedMailService>();

        await service.QueueAsync(new TemplatedMail { To = ["a@x.io"], Template = "PasswordReset", Model = new { Name = "Ali" }, Language = "tr" });
        Assert.Empty(mail.Sent);

        var worker = provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<BackgroundJobWorker>().Single();
        await worker.RunDueAsync(default);

        Assert.Equal("Şifrenizi sıfırlayın, Ali", Assert.Single(mail.Sent).Subject);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
