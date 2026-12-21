# Security policy

IronNet handles authentication, authorization, hashing and encryption for the APIs that use it, so
security reports get priority over everything else.

## Supported versions

| Version | Supported |
|---|---|
| 1.0.x | Yes |

Fixes are released as a new patch version of every package (all IronNet packages share one version).

## Reporting a vulnerability

Please do **not** open a public issue, pull request or discussion for a vulnerability.

Report it privately on GitHub: **Security** tab → **Report a vulnerability**
(<https://github.com/murataltinisik/IronNet/security/advisories/new>). Include:

- the affected package(s) and version,
- what an attacker can do and under which configuration,
- steps or a minimal project to reproduce it,
- a suggested fix, if you have one.

You will get an answer within 7 days. Once a fix is ready, a new version is published to nuget.org
and a GitHub security advisory describes the issue, the affected versions and how to upgrade.
Reporters are credited in the advisory unless they ask not to be.

## Scope

In scope: the `IronNet.*` packages in this repository, the Web API template
([IronNet.TestAPI](https://github.com/murataltinisik/IronNet.TestAPI)) and the
[IronNet Client](https://github.com/murataltinisik/IronNet.Client) template.

Out of scope: vulnerabilities in third-party packages IronNet depends on (report them upstream;
IronNet's CI fails on known-vulnerable dependencies), and misconfiguration of an application, such as
a weak `Jwt:Secret` or secrets committed to git.
