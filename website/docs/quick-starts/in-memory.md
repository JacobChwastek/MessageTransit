# In Memory

This tutorial will get you from zero to up and running with [In Memory](../documentation/transports/in-memory.md) and MessageTransit.

## Prerequisites

This example requires the .NET 10 SDK.

## Create the Project

Create a worker service and add the MessageTransit package.

```bash
$ dotnet new worker -n GettingStarted
$ cd GettingStarted
$ dotnet add package MessageTransit
```

## Project Overview

The worker template creates two class files:

- `Program.cs` is the standard entry point, where the host is configured.
- `Worker.cs` is a background service, which you replace below.

## Configure MessageTransit

Replace the contents of `Program.cs` with the following. It registers MessageTransit with the in-memory transport, adds every consumer in the project, and keeps the background service.

```csharp
using GettingStarted;
using MessageTransit;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddMessageTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();

    x.AddConsumers(typeof(Program).Assembly);

    x.UsingInMemory((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });
});

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
```

## Create a Contract

Create a `Contracts` folder in the root of your project, and within that folder create a file named `GettingStarted.cs` with the following contents:

```csharp
namespace GettingStarted.Contracts;

public record GettingStarted
{
    public required string Value { get; init; }
}
```

## Publish from the Background Service

Replace the contents of `Worker.cs` with the following:

```csharp
namespace GettingStarted;

using System;
using System.Threading;
using System.Threading.Tasks;
using Contracts;
using MessageTransit;
using Microsoft.Extensions.Hosting;

public class Worker : BackgroundService
{
    readonly IBus _bus;

    public Worker(IBus bus)
    {
        _bus = bus;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await _bus.Publish(new GettingStarted { Value = $"The time is {DateTimeOffset.Now}" }, stoppingToken);

            await Task.Delay(1000, stoppingToken);
        }
    }
}
```

## Create a Consumer

Create a `Consumers` folder in the root of your project, and within that folder create a file named `GettingStartedConsumer.cs` with the following contents:

```csharp
namespace GettingStarted.Consumers;

using System.Threading.Tasks;
using Contracts;
using MessageTransit;
using Microsoft.Extensions.Logging;

public class GettingStartedConsumer :
    IConsumer<GettingStarted>
{
    readonly ILogger<GettingStartedConsumer> _logger;

    public GettingStartedConsumer(ILogger<GettingStartedConsumer> logger)
    {
        _logger = logger;
    }

    public Task Consume(ConsumeContext<GettingStarted> context)
    {
        _logger.LogInformation("Received Text: {Text}", context.Message.Value);
        return Task.CompletedTask;
    }
}
```

## Run the Project

```bash
$ dotnet run
```

The consumer logs each message the background service publishes (press Control+C to exit). The output looks similar to the following; times, date formats and paths depend on your machine, and some lines are omitted.

```text
info: MessageTransit[0]
      Configured endpoint getting-started, Consumer: GettingStarted.Consumers.GettingStartedConsumer
info: MessageTransit[0]
      Bus started: loopback://localhost/
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:49 +01:00
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:51 +01:00
```
