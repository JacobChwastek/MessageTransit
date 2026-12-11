# Azure Service Bus Session State

> [!WARNING]
> `MessageTransit.Azure.ServiceBus.Core` is not yet published on NuGet.org. To use it, [build the packages from source](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages).

NuGet package: `MessageTransit.Azure.ServiceBus.Core` (not yet published)

Azure Service Bus provides a feature called *message sessions*, to process multiple messages at once and to store some state on a temporary basis, which can be retrieved by some key.

The session state makes it possible to use message sessions as saga state storage. With message sessions as saga persistence, Azure Service Bus is used for both messaging and saga persistence, without any additional infrastructure. You have to explicitly enable message sessions when configuring the endpoint, and use the message session saga repository.

When using message sessions, concurrency is managed by Azure Service Bus.

> [!TIP]
> Message sessions can only be correlated using the CorrelationId, which is copied to the message SessionId. Correlation expressions are not supported when using message sessions.

Here is the basic sample of how to use the Azure Service Bus message session as saga repository:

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

To configure a message session as the saga repository for a saga, use the _MessageSessionRepository_ method when registering the saga with _AddMessageTransit_. Then, configure the receive endpoint to require a message session, and configure the saga on it using the registration context.

```csharp
services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .MessageSessionRepository();

    x.UsingAzureServiceBus((context, cfg) =>
    {
        cfg.Host("<service bus connection string>");

        cfg.ReceiveEndpoint("order-state", ep =>
        {
            ep.RequiresSession = true;
            ep.ConfigureSaga<OrderState>(context);
        });
    });
});
```

To configure the receive endpoint without a container, the state machine and instance type can be specified explicitly.

```csharp
using MessageTransit.AzureServiceBusTransport;

var sagaStateMachine = new OrderStateMachine();
var repository = MessageSessionSagaRepository.Create<OrderState>();

var busControl = Bus.Factory.CreateUsingAzureServiceBus(cfg =>
{
    cfg.Host("<service bus connection string>");

    cfg.ReceiveEndpoint("order-state", ep =>
    {
        ep.RequiresSession = true;
        ep.StateMachineSaga(sagaStateMachine, repository);
    });
});
```
