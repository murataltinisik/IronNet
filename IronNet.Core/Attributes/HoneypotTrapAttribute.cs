namespace IronNet.Core.Attributes;

/// <summary>
/// Marks a controller (or action) as a honeypot trap endpoint — a decoy
/// route that no legitimate client ever calls. Read from endpoint
/// metadata by HoneypotMiddleware after routing resolves the matched
/// endpoint; when present, the middleware reports the hit to
/// IHoneypotTrapHandler before the controller action runs.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class HoneypotTrapAttribute : Attribute {}
