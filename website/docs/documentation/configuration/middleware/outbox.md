# Transactional Outbox Configuration

The Transaction Outbox is explained in the [patterns](../../patterns/transactional-outbox.md) section. This section covers how to configure the transactional outbox using any of the supported databases.

> [!NOTE]
> `UseBusOutbox()` binds to the bus it is configured on, including typed `AddMessageTransit<TBus>` instances, with one bus per outbox store. See [Bus outbox on typed bus instances](../../../migration/typed-bus-outbox.md).

## Bus Outbox Options

The bus outbox has its own configuration settings, which are common across all supported databases.

| Setting                  | Description                                                                                          |
|--------------------------|------------------------------------------------------------------------------------------------------|
| MessageDeliveryLimit     | The number of messages to deliver at a time from the outbox to the broker                            |
| MessageDeliveryTimeout   | Transport Send timeout when delivering messages to the transport                                     |
| DisableDeliveryService() | Disable the outbox message delivery service, removing the hosted service from the service collection |

## Entity Framework Outbox

The Transactional Outbox for Entity Framework Core uses three tables in the `DbContext` to store messages that are subsequently delivered to the message broker.

| Table         | Description                                                                                                                                        |
|---------------|----------------------------------------------------------------------------------------------------------------------------------------------------|
| InboxState    | Tracks received messages by `MessageId` for each endpoint                                                                                          |
| OutboxMessage | Stores messages published or sent using `ConsumeContext`, `IPublishEndpoint`, and `ISendEndpointProvider`                                          |
| OutboxState   | Tracks delivery of outbox messages by the delivery service (similar to _InboxState_ but for message sent outside of a consumer via the bus outbox) |

### Configuration

The outbox components are included in the `MessageTransit.EntityFrameworkCore` NuGet packages. The code below configures both the bus outbox and the consumer outbox using the default settings. In this case, PostgreSQL is the database engine.

```csharp
x.AddEntityFrameworkOutbox<RegistrationDbContext>(o =>
{
    // configure which database lock provider to use (Postgres, SqlServer, MySql, Sqlite, or Oracle)
    o.UsePostgres();

    // enable the bus outbox
    o.UseBusOutbox();
});
```

To configure the _DbContext_ with the appropriate tables, use the extension methods shown below:

```csharp
public class RegistrationDbContext :
    DbContext
{
    public RegistrationDbContext(DbContextOptions<RegistrationDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}
```

To configure the outbox on a receive endpoint, configure the receive endpoint as shown below. The configuration below uses a `SagaDefinition` to configure the receive endpoint, which is added to MessageTransit along with the saga state machine.

```csharp
public class RegistrationStateDefinition :
    SagaDefinition<RegistrationState>
{
    protected override void ConfigureSaga(IReceiveEndpointConfigurator endpointConfigurator,
        ISagaConfigurator<RegistrationState> consumerConfigurator, IRegistrationContext context)
    {
        endpointConfigurator.UseMessageRetry(r => r.Intervals(100, 500, 1000, 1000, 1000, 1000, 1000));

        endpointConfigurator.UseEntityFrameworkOutbox<RegistrationDbContext>(context);
    }
}
```

The definition is added with the saga state machine:

```csharp
x.AddSagaStateMachine<RegistrationStateMachine, RegistrationState, RegistrationStateDefinition>()
    .EntityFrameworkRepository(r =>
    {
        r.ExistingDbContext<RegistrationDbContext>();
        r.UsePostgres();
    });
```

The Entity Framework outbox adds a hosted service which removes delivered _InboxState_ entries after the _DuplicateDetectionWindow_ has elapsed. The Bus Outbox includes an additional hosted service that delivers the outbox messages to the broker.

The outbox can also be added to all consumers using a configure endpoints callback:

```csharp
x.AddConfigureEndpointsCallback((context, name, cfg) =>
{
    cfg.UseEntityFrameworkOutbox<RegistrationDbContext>(context);
});
```

### Configuration Options

The available outbox settings are listed below.

| Setting                  | Description                                                                                                                                                                                         |
|--------------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| DuplicateDetectionWindow | The amount of time a message remains in the inbox for duplicate detection (based on MessageId)                                                                                                      |
| IsolationLevel           | The transaction isolation level to use (RepeatableRead by default)                                                                                                                                  |
| LockStatementProvider    | The lock statement provider, needed to execute pessimistic locks. Is set via `UsePostgres`, `UseSqlServer` (the default), `UseMySql`, `UseSqlite`, or `UseOracle`                                   |
| QueryDelay               | The delay between queries once messages are no longer available. When a query returns messages, subsequent queries are performed until no messages are returned after which the QueryDelay is used. |
| QueryMessageLimit        | The maximum number of messages to query from the database at a time                                                                                                                                 |
| QueryTimeout             | The database query timeout                                                                                                                                                                          |

