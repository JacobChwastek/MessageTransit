# Amazon SQS Configuration

NuGet package: [MessageTransit.AmazonSQS](https://nuget.org/packages/MessageTransit.AmazonSQS/)

MessageTransit combines Amazon SQS (Simple Queue Service) with SNS (Simple Notification Service) to provide both send and publish support.

Configuring a receive endpoint will use the message topology to create and subscribe SNS topics to SQS queues so that published messages will be delivered to the receive endpoint queue.

## Minimal Example 

In the example below, the Amazon SQS settings are configured.

```csharp
namespace AmazonSqsConsoleListener;

using System.Threading.Tasks;
using MessageTransit;
using Microsoft.Extensions.Hosting;

public class Program
{
    public static async Task Main(string[] args)
    {
        await Host.CreateDefaultBuilder(args)
            .ConfigureServices((hostContext, services) =>
            {
                services.AddMessageTransit(x =>
                {
                    x.UsingAmazonSqs((context, cfg) =>
                    {
                        cfg.Host("us-east-2", h =>
                        {
                            h.AccessKey("your-iam-access-key");
                            h.SecretKey("your-iam-secret-key");
                        });
                    });
                });
            })
            .Build()
            .RunAsync();
    }
}
```

## Broker Topology

With SQS/SNS, which supports topics and queues, messages are _sent_ or _published_ to SNS Topics and then routes those messages through subscriptions to the appropriate SQS Queues.

When the bus is started, MessageTransit will create SNS Topics and SQS Queues for the receive endpoint.

## Configuration

The configuration includes:

* The Amazon SQS host
    - Region name: `us-east-2`
    - Access key and secret key used to access the resources

## Transport Options

All AWS SQS transport options can be configured using the .Host() method. The most commonly used settings can be configured via transport options.

```csharp
services.AddOptions<AmazonSqsTransportOptions>()
    .Configure(options =>
    {
        // configure options manually, but usually bind them to a configuration section
    });
```

| Property  | Type   | Description                                   |
|-----------|--------|-----------------------------------------------|
| Region    | string | The AWS Region                                |
| Scope     | string | Will be used as a prefix for queue/topic name |
| AccessKey | string | Access Key                                    |
| SecretKey | string | Access Secret                                 |

## Endpoint Configuration

Receive endpoints are configured using `IAmazonSqsReceiveEndpointConfigurator`. In addition to the settings shared by every transport, such as `PrefetchCount` and `ConcurrentMessageLimit`, the following settings are specific to Amazon SQS.

| Property                    | Type                        | Description                                                                                                                                  |
|-----------------------------|-----------------------------|----------------------------------------------------------------------------------------------------------------------------------------------|
| WaitTimeSeconds             | ushort                      | The long polling wait time used when receiving messages (default: 3)                                                                         |
| RedeliverVisibilityTimeout  | int                         | The number of seconds before SQS makes a message available again after it faults                                                             |
| MaxVisibilityTimeout        | TimeSpan                    | The maximum time the visibility timeout is extended while a message is processed (default: 12 hours, which is also the upper limit)          |
| MaxVisibilityTimeoutRenewal | int                         | The number of seconds the visibility timeout is extended by on each renewal (default: 60, which is also the minimum)                         |
| ConcurrentDeliveryLimit     | int                         | The number of messages delivered concurrently per message group; FIFO queues only (default: 1)                                               |
| PurgeOnStartup              | bool                        | Remove all messages from the queue when the endpoint starts                                                                                  |
| Durable                     | bool                        | Whether the queue is durable                                                                                                                 |
| AutoDelete                  | bool                        | Whether the queue is deleted when the endpoint stops                                                                                         |
| QueueAttributes             | `IDictionary<string, object>` | Attributes applied to the queue when it is created                                                                                           |
| QueueSubscriptionAttributes | `IDictionary<string, object>` | Attributes applied to the subscriptions of the queue to SNS topics                                                                           |
| QueueTags                   | `IDictionary<string, string>` | Tags assigned to the queue when it is created                                                                                                |

The configurator also provides `Subscribe` to bind a topic to the queue, as shown in the next section, and `DisableMessageOrdering` to turn off ordered delivery by message group on FIFO queues.

```csharp
services.AddMessageTransit(x =>
{
    x.UsingAmazonSqs((context, cfg) =>
    {
        cfg.ReceiveEndpoint("order-events", e =>
        {
            e.PrefetchCount = 10;
            e.ConcurrentMessageLimit = 10;
            e.WaitTimeSeconds = 20;
            e.QueueTags.Add("environment", "development");
        });
    });
});
```

## Additional Examples

Any topic can be subscribed to a receive endpoint, as shown below. The topic attributes can also be configured, in case the topic needs to be created.

```csharp
services.AddMessageTransit(x =>
{
    x.UsingAmazonSqs((context, cfg) =>
    {
        cfg.Host("us-east-2", h =>
        {
            h.AccessKey("your-iam-access-key");
            h.SecretKey("your-iam-secret-key");
        });

        cfg.ReceiveEndpoint("input-queue", e =>
        {
            // disable the default topic binding
            e.ConfigureConsumeTopology = false;

            e.Subscribe("event-topic", s =>
            {
                // set topic attributes
                s.TopicAttributes["DisplayName"] = "Public Event Topic";
                s.TopicSubscriptionAttributes["some-subscription-attribute"] = "some-attribute-value";
                s.TopicTags.Add("environment", "development");
            });
        });
    });
});
```

## Errata

### Scoping

Because there is only ever one "SQS/SNS" per AWS account it can be helpful to "Scope" your queues and topics. This will prefix all SQS queues and SNS topics with scope value.

```csharp
services.AddMessageTransit(x =>
{
    x.UsingAmazonSqs((context, cfg) =>
    {
        cfg.Host("us-east-2", h =>
        {
            h.AccessKey("your-iam-access-key");
            h.SecretKey("your-iam-secret-key");

            // specify a scope for all topics
            h.Scope("dev", true);
        });

        // additionally include the queues
        cfg.ConfigureEndpoints(context, new DefaultEndpointNameFormatter("dev-", false));
    });
});
```

### Example IAM Policy

```json
{
    "Version": "2012-10-17",
    "Statement": [
        {
            "Sid": "SqsAccess",
            "Effect": "Allow",
            "Action": [
                "sqs:SetQueueAttributes",
                "sqs:ReceiveMessage",
                "sqs:CreateQueue",
                "sqs:DeleteMessage",
                "sqs:SendMessage",
                "sqs:GetQueueUrl",
                "sqs:GetQueueAttributes",
                "sqs:ChangeMessageVisibility",
                "sqs:PurgeQueue",
                "sqs:DeleteQueue",
                "sqs:TagQueue"
            ],
            "Resource": "arn:aws:sqs:*:YOUR_ACCOUNT_ID:*"
        },{
            "Sid": "SnsAccess",
            "Effect": "Allow",
            "Action": [
                "sns:GetTopicAttributes",
                "sns:ListSubscriptionsByTopic",
                "sns:GetSubscriptionAttributes",
                "sns:SetSubscriptionAttributes",
                "sns:CreateTopic",
                "sns:Publish",
                "sns:Subscribe"
            ],
            "Resource": "arn:aws:sns:*:YOUR_ACCOUNT_ID:*"
        },{
            "Sid": "SnsListAccess",
            "Effect": "Allow",
            "Action": [
                "sns:ListTopics"
            ],
            "Resource": "*"
        }
    ]
}
```
