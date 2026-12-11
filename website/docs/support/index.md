# Getting Help

MessageTransit is maintained independently. Help is available through GitHub issues; there is no commercial support service, community chat or discussion forum.

## Report a problem

Report a reproducible problem with the [bug report form](https://github.com/JacobChwastek/MessageTransit/issues/new?template=bug_report.yml). Include:

- the exact MessageTransit package versions, or the source commit and branch for a local build;
- the .NET SDK and runtime versions, the operating system, and the affected transport or persistence provider;
- the broker or database versions and the relevant configuration, with credentials removed;
- a small project or code sample, the steps to run it, and the expected and actual behavior;
- the exception details and logs from application startup through the failing operation.

If the problem appeared after migrating an application to MessageTransit (see the [migration guides](../migration/namespace-and-wire.md)), say whether queues, message envelopes or stored saga state came from the earlier system.

## Collect application logs

MessageTransit logs through `Microsoft.Extensions.Logging`. Configure a logging provider in the host application, and set the `MessageTransit` category to `Debug` while you reproduce the problem:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "MessageTransit": "Debug"
    }
  }
}
```

Capture the logs from startup through the failing operation, then restore the usual log level. Remove credentials, connection strings, personal data and message contents before you share them.

## Report a vulnerability

Do not post a suspected vulnerability in a public issue. Report it privately through the repository's [vulnerability reporting form](https://github.com/JacobChwastek/MessageTransit/security/advisories/new). The maintainer reviews reports on a best-effort basis.
