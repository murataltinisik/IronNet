namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a class as a business rule set, instructing the DI container
/// scanning logic to register it automatically as a scoped service.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class BusinessRuleAttribute : Attribute {}