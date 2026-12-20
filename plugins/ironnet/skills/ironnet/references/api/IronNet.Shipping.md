<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Shipping

## Registration

- `ShippingBuilder AddIronNetShipping(this IServiceCollection services, IConfiguration? configuration = null)`

## `ICargoProvider`

A cargo carrier. The shipment is identified by your `ReferenceKey`; the carrier's tracking number exists only after the branch takes the parcel in, so read it from `TrackAsync`.

- `string Name { get; }`: "yurtici", "aras", "mng", "surat".
- `Task<ShipmentResult> CreateAsync(ShipmentRequest request, CancellationToken cancellationToken = default)`
- `Task<bool> CancelAsync(string referenceKey, CancellationToken cancellationToken = default)`: Cancels a shipment not yet taken in; false when the carrier refuses (already on its way).
- `Task<TrackingInfo?> TrackAsync(string referenceKey, CancellationToken cancellationToken = default)`: The shipment's state; null when the carrier does not know the key.
- `string? TrackingUrl(string trackingNumber)`: The carrier's public tracking page for the customer.

## `ICargoProviders`

The carriers registered with AddIronNetShipping, by name.

- `IReadOnlyCollection<string> Names { get; }`
- `ICargoProvider Get(string name)`
