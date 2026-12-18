namespace IronNet.Core.Attributes;

/// <summary>
/// The request runs only while the feature flag is on for the caller;
/// otherwise it fails with 404 (the feature does not exist for them).
/// Several attributes must all be on.
/// <code>[FeatureGate("NewCheckout")] public class PlaceOrderCommand : IRequest&lt;...&gt;</code>
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class FeatureGateAttribute(string feature) : Attribute
{
    public string Feature { get; } = feature;
}
