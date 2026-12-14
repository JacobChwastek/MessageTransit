# Azure Service Bus Quick Start

> [!WARNING]
> `MessageTransit.Azure.ServiceBus.Core` is not yet published on NuGet.org. To use it, [build the packages from source](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages).

This tutorial will get you from zero to up and running with [Azure Service Bus](../documentation/transports/azure-service-bus.md) and MessageTransit. 

## Prerequisites

> [!NOTE]
> The following instructions assume you are starting from a completed [In-Memory Quick Start](in-memory.md)

This example requires the following:

- the .NET 10 SDK
- an Azure account, where you have administrative control

## Setup Azure Service Bus

> [!NOTE]
> To continue from this point, you must have a valid Azure subscription with an Azure Service Bus namespace. A shared access policy with _Manage_ permissions is required to use MessageTransit with Azure Service Bus.

1. Navigate to [Service Bus](https://portal.azure.com/#create/Microsoft.ServiceBus)
2. Create a namespace
    1. **Pricing Tier:** This _must_ be Standard or Premium
3. Create a **Shared access policy**
    1. Make sure to grant `Manage`
    2. The `Primary Connection String` will be used for the rest of the steps.

## Change the Transport to Azure Service Bus

Add the _MessageTransit.Azure.ServiceBus.Core_ package to the project.

```bash
$ dotnet add package MessageTransit.Azure.ServiceBus.Core
```

## Edit Program.cs

In `Program.cs`, change `UsingInMemory` to `UsingAzureServiceBus` as shown below. The rest of the file stays the same.

```csharp
builder.Services.AddMessageTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();

    x.AddConsumers(typeof(Program).Assembly);

    x.UsingAzureServiceBus((context, cfg) =>
    {
        cfg.Host("your connection string");

        cfg.ConfigureEndpoints(context);
    });
});
```

## Run the project

```bash
$ dotnet run
```

The output should have changed to show the message consumer generating the output (again, press Control+C to exit). Notice that the bus address now starts with `sb`.

```text
info: MessageTransit[0]
      Configured endpoint getting-started, Consumer: GettingStarted.Consumers.GettingStartedConsumer
info: MessageTransit[0]
      Bus started: sb://your-namespace.servicebus.windows.net/
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:49 +01:00
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:51 +01:00
```

At this point, the service is connecting to Azure Service Bus and publishing messages which are received by the consumer.

## What is next

- [Azure Service Bus transport overview](../documentation/transports/azure-service-bus.md)
- [Azure Service Bus transport configuration](../documentation/configuration/transports/azure-service-bus.md)
