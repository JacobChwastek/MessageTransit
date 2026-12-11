# RabbitMQ Configuration

NuGet package: [MessageTransit.RabbitMQ](https://nuget.org/packages/MessageTransit.RabbitMQ/)

With tens of thousands of users, RabbitMQ is one of the most popular open source message brokers. RabbitMQ is lightweight and easy to deploy on premises and in the cloud. RabbitMQ can be deployed in distributed and federated configurations to meet high-scale, high-availability requirements.

MessageTransit fully supports RabbitMQ, including many of the advanced features and capabilities. 

> [!NOTE]
> To get started with RabbitMQ, refer to the [configuration](../index.md) section which uses RabbitMQ in the examples.

## Minimal Example

In the example below, which configures a receive endpoint, consumer, and message type, the bus is configured to use RabbitMQ.

The message type is a record in the `OrderSystem.Events` namespace.

```csharp
namespace OrderSystem.Events;

using System;

public record OrderSubmitted
{
    public Guid OrderId { get; init; }
}
```

The listener registers a consumer for the message and configures the `order-events-listener` receive endpoint.

```csharp
namespace RabbitMqConsoleListener;

using System;
using System.Threading.Tasks;
using MessageTransit;
using Microsoft.Extensions.Hosting;
using OrderSystem.Events;

public static class Program
{
    public static async Task Main(string[] args)
    {
        await Host.CreateDefaultBuilder(args)
            .ConfigureServices(services =>
            {
                services.AddMessageTransit(x =>
                {
                    x.AddConsumer<OrderSubmittedEventConsumer>();

                    x.UsingRabbitMq((context, cfg) =>
                    {
                        cfg.Host("localhost", "/", h =>
                        {
                            h.Username("guest");
                            h.Password("guest");
                        });

                        cfg.ReceiveEndpoint("order-events-listener", e =>
                        {
                            e.ConfigureConsumer<OrderSubmittedEventConsumer>(context);
                        });
                    });
                });
            })
            .Build()
            .RunAsync();
    }
}

public class OrderSubmittedEventConsumer :
    IConsumer<OrderSubmitted>
{
    public Task Consume(ConsumeContext<OrderSubmitted> context)
    {
        Console.WriteLine("Order submitted: {0}", context.Message.OrderId);

        return Task.CompletedTask;
    }
}
```

## Broker Topology

With RabbitMQ, which supports exchanges and queues, messages are _sent_ or _published_ to exchanges and RabbitMQ routes those messages through exchanges to the appropriate queues.

When the bus is started, MessageTransit will create exchanges and queues on the virtual host for the receive endpoint. MessageTransit creates durable, _fanout_ exchanges by default, and queues are also durable by default.

## Configuration

The configuration includes:

* The RabbitMQ host
    - Host name: `localhost`
    - Virtual host: `/`
    - User name and password used to connect to the virtual host (credentials are virtual-host specific)
* The receive endpoint
    - Queue name: `order-events-listener`
    - Consumer: `OrderSubmittedEventConsumer`
    - Message type: `OrderSystem.Events.OrderSubmitted`

| Name                              | Description                                                                                                       |
|:----------------------------------|:------------------------------------------------------------------------------------------------------------------|
| order-events-listener             | Queue for the receive endpoint                                                                                    |
| order-events-listener             | An exchange, bound to the queue, used to _send_ messages                                                          |
| OrderSystem.Events:OrderSubmitted | An exchange, named by the message-type, bound to the _order-events-listener_ exchange, used to _publish_ messages |

When a message is sent, the endpoint address can be one of two values:

`exchange:order-events-listener`

Send the message to the _order-events-listener_ exchange. If the exchange does not exist, it will be created. _MessageTransit translates topic: to exchange: when using RabbitMQ, so that topic: addresses can be resolved – since RabbitMQ is the only supported transport that doesn't have topics._

`queue:order-events-listener`

Send the message to the _order-events-listener_ exchange. If the exchange or queue does not exist, they will be created and the exchange will be bound to the queue.

With either address, RabbitMQ will route the message from the _order-events-listener_ exchange to the _order-events-listener_ queue.

When a message is published, the message is sent to the _OrderSystem.Events:OrderSubmitted_ exchange. If the exchange does not exist, it will be created. RabbitMQ will route the message from the _OrderSystem.Events:OrderSubmitted_ exchange to the _order-events-listener_ exchange, and subsequently to the _order-events-listener_ queue. If other receive endpoints connected to the same virtual host include consumers that consume the _OrderSubmitted_ message, a copy of the message would be routed to each of those endpoints as well.

> [!CAUTION]
> When an event is published, MessageTransit creates the necessary exchange for it, such as _OrderSystem.Events:OrderSubmitted_. However, if the listener hasn't started the bus yet, there won't be a queue bound to that exchange, and any messages published will be lost.
> Once the listener starts the bus for the first time, it creates and binds the queue to the exchange. From that point on, even if the bus is stopped, the queue will remain bound to the exchange, ensuring that new messages are not lost.

Durable exchanges and queues remain configured on the virtual host, so even if the bus is stopped messages will continue to be routed to the queue. When the bus is restarted, queued messages will be consumed.

## Transport Options

All RabbitMQ transport options can be configured using the `.Host()` method. The most commonly used settings can be configured via transport options.

```csharp
services.AddOptions<RabbitMqTransportOptions>()
    .Configure(options =>
    {
        // configure options manually, but usually bind them to a configuration section
    });
```

| Property       | Type   | Description                                                            |
|----------------|--------|------------------------------------------------------------------------|
| Host           | string | Network host name                                                      |
| Port           | ushort | Network port                                                           |
| ManagementPort | ushort | Management API port                                                    |
| VHost          | string | Virtual host name                                                      |
| User           | string | Username                                                               |
| Pass           | string | Password                                                               |
| UseSsl         | bool   | True to use SSL/TLS                                                    |
| ConnectionName | string | Client-provided connection name, shown in the RabbitMQ management UI   |

## Host Configuration

MessageTransit includes several RabbitMQ options that configure the behavior of the entire bus instance.

| Property                   | Type     | Description                                                                                                                                                                      |
|----------------------------|----------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| PublisherConfirmation      | bool     | MessageTransit will wait until RabbitMQ confirms messages when publishing or sending messages (default: true)                                                                       |
| Heartbeat                  | TimeSpan | The heartbeat interval used by the RabbitMQ client to keep the connection alive                                                                                                  |
| RequestedChannelMax        | ushort   | The maximum number of channels allowed on the connection                                                                                                                         |
| RequestedConnectionTimeout | TimeSpan | The connection timeout                                                                                                                                                           |
| ContinuationTimeout        | TimeSpan | Sets the time the client will wait for the broker to respond to RPC requests. Increase this value if you are experiencing timeouts from RabbitMQ due to a slow broker instance.  |

#### UseCluster

MessageTransit can connect to a cluster of RabbitMQ virtual hosts and treat them as a single virtual host. To configure a cluster, call the `UseCluster` methods, and add the cluster nodes, each of which becomes part of the virtual host identified by the host name. Each cluster node can specify either a `host` or a `host:port` combination.

> While this exists, it's generally preferable to configure something like HAProxy in front of a RabbitMQ cluster, instead of using MessageTransit's built-in cluster configuration.

## Endpoint Configuration

MessageTransit includes several receive endpoint level configuration options that control receive endpoint behavior.

| Property       | Type   | Description                                                                                           |
|----------------|--------|-------------------------------------------------------------------------------------------------------|
| PrefetchCount  | ushort | The number of unacknowledged messages that can be processed concurrently (default based on CPU count) |
| PurgeOnStartup | bool   | Removes all messages from the queue when the bus is started (default: false)                          |
| AutoDelete     | bool   | If true, the queue will be automatically deleted when the bus is stopped (default: false)             |
| Durable        | bool   | If true, messages are persisted to disk before being acknowledged (default: true)                     |

### Quorum Queues

Quorum queues are a more reliable, replicated queue type supported by RabbitMQ. To specify the use of quorum queues, MessageTransit can be configured at the individual receive endpoint level or globally using a configure endpoints callback.

To configure a receive endpoint to use a quorum queue:

```csharp
x.UsingRabbitMq((context, cfg) =>
{
    cfg.ReceiveEndpoint("queue-name", e =>
    {
        e.SetQuorumQueue(3); // replication factor of 3
    });
});
```

To configure all receive endpoints using a configure endpoints callback:

```csharp
services.AddMessageTransit(x =>
{
    x.AddConfigureEndpointsCallback((name, cfg) =>
    {
        if (cfg is IRabbitMqReceiveEndpointConfigurator rmq)
            rmq.SetQuorumQueue(3);        
    });
});
```

## Reply To Request Client

RabbitMQ provides a default _ReplyTo_ address for every broker connection that can be used to send messages directly to the connection without the need to
create a temporary queue. MessageTransit supports use of the _ReplyTo_ address for the request client.

> [!NOTE]
> By default, MessageTransit will create a non-durable, auto-delete queue for the bus and use that queue for responses sent to the request client.

To configure MessageTransit to use the _ReplyTo_ address instead of the bus endpoint:

```csharp
services.AddMessageTransit(x =>
{
    x.SetRabbitMqReplyToRequestClientFactory();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });
});
```

This will replace the default request client factory with the RabbitMQ-specific _ReplyTo_ client factory, allowing responses to requests sent using the request
client to be delivered using the broker connection's _ReplyTo_ address.

## Additional Examples

### CloudAMQP

MessageTransit can be used with CloudAMQP, a hosted RabbitMQ service. To configure MessageTransit, the host and virtual host must be specified, and _UseSsl_ must be configured. 

```csharp
services.AddMessageTransit(x =>
{
    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.Host("wombat.rmq.cloudamqp.com", 5671, "your_vhost", h =>
        {
            h.Username("your_vhost");
            h.Password("your_password");

            h.UseSsl(s =>
            {
                s.Protocol = SslProtocols.Tls12;
            });
        });
    });
});
```

### AmazonMQ - RabbitMQ

Amazon MQ includes [RabbitMQ support](https://us-east-2.console.aws.amazon.com/amazon-mq/home), so a RabbitMQ broker can be hosted on AWS. To configure MessageTransit, the AMQPS endpoint address can be used to configure the host as shown below. 

```csharp
services.AddMessageTransit(x =>
{
    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.Host(new Uri("amqps://b-12345678-1234-1234-1234-123456789012.mq.us-east-2.amazonaws.com:5671"), h =>
        {
            h.Username("username");
            h.Password("password");
        });
    });
});
```
