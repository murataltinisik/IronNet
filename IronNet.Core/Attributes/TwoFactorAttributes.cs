namespace IronNet.Core.Attributes;

/// <summary>
/// The request is allowed only for a user who signed in with a second
/// factor (token claim "amr" contains "mfa"). Use it on sensitive actions
/// such as changing the e-mail address or creating API keys.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class RequireTwoFactorAttribute : Attribute;

/// <summary>
/// Exempts a request from TwoFactor:RequiredForRoles, e.g. the endpoints a
/// user needs to set up two-factor authentication in the first place.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class AllowWithoutTwoFactorAttribute : Attribute;
