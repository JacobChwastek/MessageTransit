# Observability

## Monitoring

### Open Telemetry

OpenTelemetry is an open-source standard for distributed tracing, which allows you to collect and analyze data about the performance of your systems. MessageTransit can be configured to use OpenTelemetry to instrument message handling, so that you can collect telemetry data about messages as they flow through your system.

By using OpenTelemetry with MessageTransit, you can gain insights into the performance of your systems, which can help you to identify and troubleshoot issues, and to improve the overall performance of your application.

The [opentelemetry-dotnet examples](https://github.com/open-telemetry/opentelemetry-dotnet/tree/main/examples) show how OpenTelemetry can be used in different types of applications.

#### Tracing
##### ASP.NET Core application
This example uses the following packages:

- `OpenTelemetry.Extensions.Hosting`
- `OpenTelemetry.Exporter.Console`

```csharp
var builder = WebApplication.CreateBuilder(args);

void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

builder.Services.AddOpenTelemetry()
    .ConfigureResource(ConfigureResource)
    .WithTracing(b => b
        .AddSource(DiagnosticHeaders.DefaultListenerName) // MessageTransit ActivitySource
        .AddConsoleExporter() // Any OpenTelemetry-supported exporter can be used here
    );
```

##### Console application
This example uses the following packages:

- `OpenTelemetry`
- `OpenTelemetry.Exporter.Console`

```csharp
void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

Sdk.CreateTracerProviderBuilder()
    .ConfigureResource(ConfigureResource)
    .AddSource(DiagnosticHeaders.DefaultListenerName) // MessageTransit ActivitySource
    .AddConsoleExporter() // Any OpenTelemetry-supported exporter can be used here
    .Build();
```

With this configuration, the application exports MessageTransit traces.

#### Metrics
##### ASP.NET Core application
This example uses the following packages:

- `OpenTelemetry.Extensions.Hosting`
- `OpenTelemetry.Exporter.Console`

```csharp
var builder = WebApplication.CreateBuilder(args);

void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

builder.Services.AddOpenTelemetry()
    .ConfigureResource(ConfigureResource)
    .WithMetrics(b => b
        .AddMeter(InstrumentationOptions.MeterName) // MessageTransit Meter
        .AddConsoleExporter() // Any OpenTelemetry-supported exporter can be used here
    );
```

##### Console application
This example uses the following packages:

- `OpenTelemetry`
- `OpenTelemetry.Exporter.Console`

```csharp
void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

Sdk.CreateMeterProviderBuilder()
    .ConfigureResource(ConfigureResource)
    .AddMeter(InstrumentationOptions.MeterName) // MessageTransit Meter
    .AddConsoleExporter() // Any OpenTelemetry-supported exporter can be used here
    .Build();
```

The OpenTelemetry metrics captured by MessageTransit:

`Counters`

| Name                                         | Description                                 |
|:---------------------------------------------|:--------------------------------------------|
| messaging.messagetransit.receive                | Number of messages received                 |
| messaging.messagetransit.receive.errors         | Number of messages receive faults           |
| messaging.messagetransit.consume                | Number of messages consumed                 |
| messaging.messagetransit.consume.errors         | Number of message consume faults            |
| messaging.messagetransit.saga                   | Number of messages processed by saga        |
| messaging.messagetransit.saga.errors            | Number of message faults by saga            |
| messaging.messagetransit.consume.retries        | Number of message consume retries           |
| messaging.messagetransit.handler                | Number of messages handled                  |
| messaging.messagetransit.handler.errors         | Number of message handler faults            |
| messaging.messagetransit.outbox.delivery        | Number of messages delivered by outbox      |
| messaging.messagetransit.outbox.delivery.errors | Number of message delivery faults by outbox |
| messaging.messagetransit.send                   | Number of messages sent                     |
| messaging.messagetransit.send.errors            | Number of message send faults               |
| messaging.messagetransit.outbox.send            | Number of messages sent to outbox           |
| messaging.messagetransit.outbox.send.errors     | Number of message send faults to outbox     |
| messaging.messagetransit.execute                | Number of activities executed               |
| messaging.messagetransit.execute.errors         | Number of activity execution faults         |
| messaging.messagetransit.compensate             | Number of activities compensated            |
| messaging.messagetransit.compensate.errors      | Number of activity compensation failures    |

`Gauges`

| Name                                    | Description                                             |
|:----------------------------------------|:--------------------------------------------------------|
| messaging.messagetransit.receive.active    | Number of messages being received                       |
| messaging.messagetransit.consume.active    | Number of consumers in progress                         |
| messaging.messagetransit.execute.active    | Number of activity executions in progress               |
| messaging.messagetransit.compensate.active | Number of activity compensations in progress            |
| messaging.messagetransit.handler.active    | Number of handlers in progress                          |
| messaging.messagetransit.saga.active       | Number of sagas in progress                             |

`Histograms`

| Name                                      | Description                                                                        |
|:------------------------------------------|:-----------------------------------------------------------------------------------|
| messaging.messagetransit.receive.duration    | Elapsed time spent receiving a message, in millis                                  |
| messaging.messagetransit.consume.duration    | Elapsed time spent consuming a message, in millis                                  |
| messaging.messagetransit.saga.duration       | Elapsed time spent saga processing a message, in millis                            |
| messaging.messagetransit.handler.duration    | Elapsed time spent handler processing a message, in millis                         |
| messaging.messagetransit.delivery.duration   | Elapsed time between when the message was sent and when it was consumed, in millis |
| messaging.messagetransit.execute.duration    | Elapsed time spent executing an activity, in millis                                |
| messaging.messagetransit.compensate.duration | Elapsed time spent compensating an activity, in millis                             |

`Labels`

| Name                                 | Description                                         |
|:-------------------------------------|:----------------------------------------------------|
| messaging.messagetransit.service        | The service name specified at bus configuration     |
| messaging.messagetransit.destination    | The endpoint address                                |
| messaging.messagetransit.message_type   | The message type for the metric                     |
| messaging.messagetransit.consumer_type  | The consumer, saga, or activity type for the metric |
| messaging.messagetransit.activity_type  | The activity name                                   |
| messaging.messagetransit.argument_type  | The activity execute argument type                  |
| messaging.messagetransit.log_type       | The activity compensate log type                    |
| messaging.messagetransit.exception_type | The exception type for a fault metric               |

Metric names and labels can be configured with `Options`:

```csharp
services.Configure<InstrumentationOptions>(options =>
{
    // Configure
});
```

### Application Insights
Azure Monitor has direct integration with Open Telemetry: 

- [OpenTelemetry overview](https://learn.microsoft.com/en-us/azure/azure-monitor/app/opentelemetry-overview)
- [Enable Azure Monitor OpenTelemetry for .NET](https://learn.microsoft.com/en-us/azure/azure-monitor/app/opentelemetry-enable?tabs=net)

##### ASP.NET Core application
This example uses the following packages:

- `OpenTelemetry.Extensions.Hosting`
- `Azure.Monitor.OpenTelemetry.Exporter`

```csharp
var builder = WebApplication.CreateBuilder(args);

void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

builder.Services.AddOpenTelemetry()
    .ConfigureResource(ConfigureResource)
    .WithTracing(b => b
        .AddSource(DiagnosticHeaders.DefaultListenerName) // MessageTransit ActivitySource
        .AddAzureMonitorTraceExporter(o =>
        {
            o.ConnectionString = "<Your Connection String>";
        }))
    .WithMetrics(b => b
        .AddMeter(InstrumentationOptions.MeterName) // MessageTransit Meter
        .AddAzureMonitorMetricExporter(o =>
        {
            o.ConnectionString = "<Your Connection String>";
        }));
```

##### Console application
This example uses the following packages:

- `OpenTelemetry`
- `Azure.Monitor.OpenTelemetry.Exporter`

```csharp
void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

Sdk.CreateTracerProviderBuilder()
    .ConfigureResource(ConfigureResource)
    .AddSource(DiagnosticHeaders.DefaultListenerName) // MessageTransit ActivitySource
    .AddAzureMonitorTraceExporter(o =>
    {
        o.ConnectionString = "<Your Connection String>";
    })
    .Build();

Sdk.CreateMeterProviderBuilder()
    .ConfigureResource(ConfigureResource)
    .AddMeter(InstrumentationOptions.MeterName) // MessageTransit Meter
    .AddAzureMonitorMetricExporter(o =>
    {
        o.ConnectionString = "<Your Connection String>";
    })
    .Build();
```

### Prometheus

MessageTransit exposes metrics to Prometheus through OpenTelemetry.

This example uses the following packages:

- `OpenTelemetry.Extensions.Hosting`
- `OpenTelemetry.Exporter.Prometheus`
- `OpenTelemetry.Exporter.Prometheus.AspNetCore`

```csharp
void ConfigureResource(ResourceBuilder r)
{
    r.AddService("Service Name",
        serviceVersion: "Version",
        serviceInstanceId: Environment.MachineName);
}

builder.Services.AddOpenTelemetry()
    .ConfigureResource(ConfigureResource)
    .WithMetrics(b => b
        .AddMeter(InstrumentationOptions.MeterName) // MessageTransit Meter
        .AddPrometheusExporter()
    );
    
var app = builder.Build();

app.UseOpenTelemetryPrometheusScrapingEndpoint(); // Map prometheus metrics endpoint
```

To change a metric name, for example to keep the names an existing dashboard uses, configure it through `InstrumentationOptions`:

```csharp
builder.Services.Configure<InstrumentationOptions>(options =>
{
    options.ReceiveTotal = "custom.receive.total";
    // Configure other names in the same way
});
```

## Lifetime Observers

MessageTransit supports several message observers allowing received, consumed, sent, and published messages to be monitored. There is a bus observer as well, so that the bus life cycle can be monitored.

> [!WARNING]
> Observers should not be used to modify or intercept messages. To intercept messages to add headers or modify message content, create a new or use an existing middleware component.

### Bus

To observe bus life cycle events, create a class which implements `IBusObserver`. To configure a bus observer, add it to the container using one of the methods shown below. The factory method version allows customization of the observer creation.

```csharp
services.AddBusObserver<BusObserver>();
```

```csharp
services.AddBusObserver(provider => new BusObserver());
```

### Receive Endpoint

To configure a receive endpoint observer, add it to the container using one of the methods shown below. The factory method version allows customization of the observer creation.

```csharp
services.AddReceiveEndpointObserver<ReceiveEndpointObserver>();
```

```csharp
services.AddReceiveEndpointObserver(provider => new ReceiveEndpointObserver());
```

## Pipeline Observers

### Receive

To observe messages as they are received by the transport, create a class that implements the `IReceiveObserver` interface, and connect it to the bus as shown below.

To configure a receive observer, add it to the container using one of the methods shown below. The factory method version allows customization of the observer creation. When a container is not being used, the `ConnectReceiveObserver` bus method can be used instead.

```csharp
services.AddReceiveObserver<ReceiveObserver>();
```

```csharp
services.AddReceiveObserver(provider => new ReceiveObserver());
```

### Consume

To observe messages as they are consumed, create a class that implements the `IConsumeObserver` interface.

To configure a consume observer, add it to the container using one of the methods shown below. The factory method version allows customization of the observer creation. When a container is not being used, the `ConnectConsumeObserver` bus method can be used instead.

```csharp
services.AddConsumeObserver<ConsumeObserver>();
```

```csharp
services.AddConsumeObserver(provider => new ConsumeObserver());
```

#### Consume Message

To observe only the consumption of a specific message type, create a class that implements the `IConsumeMessageObserver<T>` interface, where `T` is the
message type. To connect the observer, use the `ConnectConsumeMessageObserver` method before starting the bus.

> [!NOTE]
> `IConsumeMessageObserver<T>` is not recommended for new code. Use a consume observer instead.

### Send

To observe messages as they are sent, create a class that implements the `ISendObserver` interface.

To configure a send observer, add it to the container using one of the methods shown below. The factory method version allows customization of the observer
creation. When a container is not being used, the `ConnectSendObserver` bus method can be used instead.

```csharp
services.AddSendObserver<SendObserver>();
```

```csharp
services.AddSendObserver(provider => new SendObserver());
```

### Publish

To observe messages as they are published, create a class that implements the `IPublishObserver` interface. Publish and Send are distinct operations, so observing all messages that leave a service requires both a publish observer and a send observer. The `MessageId` is unique for each message and can be used to correlate the observations.

To configure a publish observer, add it to the container using one of the methods shown below. The factory method version allows customization of the observer
creation. When a container is not being used, the `ConnectPublishObserver` bus method can be used instead.

```csharp
services.AddPublishObserver<PublishObserver>();
```

```csharp
services.AddPublishObserver(provider => new PublishObserver());
```

## State Machine Observers

### Event

To observe events consumed by a saga state machine, use an `IEventObserver<T>` where `T` is the saga instance type. In the examples below, `OrderEventObserver` implements `IEventObserver<OrderState>`.

To configure an event observer, add it to the container using one of the methods shown below. The factory method version allows customization of the
observer creation.

```csharp
services.AddEventObserver<OrderState, OrderEventObserver>();
```

```csharp
services.AddEventObserver<OrderState, OrderEventObserver>(provider => new OrderEventObserver());
```

### State

To observe state changes that happen in a saga state machine, use an `IStateObserver<T>` where `T` is the saga instance type. In the examples below, `OrderStateObserver` implements `IStateObserver<OrderState>`.

To configure a state observer, add it to the container using one of the methods shown below. The factory method version allows customization of the
observer creation.

```csharp
services.AddStateObserver<OrderState, OrderStateObserver>();
```

```csharp
services.AddStateObserver<OrderState, OrderStateObserver>(provider => new OrderStateObserver());
```
