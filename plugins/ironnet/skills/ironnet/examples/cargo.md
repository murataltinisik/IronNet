# Shipping a paid order and tracking it

API and settings in `references/turkiye.md` → Cargo.

```csharp
builder.Services.AddIronNetShipping(builder.Configuration).AddYurtici();   // .AddAras(), .AddMng(), .AddSurat(); .AddInMemory() in tests
```

Accounts go to `.env` (`IronNet__Services__Shipping__Yurtici__Username=…`); start with `UseTest: true`.

## Create the shipment (an operator)

```csharp
[RequirePermission("Orders.Ship")]
[SingleInstance("ship:{OrderId}")]          // two clicks must not create two shipments
[CacheRemove("Orders", true)]
public class ShipOrderCommand : ICommand<bool> { public Guid OrderId { get; set; } public int Desi { get; set; } }

public class ShipOrderHandler(IOrderRepository orders, OrderBusinessRules rules, ICargoProvider cargo, ILocalizationService localization)
    : IRequestHandler<ShipOrderCommand, bool>
{
    public async Task<bool> Handle(ShipOrderCommand request, CancellationToken cancellationToken)
    {
        Order order = await rules.MustBePaidAndNotShippedAsync(request.OrderId, cancellationToken);
        var result = await cargo.CreateAsync(new ShipmentRequest
        {
            ReferenceKey = order.Number,                     // ours: tracking and cancel use it
            Receiver = new ShipmentReceiver { Name = order.ShipName, Address = order.ShipAddress, City = order.ShipCity,
                District = order.ShipDistrict, Phone = order.ShipPhone },
            Pieces = 1, Desi = request.Desi,
        }, cancellationToken);
        if (!result.Succeeded) throw new ShipmentRefusedException(localization.Translate("Exceptions.Order.ShipmentRefused", result.Message ?? ""));

        order.Status = OrderStatus.Shipped;
        order.Carrier = cargo.Name;
        await orders.UpdateAsync(order, cancellationToken);
        return true;
    }
}
```

A refused shipment is a result, not an exception; `CargoProviderException` means the carrier was unreachable.

## Track with a job, not on page views

```csharp
public record TrackShipments : IBackgroundJob;

public class TrackShipmentsHandler(IOrderRepository orders, ICargoProviders carriers, IUnitOfWork unitOfWork)
    : IBackgroundJobHandler<TrackShipments>
{
    public async Task ExecuteAsync(TrackShipments job, CancellationToken cancellationToken)
    {
        var shipped = await orders.GetAllAsync(predicate: o => o.Status == OrderStatus.Shipped, enableTracking: true,
            cancellationToken: cancellationToken);
        foreach (var order in shipped)
        {
            var info = await carriers.Get(order.Carrier!).TrackAsync(order.Number, cancellationToken);
            if (info is null) continue;
            order.TrackingNumber ??= info.TrackingNumber;
            order.TrackingUrl ??= info.TrackingUrl;
            if (info.Status == ShipmentStatus.Delivered) order.Status = OrderStatus.Delivered;
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);   // a job runs outside a command's transaction
    }
}
// Program.cs, in AddIronNetBackgroundJobs: .AddRecurring<TrackShipments>("track-shipments", "0 */2 * * *",
//     TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"))
```

The implementations follow the carriers' documents and were not tested against live services: run each against its
test environment with the user's account first.
