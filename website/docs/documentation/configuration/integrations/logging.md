# Logging

MessageTransit uses [`Microsoft.Extensions.Logging`](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/logging/), so it uses the logging
configuration that is already registered in the container.

## Configuration

Because MessageTransit integrates with `Microsoft.Extensions.Logging`, no additional logging configuration is required.
Applications that use the .NET generic host, such as ASP.NET Core applications and worker services, get a basic logging setup by default.

## Serilog

[Serilog](https://serilog.net/) works well with MessageTransit. A typical starting configuration is shown below.

```sh
dotnet add package Serilog.Extensions.Hosting
dotnet add package Serilog
dotnet add package Serilog.Sinks.Console
```

```csharp
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog((services, log) =>
{
    if (builder.Environment.IsProduction())
        log.MinimumLevel.Information();
    else
        log.MinimumLevel.Debug();

    log.MinimumLevel.Override("Microsoft", LogEventLevel.Warning);
    log.MinimumLevel.Override("Quartz", LogEventLevel.Information);
    log.WriteTo.Console();
});
```

## Other Loggers

For applications that are not using MessageTransit's container-based configuration (`AddMessageTransit`) or for those with non-standard log configurations, it's possible to explicitly configure MessageTransit so that it uses a provided `ILoggerFactory`.

```csharp
ILoggerFactory loggerFactory = LoggerFactory.Create(builder => builder.AddConsole());

var busControl = Bus.Factory.CreateUsingRabbitMq(cfg =>
{
    LogContext.ConfigureCurrentLogContext(loggerFactory);
});
```

This _must_ be specified within the bus configuration so that the provided `ILoggerFactory` is used.
