# Saga Overview

The ability to orchestrate a series of events is a powerful feature, and MessageTransit makes this possible.

A saga is a long-lived transaction managed by a coordinator. Sagas are initiated by an event, sagas orchestrate events, and sagas maintain the state of the overall transaction. Sagas are designed to manage the complexity of a distributed transaction without locking and immediate consistency. They manage state and track any compensations required if a partial failure occurs.

The pattern was described in the original [Sagas paper][1] by Hector Garcia-Molina and Kenneth Salem, and in Arnon Rotem-Gal-Oz's [description][2].

## State Machine Sagas

MessageTransit includes [saga state machines](state-machine.md), derived from `MessageTransitStateMachine<T>`, which provide a powerful syntax to create sagas. This approach is highly recommended when using MessageTransit.

## Consumer Sagas

MessageTransit supports [consumer sagas](consumer-sagas.md), which implement one or more interfaces to consume correlated saga events. This support is included so that it is easy to move applications from other saga implementations to MessageTransit. 

## Definitions

Saga definitions are used to specify the behavior of sagas so that they can be automatically configured. Definitions may be explicitly added by _AddSaga_ or discovered automatically using any of the _AddSagas_ methods.

An example saga definition is shown below. For a complete configuration reference, see [Configuration](../../configuration/index.md#saga-registration).

```csharp
public class OrderStateDefinition :
    SagaDefinition<OrderState>
{
    public OrderStateDefinition()
    {
        // specify the message limit at the endpoint level, which influences
        // the endpoint prefetch count, if supported
        Endpoint(e => e.ConcurrentMessageLimit = 16);
    }

    protected override void ConfigureSaga(IReceiveEndpointConfigurator endpointConfigurator, ISagaConfigurator<OrderState> sagaConfigurator,
        IRegistrationContext context)
    {
        var partition = endpointConfigurator.CreatePartitioner(16);

        sagaConfigurator.Message<SubmitOrder>(x => x.UsePartitioner(partition, m => m.Message.CorrelationId));
        sagaConfigurator.Message<OrderAccepted>(x => x.UsePartitioner(partition, m => m.Message.CorrelationId));
        sagaConfigurator.Message<OrderCanceled>(x => x.UsePartitioner(partition, m => m.Message.CorrelationId));
    }
}
```

## Guidance

The [saga guidance](guidance.md) page answers common questions related to sagas, retries, the outbox, and concurrency.

[1]: https://www.cs.cornell.edu/andru/cs711/2002fa/reading/sagas.pdf
[2]: https://arnon.me/wp-content/uploads/Files/SOAPatterns/Saga.pdf
