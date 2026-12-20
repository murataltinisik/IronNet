using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IronNet.EInvoice;

/// <summary>A registered e-Fatura user from GİB's user list (through the integrator).</summary>
public sealed record EInvoiceRecipient(string TaxNumber, string Title, IReadOnlyList<string> Aliases)
{
    /// <summary>The inbox (posta kutusu, "urn:mail:defaultpk@…") invoices go to; the first alias.</summary>
    public string? DefaultAlias => Aliases.Count > 0 ? Aliases[0] : null;
}

public enum EInvoiceStatus
{
    /// <summary>The integrator accepted the document and will sign and send it.</summary>
    Queued,
    /// <summary>Delivered to GİB (e-Arşiv: reported).</summary>
    Sent,
    /// <summary>Reached the buyer's inbox.</summary>
    Delivered,
    /// <summary>TICARIFATURA accepted by the buyer.</summary>
    Accepted,
    /// <summary>TICARIFATURA rejected by the buyer, or refused by GİB.</summary>
    Rejected,
    Failed,
    Cancelled
}

/// <summary>What the integrator answered.</summary>
public sealed record EInvoiceSubmission(Guid Uuid, string Number, EInvoiceStatus Status, string? Message = null);

/// <summary>A checked invoice with its totals and UBL-TR XML.</summary>
public sealed class EInvoiceDocument
{
    public required Invoice Invoice { get; init; }
    public required InvoiceTotals Totals { get; init; }
    public required byte[] Xml { get; init; }
    /// <summary>The buyer's inbox for e-Fatura; null for e-Arşiv.</summary>
    public string? RecipientAlias { get; init; }
}

/// <summary>
/// An e-invoice integrator (özel entegratör): signs documents with the
/// company's financial seal, delivers them through GİB and reports their state.
/// Each integrator has its own API and contract; implement this interface for
/// yours (an <see cref="InMemoryEInvoiceProvider"/> stands in for development
/// and tests).
/// </summary>
public interface IEInvoiceProvider
{
    /// <summary>The e-Fatura user with this VKN/TCKN, or null when the buyer is not registered (send e-Arşiv).</summary>
    Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default);

    Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default);

    Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default);
}

public interface IEInvoiceService
{
    /// <summary>
    /// The scenario for <paramref name="buyer"/>: e-Fatura (Basic, or Commercial when
    /// <paramref name="commercial"/>) for registered users, e-Arşiv for everyone else.
    /// </summary>
    Task<InvoiceProfile> ProfileForAsync(InvoiceParty buyer, bool commercial = false, CancellationToken cancellationToken = default);

    /// <summary>Checks the invoice and writes its XML; throws <see cref="InvalidInvoiceException"/>.</summary>
    EInvoiceDocument Prepare(Invoice invoice, string? recipientAlias = null);

    /// <summary>
    /// Prepares and sends the invoice. Refuses an e-Fatura to a buyer that is not
    /// registered and an e-Arşiv invoice to one that is (GİB rejects both).
    /// </summary>
    Task<EInvoiceSubmission> SendAsync(Invoice invoice, CancellationToken cancellationToken = default);
}

public sealed class EInvoiceService(IEInvoiceProvider provider) : IEInvoiceService
{
    public async Task<InvoiceProfile> ProfileForAsync(InvoiceParty buyer, bool commercial = false, CancellationToken cancellationToken = default)
    {
        var recipient = await provider.FindRecipientAsync(buyer.TaxNumber, cancellationToken);
        return recipient is null ? InvoiceProfile.Archive : commercial ? InvoiceProfile.Commercial : InvoiceProfile.Basic;
    }

    public EInvoiceDocument Prepare(Invoice invoice, string? recipientAlias = null)
    {
        var errors = InvoiceChecks.Validate(invoice);
        if (errors.Count > 0) throw new InvalidInvoiceException(errors);
        var totals = InvoiceTotals.Of(invoice);
        return new EInvoiceDocument { Invoice = invoice, Totals = totals, Xml = UblWriter.ToBytes(invoice, totals), RecipientAlias = recipientAlias };
    }

