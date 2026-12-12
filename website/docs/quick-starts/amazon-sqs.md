# Amazon SQS Quick Start

This tutorial will get you from zero to up and running with [AWS SQS](../documentation/transports/amazon-sqs.md) and MessageTransit. 

## Prerequisites

> [!NOTE]
> The following instructions assume you are starting from a completed [In-Memory Quick Start](in-memory.md)

This example requires the following:

- the .NET 10 SDK
- an AWS account, where you have the ability to control the IAM permissions for SQS and SNS

## Setup AWS

1. Log into AWS
2. Create a User with `Access key - Programmatic access`
    1. Grant the user the `Sample IAM Policy` below

### Sample IAM Policy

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

## Change the Transport to AmazonSQS

Add the _MessageTransit.AmazonSQS_ package to the project.

```bash
$ dotnet add package MessageTransit.AmazonSQS
```

## Edit Program.cs

In `Program.cs`, change `UsingInMemory` to `UsingAmazonSqs` as shown below. The rest of the file stays the same.

```csharp
builder.Services.AddMessageTransit(x =>
{
    x.SetKebabCaseEndpointNameFormatter();

    x.AddConsumers(typeof(Program).Assembly);

    x.UsingAmazonSqs((context, cfg) =>
    {
        cfg.Host("us-east-1", h =>
        {
            h.AccessKey("your-iam-access-key");
            h.SecretKey("your-iam-secret-key");
        });

        cfg.ConfigureEndpoints(context);
    });
});
```

## Run the project

```bash
$ dotnet run
```

The output should have changed to show the message consumer generating the output (again, press Control+C to exit). Notice that the bus address now starts with `amazonsqs`.

```text
info: MessageTransit[0]
      Configured endpoint getting-started, Consumer: GettingStarted.Consumers.GettingStartedConsumer
info: MessageTransit[0]
      Bus started: amazonsqs://us-east-1/
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Development
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:49 +01:00
info: GettingStarted.Consumers.GettingStartedConsumer[0]
      Received Text: The time is 11/30/2026 01:02:51 +01:00
```

At this point the service is connecting to Amazon SQS/SNS in the region `us-east-1` and publishing messages which are received by the consumer.

## What is next

- [AmazonSQS transport overview](../documentation/transports/amazon-sqs.md)
- [AmazonSQS transport configuration](../documentation/configuration/transports/amazon-sqs.md)
