# RabbitMQ Quick Start

This tutorial will get you from zero to up and running with [RabbitMQ](../documentation/transports/rabbitmq.md) and MessageTransit. 

## Prerequisites

> [!TIP]
> The following instructions assume you are starting from a completed [In-Memory Quick Start](in-memory.md)

This example requires the following:

- the .NET 10 SDK
- a working Docker installation

## Run RabbitMQ

For this quick start, run the [official RabbitMQ image](https://hub.docker.com/_/rabbitmq) with the management plug-in enabled. The image supports x64 and ARM64.

```bash
$ docker run -p 15672:15672 -p 5672:5672 rabbitmq:4-management
```

> [!NOTE]
> The delayed message scheduler (`UseDelayedMessageScheduler`) needs the `rabbitmq_delayed_message_exchange` plug-in, which this image does not include. See [Scheduling Configuration](../documentation/configuration/scheduling.md#configuration).

Once it's up and running you can [sign in to](http://localhost:15672) the management UI with the username _guest_ and password _guest_. You can see message rates, exchange bindings, and active consumers using the management interface. 

## Configure RabbitMQ

Add the _MessageTransit.RabbitMQ_ package to the project.

```bash
$ dotnet add package MessageTransit.RabbitMQ
```

### Edit Program.cs

In `Program.cs`, change `UsingInMemory` to `UsingRabbitMq` as shown below. The rest of the file stays the same.

```csharp
builder.Services.AddMessageTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();

    x.AddConsumers(typeof(Program).Assembly);

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.Host("localhost", "/", h =>
        {
            h.Username("guest");
            h.Password("guest");
        });

        cfg.ConfigureEndpoints(context);
    });
});
```

The host name, _localhost_, is where the docker image is running. We are inferring the default port of _5672_ and are using '/' as the [virtual host](https://www.rabbitmq.com/docs/vhosts). The default username _guest_ and default password _guest_ can be used to connect to the broker and sign in to the [management interface](http://localhost:15672).

## Run the Project

```bash
$ dotnet run
```

The output should have changed to show the message consumer generating the output (again, press Control+C to exit). Notice that the bus address now starts with _rabbitmq_.

```text
info: MessageTransit[0]
      Configured endpoint getting-started, Consumer: GettingStarted.Consumers.GettingStartedConsumer
info: MessageTransit[0]
      Bus started: rabbitmq://localhost/
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:49 +01:00
```

At this point the service is connecting to RabbitMQ on _localhost_ and publishing messages which are received by the consumer.

## What is next

- [RabbitMQ Transport overview](../documentation/transports/rabbitmq.md)
- [RabbitMQ Transport configuration](../documentation/configuration/transports/rabbitmq.md)
