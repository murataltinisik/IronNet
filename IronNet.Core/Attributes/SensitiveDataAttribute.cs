namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a property as containing sensitive data (e.g. password, secret,
/// credit card number). When the containing object is serialized for
/// audit/logging purposes, the property's value is replaced with a
/// masked placeholder instead of being written as-is.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public class SensitiveDataAttribute : Attribute {}