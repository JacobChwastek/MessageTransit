# ActiveMQ Configuration

NuGet package: [MessageTransit.ActiveMQ](https://nuget.org/packages/MessageTransit.ActiveMQ/)

## Topology

Published messages are sent to a virtual topic named `VirtualTopic.<entity>`, where `<entity>` is the message type's entity name. For each message type a receive endpoint subscribes to, a consumer queue named `Consumer.<endpoint>.VirtualTopic.<entity>` is created. The broker copies every message published to the virtual topic to each matching consumer queue, and the receive endpoint consumes messages from its own queue and from its consumer queues.

## Examples

### Minimal

In the example below, the ActiveMQ settings are configured.

```csharp
namespace ActiveMqConsoleListener;

using System.Threading.Tasks;
using MessageTransit;
using Microsoft.Extensions.Hosting;

public class Program
{
    public static async Task Main(string[] args)
    {
        await Host.CreateDefaultBuilder(args)
            .ConfigureServices(services =>
            {
                services.AddMessageTransit(x =>
                {
                    x.UsingActiveMq((context, cfg) =>
                    {
                        cfg.Host("localhost", h =>
                        {
                            h.UseSsl();

                            h.Username("admin");
                            h.Password("admin");
                        });
                    });
                });
            })
            .Build()
            .RunAsync();
    }
}
```

The configuration includes:

* The ActiveMQ host
    - Host name: `localhost`
    - User name and password used to connect to the host

The port can also be specified as an additional parameter on the _Host_ method. If port 61617 is specified, SSL is automatically enabled.

By default the transport connects using the OpenWire protocol. To connect using AMQP instead, specify an `amqp://` host address.

```csharp
services.AddMessageTransit(x =>
{
    x.UsingActiveMq((context, cfg) =>
    {
        cfg.Host(new Uri("amqp://localhost:5672"), h =>
        {
            h.Username("admin");
            h.Password("admin");
        });
    });
});
```

MessageTransit includes several receive endpoint level configuration options that control receive endpoint behavior.

| Property      | Type   | Description                                                                                           |
|---------------|--------|-------------------------------------------------------------------------------------------------------|
| PrefetchCount | ushort | The number of unacknowledged messages that can be processed concurrently (default based on CPU count) |
| AutoDelete    | bool   | If true, the queue will be automatically deleted when the bus is stopped (default: false)             |
| Durable       | bool   | If true, messages are persisted to disk before being acknowledged (default: true)                     |

> [!CAUTION]
> When using ActiveMQ, receive endpoint queue names must _not_ include any `.` characters. Using a _dotted_ queue name will break pub/sub message routing. If using a dotted queue name is required, such as when interacting with an existing queue, disable topic binding.
>
> ```csharp
> endpoint.ConfigureConsumeTopology = false;
> ```
>
> When the consume topology is not configured, the virtual consumer queues are not created.

## Amazon MQ

Amazon MQ uses ActiveMQ, so the same transport is used. Amazon MQ requires SSL, so if MessageTransit detects the host name ends with `amazonaws.com`, SSL is automatically configured.

## Artemis

Artemis also supports the OpenWire protocol. However, Artemis handles queues and virtual topics differently from ActiveMQ Classic, so the ActiveMQ transport
does not work with an Artemis broker without additional configuration. See [Artemis: Virtual Topics](https://activemq.apache.org/components/artemis/migration).

To use the ActiveMQ transport with an Artemis broker, enable Artemis compatibility:

```csharp
services.AddMessageTransit(x =>
{
    x.UsingActiveMq((context, cfg) =>
    {
        cfg.Host("localhost", 61618, h =>
        {
            h.Username("admin");
            h.Password("admin");
        });

        cfg.EnableArtemisCompatibility();
    });
});
```

`EnableArtemisCompatibility` configures the minimum features required to use the ActiveMQ transport with an Artemis broker. It sets the
`ArtemisConsumerEndpointQueueNameFormatter` (an implementation of `IActiveMqConsumerEndpointQueueNameFormatter`) on the consume topology, and it uses the
Artemis scheduled delivery property when messages are sent with a delay.

To customize the consumer queue names, set a custom `IActiveMqConsumerEndpointQueueNameFormatter`:

```csharp
cfg.SetConsumerEndpointQueueNameFormatter(new MyCustomConsumerEndpointQueueNameFormatter());
```

The formatter creates the queue name from:

- a receive/consumer endpoint name
- a topic

## TemporaryQueueNameFormatter

A temporary queue name formatter can be configured on the consume topology. The formatter transforms the generated name of a temporary queue.

For example, a formatter can add a prefix to the generated temporary queue names. Prefixes support namespaces in queue names, which Artemis can use to
enforce security policies.

To add a prefix, call `SetTemporaryQueueNamePrefix` in the bus configuration:

```csharp
cfg.SetTemporaryQueueNamePrefix("mycustomnamespace.");
```

This is equivalent to setting a `PrefixTemporaryQueueNameFormatter`:

```csharp
cfg.SetTemporaryQueueNameFormatter(new PrefixTemporaryQueueNameFormatter("mycustomnamespace."));
```
