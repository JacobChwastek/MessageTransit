# Scheduling Configuration

Time is important, particularly in distributed applications. Sophisticated systems need to schedule things, and MessageTransit has extensive scheduling support.

MessageTransit supports two different methods of message scheduling:

1. Scheduler-based, using either Quartz.NET or Hangfire, where the scheduler runs in a service and schedules messages using a queue.
2. Transport-based, using the transports built-in message scheduling/delay capabilities. In some cases, such as RabbitMQ, this requires an additional plug-in to be installed and configured.

> [!NOTE]
> Recurring schedules are only supported by Quartz.NET or Hangfire.

## Configuration

Depending upon the scheduling method used, the bus must be configured to use the appropriate scheduler.

**Quartz/Hangfire**

```csharp
services.AddMessageTransit(x =>
{
    Uri schedulerEndpoint = new Uri("queue:scheduler");

    x.AddMessageScheduler(schedulerEndpoint);

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UseMessageScheduler(schedulerEndpoint);

        cfg.ConfigureEndpoints(context);
    });
});
```

**RabbitMQ**

```csharp
services.AddMessageTransit(x =>
{
    x.AddDelayedMessageScheduler();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UseDelayedMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

**Azure Service Bus**

```csharp
services.AddMessageTransit(x =>
{
    x.AddServiceBusMessageScheduler();

    x.UsingAzureServiceBus((context, cfg) =>
    {
        cfg.UseServiceBusMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

**Amazon SQS**

```csharp
services.AddMessageTransit(x =>
{
    x.AddDelayedMessageScheduler();

    x.UsingAmazonSqs((context, cfg) =>
    {
        cfg.UseDelayedMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

**SQL**

```csharp
services.AddMessageTransit(x =>
{
    x.AddSqlMessageScheduler();

    x.UsingPostgres((context, cfg) =>
    {
        cfg.UseSqlMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

**ActiveMQ**

```csharp
services.AddMessageTransit(x =>
{
    x.AddDelayedMessageScheduler();

    x.UsingActiveMq((context, cfg) =>
    {
        cfg.UseDelayedMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

<details markdown>
<summary>RabbitMQ</summary>

When using RabbitMQ, MessageTransit uses the Delayed Exchange plug-in to schedule messages.

The plug-in can be downloaded from [GitHub][1]. To use it with the official `rabbitmq` Docker image, add the plug-in file to `/opt/rabbitmq/plugins` and run `rabbitmq-plugins enable rabbitmq_delayed_message_exchange` (for example in a small Dockerfile based on `rabbitmq:management`).

</details>

<details markdown>
<summary>Azure Service Bus</summary>

Azure Service Bus supports message cancellation, unlike the other transports.

</details>

<details markdown>
<summary>Amazon SQS</summary>

Scheduled messages cannot be canceled when using the Amazon SQS message scheduler.

</details>

<details markdown>
<summary>SQL Transport</summary>

The SQL transport supports scheduling and canceling scheduled messages, so be sure to explicitly configure the SQL message scheduler. While the delayed
message scheduler can also be used, the SQL message scheduler is a better choice.

</details>

## Usage

To use the message scheduler (outside of a consumer), resolve _IMessageScheduler_ from the container.

### Consumer

To schedule messages from a consumer, use any of the _ConsumeContext_ extension methods, such as _ScheduleSend_, to schedule messages.

```csharp
services.AddMessageTransit(x =>
{
    Uri schedulerEndpoint = new Uri("queue:scheduler");
    
    x.AddMessageScheduler(schedulerEndpoint);

    x.AddConsumer<ScheduleNotificationConsumer>();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UseMessageScheduler(schedulerEndpoint);

        cfg.ConfigureEndpoints(context);
    });
});
```

```csharp
public class ScheduleNotificationConsumer :
    IConsumer<ScheduleNotification>
{
    public async Task Consume(ConsumeContext<ScheduleNotification> context)
    {
        Uri notificationService = new Uri("queue:notification-service");

        await context.ScheduleSend<SendNotification>(notificationService,
            context.Message.DeliveryTime, new()
            {
                EmailAddress = context.Message.EmailAddress,
                Body = context.Message.Body
            });
    }
}
```

```csharp
public record ScheduleNotification
{
    public DateTime DeliveryTime { get; init; }
    public string EmailAddress { get; init; }
    public string Body { get; init; }
}
```

```csharp
public record SendNotification
{
    public string EmailAddress { get; init; }
    public string Body { get; init; }
}
```

The message scheduler, specified during bus configuration, will be used to schedule the message.

### Scope

To schedule messages from a bus, use _IMessageScheduler_ from the container (or create a new one using the bus and appropriate scheduler).

```csharp
services.AddMessageTransit(x =>
{
    Uri schedulerEndpoint = new Uri("queue:scheduler");
    
    x.AddMessageScheduler(schedulerEndpoint);

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UseMessageScheduler(schedulerEndpoint);

        cfg.ConfigureEndpoints(context);
    });
});
```

```csharp
await using var scope = provider.CreateAsyncScope();

var scheduler = scope.ServiceProvider.GetRequiredService<IMessageScheduler>();

await scheduler.SchedulePublish<SendNotification>(
    DateTime.UtcNow + TimeSpan.FromSeconds(30), new()
    {
        EmailAddress = "frank@nul.org",
        Body = "Thank you for signing up for our awesome newsletter!"
    });
```

```csharp
public record SendNotification
{
    public string EmailAddress { get; init; }
    public string Body { get; init; }
}
```

### Recurring Messages

Using Quartz.NET or Hangfire, you can schedule a message to be sent or published periodically. This functionality requires some knowledge of cron expressions.

A recurring message should have a unique _ScheduleId_ along with an optional _ScheduleGroup_.

```csharp
public class PollExternalSystemSchedule : 
    DefaultRecurringSchedule
{
    public PollExternalSystemSchedule()
    {
        ScheduleId = "PollExternalSystem";
        CronExpression = "0 0/1 * 1/1 * ? *"; // this means every minute
    }
}

public record PollExternalSystem;
```

To schedule a recurring message, use the `IRecurringMessageScheduler` interface, which can be resolved from the container (_IServiceProvider_). This
interface is scoped, so it must be called from a valid container scope. 

If using in a consumer, add _IRecurringMessageScheduler_ as a constructor dependency.

> [!NOTE]
> If using from a hosted service, you will need to create a scope using `IServiceScopeFactory` (injected via the constructor) and calling `CreateAsyncScope`.

```csharp
var scheduler = scope.ServiceProvider.GetService<IRecurringMessageScheduler>();

var message = await scheduler.ScheduleRecurringSend(
    InputQueueAddress, new PollExternalSystemSchedule(), new PollExternalSystem());
```

To stop the recurring messages, for example when the service is stopped, use the return value of `ScheduleRecurringSend` to cancel the recurring
schedule.

```csharp
await scheduler.CancelScheduledRecurringSend(message.Schedule.ScheduleId, message.Schedule.ScheduleGroup);
```

## Quartz.NET

> [!NOTE]
> `MessageTransit.Quartz` depends on Quartz 4. Applications that reference Quartz directly move to Quartz 4 as well; see [Upgrading the Quartz scheduler to Quartz 4](../../migration/quartz-4.md).

To host Quartz.NET with MessageTransit, configure Quartz and MessageTransit as shown below.

```csharp
services.AddQuartz();
```

```csharp
services.AddMessageTransit(x =>
{
    x.AddPublishMessageScheduler();

    x.AddQuartzConsumers();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.UsePublishMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

The default in-memory job store needs no serializer. When using a persistent job store, for example for clustering, configure the store and its serializer in code:

```csharp
services.AddQuartz(q =>
{
    q.UsePersistentStore(store =>
    {
        store.UsePostgres(connectionString);
        store.UseSystemTextJsonSerializer();
    });
});
```

See the [Quartz.NET documentation](https://www.quartz-scheduler.net/documentation/) for the available job stores and their database schemas.

## Hangfire

```csharp
services.AddHangfire(h =>
{
    h.UseRecommendedSerializerSettings();
    h.UseMemoryStorage();
});
```

```csharp
services.AddMessageTransit(x =>
{
    x.AddPublishMessageScheduler();

    x.AddHangfireConsumers();

    x.UsingInMemory((context, cfg) =>
    {
        cfg.UsePublishMessageScheduler();

        cfg.ConfigureEndpoints(context);
    });
});
```

[1]: https://github.com/rabbitmq/rabbitmq-delayed-message-exchange/