## MongoDB Outbox 

### Configuration

The outbox components are included in the `MessageTransit.MongoDb` NuGet packages. The code below configures both the bus outbox and the consumer outbox using the default settings.

```csharp
x.AddMongoDbOutbox(o =>
{
    o.QueryDelay = TimeSpan.FromSeconds(1);
    
    o.ClientFactory(provider => provider.GetRequiredService<IMongoClient>());
    o.DatabaseFactory(provider => provider.GetRequiredService<IMongoDatabase>());

    o.DuplicateDetectionWindow = TimeSpan.FromSeconds(30);

    o.UseBusOutbox();        
});
```

On a new database, create `outbox.states` and `outbox.messages` before starting concurrent bus outbox transactions. Otherwise the first transactions can race to create the collections and fail with a write conflict. If you use a custom collection name formatter, use the names it supplies.

To configure the transactional outbox for a specific consumer, use a consumer definition:

```csharp
public class ValidateRegistrationConsumerDefinition :
    ConsumerDefinition<ValidateRegistrationConsumer>
{
    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<ValidateRegistrationConsumer> consumerConfigurator, IRegistrationContext context)
    {
        endpointConfigurator.UseMessageRetry(r => r.Intervals(10, 50, 100, 1000, 1000, 1000, 1000, 1000));

        endpointConfigurator.UseMongoDbOutbox(context);
    }
}
```

To configure the transactional outbox for all configured receive endpoints, use a configure endpoints callback:

```csharp
x.AddConfigureEndpointsCallback((context, name, cfg) =>
{
    cfg.UseMongoDbOutbox(context);
});
```

## Typed Bus Instances

Calling `UseBusOutbox()` inside `AddMessageTransit<TBus>` (or `AddMessageTransit<TBus, TBusInstance>`) binds the EF Core or MongoDB bus outbox to `TBus`. This works both in hosts that register only typed buses and in hosts that combine a default `IBus` with typed buses.

Outside a consumer of `TBus` (such as a controller, a background service, or a consumer on another bus), inject `Bind<TBus, IPublishEndpoint>` or `Bind<TBus, ISendEndpointProvider>`. Messages published or sent through those scoped endpoints are persisted with the `DbContext` changes or MongoDB transaction and delivered through `TBus` only after the commit succeeds. Injecting `TBus` directly bypasses the outbox and sends to the transport immediately.

**EF Core**

```csharp
services.AddMessageTransit<IOrdersBus>(x =>
{
    x.AddEntityFrameworkOutbox<OrdersDbContext>(o =>
    {
        o.UseSqlServer();
        o.UseBusOutbox();
    });

    x.UsingRabbitMq((context, cfg) => cfg.ConfigureEndpoints(context));
});
```

**MongoDB**

```csharp
services.AddMessageTransit<IOrdersBus>(x =>
{
    x.AddMongoDbOutbox(o =>
    {
        o.ClientFactory(provider => provider.GetRequiredService<IMongoClient>());
        o.DatabaseFactory(provider => provider.GetRequiredService<IMongoDatabase>());
        o.UseBusOutbox();
    });

    x.UsingRabbitMq((context, cfg) => cfg.ConfigureEndpoints(context));
});
```

### Delivery Services, Options, and Store Ownership

Each bus with a bus outbox gets its own delivery service, options, and wake-up notification:

- **EF Core:** `BusOutboxDeliveryService<TBus, TDbContext>`
- **MongoDB:** `MongoDbBusOutboxDeliveryService<TBus>`
- **Options:** `QueryDelay`, `QueryMessageLimit`, `QueryTimeout`, `MessageDeliveryLimit`, and `MessageDeliveryTimeout` configured on a bus outbox apply only to that bus. `services.Configure<OutboxDeliveryServiceOptions>()` applies to the default `IBus` only.

Outbox rows and documents do not record which bus wrote them, so **each outbox store can belong to one bus only**, and each bus can use the bus outbox of one store:

- **EF Core:** give each bus its own `DbContext` type mapped to its own tables (separate database, separate schema with `HasDefaultSchema`, or distinct table names).
- **MongoDB:** the outbox store is shared across the container, so at most one bus can configure the MongoDB bus outbox.
- Configuring a second bus for the same `DbContext` type or MongoDB store, or configuring a second outbox store on the same typed bus, throws a `ConfigurationException` during service registration.

For hosts upgrading from an earlier release that had a default bus alongside `UseBusOutbox()` inside `AddMessageTransit<TBus>`, follow the drain-and-upgrade sequence in [Bus outbox on typed bus instances](../../../migration/typed-bus-outbox.md).