    public async Task<EInvoiceSubmission> SendAsync(Invoice invoice, CancellationToken cancellationToken = default)
    {
        var recipient = await provider.FindRecipientAsync(invoice.Buyer.TaxNumber, cancellationToken);
        if (invoice.Profile == InvoiceProfile.Archive && recipient is not null)
            throw new InvalidInvoiceException(["Profile: the buyer is an e-Fatura user; send an e-Fatura (TEMELFATURA or TICARIFATURA)."]);
        if (invoice.Profile != InvoiceProfile.Archive && recipient is null)
            throw new InvalidInvoiceException(["Profile: the buyer is not an e-Fatura user; send an e-Arşiv invoice."]);

        var document = Prepare(invoice, recipient?.DefaultAlias);
        return await provider.SendAsync(document, cancellationToken);
    }
}

/// <summary>
/// An integrator stand-in that keeps everything in memory: register buyers as
/// e-Fatura users with <see cref="Register"/>, read what was sent from <see cref="Sent"/>.
/// </summary>
public sealed class InMemoryEInvoiceProvider : IEInvoiceProvider
{
    private readonly ConcurrentDictionary<string, EInvoiceRecipient> _users = new();
    private readonly ConcurrentDictionary<Guid, (EInvoiceDocument Document, EInvoiceSubmission State)> _sent = new();

    public IReadOnlyList<EInvoiceDocument> Sent => _sent.Values.Select(v => v.Document).ToList();

    public InMemoryEInvoiceProvider Register(string taxNumber, string title, string alias = "urn:mail:defaultpk@example.com")
    {
        _users[taxNumber] = new EInvoiceRecipient(taxNumber, title, [alias]);
        return this;
    }

    public Task<EInvoiceRecipient?> FindRecipientAsync(string taxNumber, CancellationToken cancellationToken = default)
        => Task.FromResult(_users.TryGetValue(taxNumber, out var user) ? user : null);

    public Task<EInvoiceSubmission> SendAsync(EInvoiceDocument document, CancellationToken cancellationToken = default)
    {
        // A number or ETTN used twice is refused, as GİB does.
        if (_sent.ContainsKey(document.Invoice.Uuid) || _sent.Values.Any(v => v.Document.Invoice.Number == document.Invoice.Number))
            return Task.FromResult(new EInvoiceSubmission(document.Invoice.Uuid, document.Invoice.Number, EInvoiceStatus.Failed, "Duplicate invoice number or UUID."));

        var state = new EInvoiceSubmission(document.Invoice.Uuid, document.Invoice.Number, EInvoiceStatus.Sent);
        _sent[document.Invoice.Uuid] = (document, state);
        return Task.FromResult(state);
    }

    public Task<EInvoiceSubmission?> GetStatusAsync(Guid uuid, CancellationToken cancellationToken = default)
        => Task.FromResult(_sent.TryGetValue(uuid, out var entry) ? entry.State : null);
}

public static class EInvoiceExtensions
{
    /// <summary>
    /// The e-invoice service. Register your integrator as IEInvoiceProvider, or
    /// pass <paramref name="inMemory"/> for development and tests.
    /// </summary>
    public static IServiceCollection AddIronNetEInvoice(this IServiceCollection services, bool inMemory = false)
    {
        if (inMemory)
        {
            services.TryAddSingleton<InMemoryEInvoiceProvider>();
            services.TryAddSingleton<IEInvoiceProvider>(sp => sp.GetRequiredService<InMemoryEInvoiceProvider>());
        }
        services.TryAddScoped<IEInvoiceService, EInvoiceService>();
        return services;
    }

    /// <summary>e-İrsaliye. Register your integrator as IEDespatchProvider, or pass <paramref name="inMemory"/>.</summary>
    public static IServiceCollection AddIronNetEDespatch(this IServiceCollection services, bool inMemory = false)
    {
        if (inMemory)
        {
            services.TryAddSingleton<InMemoryEDespatchProvider>();
            services.TryAddSingleton<IEDespatchProvider>(sp => sp.GetRequiredService<InMemoryEDespatchProvider>());
        }
        services.TryAddScoped<IEDespatchService, EDespatchService>();
        return services;
    }

    /// <summary>e-SMM. Register your integrator as IESmmProvider, or pass <paramref name="inMemory"/>.</summary>
    public static IServiceCollection AddIronNetESmm(this IServiceCollection services, bool inMemory = false)
    {
        if (inMemory)
        {
            services.TryAddSingleton<InMemoryESmmProvider>();
            services.TryAddSingleton<IESmmProvider>(sp => sp.GetRequiredService<InMemoryESmmProvider>());
        }
        services.TryAddScoped<IESmmService, ESmmService>();
        return services;
    }
}
