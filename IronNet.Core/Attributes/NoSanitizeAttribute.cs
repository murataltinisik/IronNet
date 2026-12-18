namespace IronNet.Core.Attributes;

/// <summary>
/// Excludes a property (or, on a class, every property of that request/DTO)
/// from XssSanitizationBehavior and SqlInjectionGuardBehavior.
/// <para>
/// Use it for values that must reach the handler byte-for-byte: passwords,
/// tokens, signatures, code snippets, SQL shown in a tutorial, Markdown.
/// Such values must then be encoded by whatever renders them. Properties
/// marked [SensitiveData] are skipped as well, since secrets are never
/// rendered as HTML and rewriting them would change the secret.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class)]
public class NoSanitizeAttribute : Attribute {}
