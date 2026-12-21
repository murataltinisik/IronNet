# Contributing to IronNet

Thanks for helping. Bug reports, documentation fixes and pull requests are all welcome.

## Before you start

- **Bugs:** open an issue with the bug template: the package and version, what you expected, what
  happened, and a minimal way to reproduce it.
- **New features:** open an issue first and describe the use case. A short discussion saves you from
  writing code that does not fit the framework.
- **Security issues:** never in a public issue. See [SECURITY.md](SECURITY.md).

## Building and testing

You need the .NET 10 SDK. Some tests use Redis and RabbitMQ; without them those tests are skipped.

```bash
dotnet build IronNet.sln
dotnet test IronNet.Tests
```

With the services running locally:

```bash
IRONNET_REDIS=localhost:6379 IRONNET_RABBITMQ=amqp://guest:guest@localhost:5672/ dotnet test IronNet.Tests
```

## Making a change

1. Fork the repository and create a branch from `master`.
2. Keep the change focused: one fix or feature per pull request.
3. Add or update tests in `IronNet.Tests` for every behavior change.
4. Public APIs get XML comments; they ship in the packages and show up in IntelliSense.
5. Package versions are only changed in `Directory.Packages.props`. A new dependency needs a reason in
   the pull request (license, size, maintenance).
6. If you change a public API or behavior, update [GUIDE.md](GUIDE.md) and add a line to the
   `Unreleased` section of [CHANGELOG.md](CHANGELOG.md).
7. Regenerate the Claude skill's references, which are built from the guide, the changelog and the
   source (CI fails if they are out of date):

   ```bash
   python3 scripts/build-skill.py
   ```

8. Make sure `dotnet build` has no new warnings and `dotnet test` passes, then open the pull request
   and fill in its template.

## Code style

- Follow the style of the surrounding code. The analyzers in `IronNet.Analyzers` flag the framework's
  own rules (for example `SaveChanges` in a handler).
- Comments explain *why*, not *what*.
- No breaking change to a public API without discussion; prefer a new overload or option.

## License

By contributing you agree that your contribution is licensed under the [MIT license](LICENSE).
Please follow the [code of conduct](CODE_OF_CONDUCT.md).
