# Azure Event Hub Configuration

Azure Event Hub is included as a [Rider](../../concepts/riders.md), and supports consuming and producing messages from/to Azure event hubs.

> Uses [MessageTransit.EventHub](https://nuget.org/packages/MessageTransit.EventHub/)

> [!WARNING]
> The examples below use Azure Service Bus as the bus transport. `MessageTransit.Azure.ServiceBus.Core` is not yet published on NuGet.org. To use it, [build the packages from source](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages). The Event Hub rider itself works with any bus transport.

To consume messages from an event hub, configure a Rider within the bus configuration as shown.

```csharp
namespace EventHubConsumer;

using System.Threading.Tasks;
using MessageTransit;
using Microsoft.Extensions.DependencyInjection;

public class Program
{
    public static async Task Main()
    {
        var services = new ServiceCollection();

        services.AddMessageTransit(x =>
        {
            x.UsingAzureServiceBus((context, cfg) =>
            {
                cfg.Host("connection-string");

                cfg.ConfigureEndpoints(context);
            });

            x.AddRider(rider =>
            {
                rider.AddConsumer<EventHubMessageConsumer>();

                rider.UsingEventHub((context, k) =>
                {
                    k.Host("connection-string");

                    k.Storage("connection-string");

                    k.ReceiveEndpoint("input-event-hub", c =>
                    {
                        c.ConfigureConsumer<EventHubMessageConsumer>(context);
                    });
                });
            });
        });
    }

    class EventHubMessageConsumer :
        IConsumer<EventHubMessage>
    {
        public Task Consume(ConsumeContext<EventHubMessage> context)
        {
            return Task.CompletedTask;
        }
    }

    public record EventHubMessage
    {
        public string Text { get; init; }
    }
}
```

The familiar _ReceiveEndpoint_ syntax is used to configure an event hub. `k.ReceiveEndpoint(eventHubName, configure)` uses the event hub's default consumer group, and `k.ReceiveEndpoint(eventHubName, consumerGroup, configure)` uses the specified one. The consumer group should be unique to the application, and shared by a cluster of service instances for load balancing. Consumers and sagas can be configured on the receive endpoint, which should be registered in the rider configuration. While the configuration for event hubs is the same as a receive endpoint, there is no implicit binding of consumer message types to event hubs (there is no pub-sub using event hub).

### Configuration

#### Checkpoint

Rider implementation is taking full responsibility of Checkpointing, there is no ability to change it.
Checkpointer can be configured on topic bases through next properties:

| Name                   | Description                                         | Default |
|:-----------------------|:----------------------------------------------------|:--------|
| CheckpointInterval     | Checkpoint frequency based on time                  | 1 min   |
| CheckpointMessageCount | Checkpoint every X messages                         | 5000    |
| CheckpointMessageLimit | Checkpoint buffer size without blocking consumption | 10000   |

> [!NOTE]
> Please note, each topic partition has it's own checkpointer and configuration is applied to partition and not to entire topic.

During graceful shutdown Checkpointer will try to "checkpoint" all already consumed messages. Force shutdown should be avoided to prevent multiple consumption for the same message.

#### Scalability
Riders are designed with performance in mind, handling each topic partition within separate threadpool. As well, allowing to scale-up consumption within same partition by using PartitionKey, as long as keys are different they will be processed concurrently and all this **without** sacrificing ordering.

| Name                    | Description                                                                                                                                                                      | Default |
|:------------------------|:---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|:--------|
| ConcurrentDeliveryLimit | Number of Messages delivered concurrently within same partition + PartitionKey. Increasing this value will **break ordering**, helpful for topics where ordering is not required | 1       |
| ConcurrentMessageLimit  | Number of Messages processed concurrently witin different keys (preserving ordering). When keys are the same for entire partition `ConcurrentDeliveryLimit` will be used instead | 1       |
| PrefetchCount           | Number of Messages to prefetch from the event hub partition into memory                                                                                                          | 1000    |

### Producers

Producing messages to event hubs uses a producer. In the example below, a messages is produced to the event hub.

```csharp
namespace EventHubProducer;

using System.Threading;
using System.Threading.Tasks;
using MessageTransit;
using Microsoft.Extensions.DependencyInjection;

public class Program
{
    public static async Task Main()
    {
        var services = new ServiceCollection();

        services.AddMessageTransit(x =>
        {
            x.UsingAzureServiceBus((context, cfg) =>
            {
                cfg.Host("connection-string");

                cfg.ConfigureEndpoints(context);
            });

            x.AddRider(rider =>
            {
                rider.UsingEventHub((context, k) =>
                {
                    k.Host("connection-string");

                    k.Storage("connection-string");
                });
            });
        });

        var provider = services.BuildServiceProvider(true);

        var busControl = provider.GetRequiredService<IBusControl>();

        await busControl.StartAsync(new CancellationTokenSource(10000).Token);

        var serviceScope = provider.CreateScope();

        var producerProvider = serviceScope.ServiceProvider.GetRequiredService<IEventHubProducerProvider>();
        var producer = await producerProvider.GetProducer("some-event-hub");

        await producer.Produce<EventHubMessage>(new { Text = "Hello, Computer." });
    }

    public record EventHubMessage
    {
        public string Text { get; init; }
    }
}
```
