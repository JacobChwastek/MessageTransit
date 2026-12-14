# Bus outbox on typed bus instances

`UseBusOutbox()` binds the EF Core and MongoDB bus outbox to the bus it is configured on. Inside `AddMessageTransit<TBus>`, scoped sends and publishes through `Bind<TBus, IPublishEndpoint>` and `Bind<TBus, ISendEndpointProvider>` are stored with your `DbContext` changes, or in your MongoDB transaction. A delivery service for `TBus` then delivers them through that bus. Configured outside a typed bus, the outbox belongs to the default `IBus` as before.

This applies to code outside a consumer of `TBus`, such as a controller, a background service or a consumer of another bus. Inside a consumer of `TBus`, the same endpoints send through the consume context. To hold those messages until the transaction commits, configure `UseEntityFrameworkOutbox<TDbContext>()` or `UseMongoDbOutbox()` on that receive endpoint.

```csharp
public interface IOrdersBus : IBus
{
}

services.AddDbContext<OrdersDbContext>(options => options.UseSqlServer(connectionString));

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

`OrdersDbContext` must include the outbox entities. Call `modelBuilder.AddTransactionalOutboxEntities()` in `OnModelCreating`, and apply the resulting migration before the delivery service starts.

A bus registered with its own bus instance class, through `AddMessageTransit<TBus, TBusInstance>`, is configured the same way.

```csharp
public class PlaceOrderHandler(OrdersDbContext dbContext, Bind<IOrdersBus, IPublishEndpoint> publishEndpoint)
{
    public async Task Handle(PlaceOrder command, CancellationToken cancellationToken)
    {
        dbContext.Orders.Add(new Order(command.OrderId));

        await publishEndpoint.Value.Publish(new OrderPlaced(command.OrderId), cancellationToken);

        // the message is delivered only after this commit
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
```

Only the scoped endpoints use the outbox. A message published or sent through the bus itself, by injecting `IOrdersBus` and calling `Publish` or `Send` on it, goes to the transport at once and is not held until the commit. The default bus behaves the same way when `IBus` is injected.

Each bus has its own delivery service, delivery options and wake-up notification:

- **EF Core:** `BusOutboxDeliveryService<TBus, TDbContext>`.
- **MongoDB:** `MongoDbBusOutboxDeliveryService<TBus>`.
- **Options:** the `QueryDelay`, `QueryMessageLimit`, `QueryTimeout`, `MessageDeliveryLimit` and `MessageDeliveryTimeout` values set for one bus do not affect another bus. Set them on the outbox configurator and in `UseBusOutbox()`. `services.Configure<OutboxDeliveryServiceOptions>()` applies to the default bus only.

## What changed

Before this release, `UseBusOutbox()` always attached the outbox to the default `IBus`:

- **Hosts with only typed buses** failed to start, because the delivery service needed `IBusControl`.
- **Hosts with a default bus and a typed bus:**
    - the typed bus sent immediately instead of using the outbox;
    - the default bus stored its scoped sends and publishes in the typed bus's `DbContext` or MongoDB store.

If your host has a default bus and configures `UseBusOutbox()` only inside `AddMessageTransit<TBus>`, the default bus no longer stores messages in that outbox. The stored rows do not record which bus wrote them, so old and upgraded instances must not run against the same store at the same time. Upgrade every instance that shares the store in this order:

1. Stop the work that sends or publishes through the old instances.
2. Let their delivery service empty the outbox.
3. Stop every old instance.
4. Start the upgraded instances.

Any row still pending when the upgraded instances start is delivered through `TBus`.

Hosts with only the default bus register the same services as before.

## One bus per outbox store

The outbox tables and collections do not record the bus that saved a message. A store can therefore belong to one bus only, and each bus can use the bus outbox of one store:

- **EF Core:** give each bus its own `DbContext` type, and map its outbox entities to their own tables. Use a separate database, a separate schema with `HasDefaultSchema`, or different table names. Two `DbContext` types that map the same tables share one store, and each bus would deliver the other's messages.
- **MongoDB:** the outbox store is shared by every bus in the container, so one bus can use the MongoDB bus outbox.

A `ConfigurationException` is thrown while the services are registered when:

- a `DbContext` type, or the MongoDB outbox store, is configured for a second bus. The message names the store and both buses.
- a typed bus configures the bus outbox of a second store, or already uses another scoped context provider such as a transactional bus. The message names the bus.

The checks have two limits:

- They compare `DbContext` types, so they cannot detect two `DbContext` types that map the same tables.
- They run when `UseBusOutbox()` is called. A transactional bus or another `IScopedBusContextProvider<TBus>` registered afterwards replaces the bus outbox without an error. Do not combine a transactional bus with the bus outbox on one bus.

## Registration errors from typed buses

`AddMessageTransit<TBus>(configure)` throws exceptions from its configuration directly. This covers the `ConfigurationException` thrown by the checks above, and registration errors such as adding the same bus twice. Earlier releases wrapped them in a `TargetInvocationException`. If your code catches `TargetInvocationException` and reads its `InnerException`, catch the original exception type instead.

## Untyped endpoints

In a host without a default bus, inject `Bind<TBus, IPublishEndpoint>` and `Bind<TBus, ISendEndpointProvider>`. The untyped `IPublishEndpoint` and `ISendEndpointProvider` resolve through the default bus and cannot be resolved there.
