# NHibernate

NuGet package: [MessageTransit.NHibernate](https://nuget.org/packages/MessageTransit.NHibernate/)

NHibernate is a widely used ORM and it is supported by MessageTransit for saga storage. The example below shows the code-first approach to using NHibernate for saga persistence.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }

    // If using Optimistic concurrency, this property is required
    public int Version { get; set; }
}
```

The instance properties are configured using a _SagaClassMapping_. 

> [!WARNING]
> The `SagaClassMapping` has a default mapping for the `CorrelationId` as the primary key. If you create your own mapping, you must follow the same convention, or at least make it a Clustered Index + Unique, otherwise you will likely experience deadlock exceptions and/or performance issues in high throughput scenarios.

```csharp
public class OrderStateMap : 
    SagaClassMapping<OrderState>
{
    public OrderStateMap()
    {
        Property(x => x.CurrentState, x => x.Length(64));
        Property(x => x.OrderDate);

        Property(x => x.Version); // If using Optimistic concurrency
    }
}
```

## Configuration

To configure NHibernate as the saga repository for a saga, use the code shown below using the _AddMessageTransit_ container extension. `NHibernateRepository()` uses the `ISessionFactory` registered in the container, which should be registered as a single instance.

The `NHibernateSessionFactoryProvider` class builds a session factory from the class mappings, and sets the NHibernate schema action to update the database schema. Any other NHibernate configuration that produces an `ISessionFactory` can be registered instead.

```csharp
using MessageTransit;
using MessageTransit.NHibernateIntegration;
using NHibernate;
using NHibernate.Dialect;

services.AddSingleton<ISessionFactory>(provider =>
{
    var sessionFactoryProvider = new NHibernateSessionFactoryProvider(new[] { typeof(OrderStateMap) }, db =>
    {
        db.Dialect<MsSql2012Dialect>();
        db.ConnectionString = "<connection string>";
    });

    return sessionFactoryProvider.GetSessionFactory();
});

services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .NHibernateRepository();
});
```

## Concurrency

NHibernate natively supports multiple concurrency handling mechanisms. The easiest is probably adding a `Version` property of type `int` to the saga instance class and map it to the column with the same name
