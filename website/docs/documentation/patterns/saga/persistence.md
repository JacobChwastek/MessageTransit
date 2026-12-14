---
title: Persistence
description: Store saga state using a saga repository
---

# Saga Persistence

Sagas are stateful event-based message consumers -- they retain state. Therefore, saving state between events is important. Without persistent state, a saga would consider each event a new event, and orchestration of subsequent events would be meaningless.

To store saga state, a saga repository is required. MessageTransit supports the following saga repositories:

- [Entity Framework Core](../../configuration/persistence/entity-framework.md)
- [MongoDB](../../configuration/persistence/mongodb.md)
- [Marten](../../configuration/persistence/marten.md)
- [Redis](../../configuration/persistence/redis.md)
- [Dapper](../../configuration/persistence/dapper.md)
- [NHibernate](../../configuration/persistence/nhibernate.md)
- [DynamoDB](../../configuration/persistence/dynamodb.md)
- [Azure Table Storage](../../configuration/persistence/azure-table.md)
- [Azure Cosmos DB](../../configuration/persistence/azure-cosmos.md) (package not yet published)
- [Azure Service Bus message sessions](../../configuration/persistence/azure-service-bus.md) (package not yet published)

An in-memory repository is also available. It does not persist state, so it is suited to tests and to trying things out without any infrastructure.

## Order State

An example state machine instance is shown below. This example will be used across every storage engine to show how each is configured.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }
}
```

## Container Integration

When using the _AddMessageTransit_ container extension, the repository should be specified at saga registration. The example below specifies the InMemory saga repository.

```csharp
services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .InMemoryRepository();
});
```

The saga repository is always registered with a singleton container lifecycle.

If the container registration is not being used, the InMemory saga repository can be created manually and specified on receive endpoint.

```csharp
var orderStateMachine = new OrderStateMachine();
var repository = new InMemorySagaRepository<OrderState>();

var busControl = Bus.Factory.CreateUsingInMemory(x =>
{
    x.ReceiveEndpoint("order-state", e =>
    {
        e.StateMachineSaga(orderStateMachine, repository);
    });
});
```

There are two types of saga repository:

* Query repository
* Identity-only repository

Depending on the persistence mechanism, repository implementation can be either identity-only or identity plus query.

When using identity-only repository, such as Azure Service Bus message session or Redis, you can only use correlation by identity. This means that all events that the saga receives, must hold the saga correlation id, and the correlation for each event can only use `CorrelateById` method to define the correlation.

Query repository by definition support identity correlation too, but in addition support other properties of events being received and saga state properties. Such correlations are defined using `CorrelateBy` method and you can use any logical expression that involve the event data and saga state data to establish such correlation. Repository implementation such as Entity Framework, NHibernate and Marten support correlation by query. Of course, in-memory repository supports it as well.

## Identity

Saga instances are identified by a unique identifier (`Guid`), represented by the `CorrelationId` on the saga instance. Events are correlated to the saga instance using either the unique identifier, or alternatively using an expression that correlates properties on the saga instance to each event. If the `CorrelationId` is used, it's always a one-to-one match, either the saga already exists, or it's a new saga instance. With a correlation expression, the expression might match to more than one saga instance, so care should be used -- because the event would be delivered to all matching instances.

> [!WARNING]
> Don't send an event to all instances. A correlation expression that matches every instance can cause the consumers to lock the entire saga storage engine.

It is strongly advised to have `CorrelationId` as your table/document key. This will enable better concurrency handling and will make the saga state consistent.

## Publishing and Sending From Sagas

Sagas are completely message-driven and therefore not only consume but also publish events and send commands. However, if your saga received a lot of messages coming roughly at the same time and the endpoint is set to process multiple messages in parallel - this can lead to a conflict between message processing and saga persistence.

This means that there could be more than one saga state updates that are being persisted at the same time. Depending on the saga repository type, this might fail for different reasons - versioning issue, row or table lock or eTag mismatch. All those problems are basically saying that you are having a concurrency issue.

It is normal for the saga repository to throw an exception in such case but if your saga is publishing messages, they were already published but the saga state has not been updated. MessageTransit will eventually use the retry policy on the endpoint and more messages will be sent, potentially leading to an inconsistent state. Or, if there are no retry policies configured, messages might be sent indicating that the process needs to continue but saga instance will be in the old state and will not accept any further messages because they will come in a wrong state.

This issue is common and can be solved by postponing the message publish and send operations until all persistence work is done. All messages that should be published, are collected in a buffer, which is called *Outbox*. MessageTransit implements this feature and it can be configured by adding these lines to your endpoint configuration:

```csharp
x.UsingRabbitMq((context, cfg) =>
{
    cfg.ReceiveEndpoint("queue", e =>
    {
        e.UseInMemoryOutbox(context);
        // other endpoint configuration here
    });
});
```

## Relational DB Recommendations

In a green-field system, the saga database entity can use `CorrelationId` as the clustered primary key. When a saga must work with existing database entities, follow the note below to keep the saga performing quickly, with either optimistic or pessimistic concurrency.

> [!NOTE]
> The CorrelationId should preferably be the Primary Key + Clustered for your saga table. If unable, then it must be a Clustered Index + Unique. Use [NewId](../newid.md) (`NewId.NextGuid()`, included in MessageTransit.Abstractions) to create database-friendly Guids.

## Optimistic vs pessimistic concurrency

Most persistence mechanisms for sagas supported by MessageTransit need some way to guarantee ACID when processing sagas. Because there can be multiple threads _consuming_ multiple bus events meant for the same saga instance, they could end up overwriting each other (race condition). 

Relational databases can easily handle this by setting the transaction type to *serializable* or (page/row) locking. This would be considered as _pessimistic concurrency_.

Another way to handle concurrency is to have some attribute like version or timestamp, which updates every time a saga is persisted. The database is then instructed to update the record only if this attribute matches between the state being persisted and the state stored in the database record being updated.

This type of concurrency is called _optimistic concurrency_. It doesn't guarantee your unit of work with the database will succeed (must retry after these exceptions), but it also doesn't block anybody else from working within the same database page (not locking the table/page).

### Choosing a concurrency mode

For almost every scenario, optimistic concurrency is recommended, because most state machine logic should be fairly quick.

If the chosen persistence method supports optimistic concurrency, race conditions can be handled rather easily by specifying a retry policy for concurrency exceptions or using generic retry policy.
