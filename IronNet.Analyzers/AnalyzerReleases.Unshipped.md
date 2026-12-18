; Unshipped analyzer release
; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
IRN001 | IronNet | Warning | Cache key placeholder matches no property
IRN002 | IronNet | Info | Cache removal matches no cached key
IRN003 | IronNet | Warning | [Idempotent] request without an idempotency key
IRN004 | IronNet | Error | [RequireRecaptcha] request without a token
IRN005 | IronNet | Warning | [AllowAnonymousRequest] overrides access requirements
IRN006 | IronNet | Warning | Pipeline behavior is skipped for some requests
