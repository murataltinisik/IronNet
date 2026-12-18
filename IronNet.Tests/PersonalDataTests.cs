using System.Text.Json;
using IronNet.Core.Attributes;
using IronNet.Core.Entity;
using IronNet.Data.Conventions;
using IronNet.Data.History;
using IronNet.Data.Privacy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace IronNet.Tests;

[TrackChanges, DataSubject(nameof(Id))]
public class Member : Entity<Guid>
{
    [PersonalData(ErasureMode.Unique)] public string Email { get; set; } = string.Empty;
    [PersonalData] public string FullName { get; set; } = string.Empty;
    [PersonalData] public string? Phone { get; set; }
    [PersonalData] public int BirthYear { get; set; }
    public string Plan { get; set; } = "free";
}

public class MemberInvoice : Entity<int>
{
    [DataSubject] public Guid MemberId { get; set; }
    [PersonalData(ErasureMode.Keep)] public string BillingAddress { get; set; } = string.Empty;
    public decimal Total { get; set; }
}

[EraseByDeleting]
public class MemberMessage : Entity<int>
{
    [DataSubject] public string AuthorId { get; set; } = string.Empty;
    [DataSubject] public string? RecipientId { get; set; }
    [PersonalData] public string Text { get; set; } = string.Empty;
}

public class PrivacyContext(DbContextOptions<PrivacyContext> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();
    public DbSet<MemberInvoice> Invoices => Set<MemberInvoice>();
    public DbSet<MemberMessage> Messages => Set<MemberMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyIronNetConventions().ApplyIronNetChangeHistory();
    }
}

public class PersonalDataTests
{
    [Fact]
    public async Task Export_and_erasure_cover_every_row_of_the_subject()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<PrivacyContext>().UseSqlite(connection).UseIronNet().UseIronNetChangeHistory().Options;
        await using var context = new PrivacyContext(options);
        await context.Database.EnsureCreatedAsync();

        var ali = new Member { Id = Guid.NewGuid(), Email = "ali@x.com", FullName = "Ali Veli", Phone = "555", BirthYear = 1990 };
        var ayse = new Member { Id = Guid.NewGuid(), Email = "ayse@x.com", FullName = "Ayşe", BirthYear = 1985 };
        context.AddRange(ali, ayse,
            new MemberInvoice { MemberId = ali.Id, BillingAddress = "Ankara", Total = 10 },
            new MemberInvoice { MemberId = ayse.Id, BillingAddress = "İzmir", Total = 20 },
            new MemberMessage { AuthorId = ali.Id.ToString(), Text = "hello" },
            new MemberMessage { AuthorId = ayse.Id.ToString(), RecipientId = ali.Id.ToString(), Text = "hi Ali" },
            new MemberMessage { AuthorId = ayse.Id.ToString(), Text = "unrelated" });
        await context.SaveChangesAsync();

        // A soft-deleted row is still the subject's data.
        var oldInvoice = new MemberInvoice { MemberId = ali.Id, BillingAddress = "Bursa", IsDeleted = true };
        context.Add(oldInvoice);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        IPersonalDataService privacy = new PersonalDataService<PrivacyContext>(context);
        var export = await privacy.ExportAsync(ali.Id.ToString());
        Assert.Equal("Ali Veli", export.Data["Member"].Single()["FullName"]);
        Assert.False(export.Data["Member"].Single().ContainsKey("Plan"));
        Assert.Equal(["Ankara", "Bursa"], export.Data["MemberInvoice"].Select(r => r["BillingAddress"]).Order());
        Assert.Equal(2, export.Data["MemberMessage"].Count);
        Assert.Contains("Ali Veli", JsonSerializer.Deserialize<JsonElement>(export.ToJson()).GetRawText());

        // History was written before erasure; [PersonalData] is masked already.
        var created = await context.HistoryOf<Member>(ali.Id).SingleAsync();
        Assert.DoesNotContain("Ali Veli", created.Changes);
        Assert.Contains("free", created.Changes);

        var report = await privacy.EraseAsync(ali.Id.ToString());
        context.ChangeTracker.Clear();
        Assert.Equal(1, report.Anonymized["Member"]);
        Assert.Equal(2, report.Deleted["MemberMessage"]);

        var erased = await context.Members.SingleAsync(m => m.Id == ali.Id);
        Assert.StartsWith("erased-", erased.Email);
        Assert.Equal(("[erased]", null, 0, "free"), (erased.FullName, erased.Phone, erased.BirthYear, erased.Plan));
        Assert.Equal("Ayşe", (await context.Members.SingleAsync(m => m.Id == ayse.Id)).FullName);

        // Kept for legal retention; the other member's data is untouched.
        Assert.Equal(["Ankara", "Bursa", "İzmir"], (await context.Invoices.IgnoreQueryFilters().Select(i => i.BillingAddress).ToListAsync()).Order());
        Assert.Equal(["unrelated"], await context.Messages.IgnoreQueryFilters().Select(m => m.Text).ToListAsync());

        Assert.Empty((await privacy.ExportAsync(Guid.NewGuid().ToString())).Data);
        Assert.DoesNotContain("Member", (await privacy.ExportAsync("not-a-guid")).Data.Keys);
    }

    [Fact]
    public async Task Old_history_entries_are_scrubbed()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await using var context = new PrivacyContext(new DbContextOptionsBuilder<PrivacyContext>().UseSqlite(connection).UseIronNet().Options);
        await context.Database.EnsureCreatedAsync();

        var id = Guid.NewGuid();
        context.Add(new Member { Id = id, Email = "e@x", FullName = "Old Name" });
        // Written before the field was marked personal: the value is in clear text.
        context.Add(new EntityChange
        {
            EntityName = "Member", EntityId = id.ToString(), Action = "Updated", OccurredAt = DateTime.UtcNow,
            Changes = """[{"field":"FullName","old":"Older Name","new":"Old Name"},{"field":"Plan","old":"free","new":"pro"}]"""
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var report = await new PersonalDataService<PrivacyContext>(context).EraseAsync(id.ToString());
        Assert.Equal(1, report.HistoryScrubbed);
        string changes = (await context.Set<EntityChange>().SingleAsync()).Changes;
        Assert.DoesNotContain("Old Name", changes);
        Assert.DoesNotContain("Older Name", changes);
        Assert.Contains("pro", changes);
    }
}
