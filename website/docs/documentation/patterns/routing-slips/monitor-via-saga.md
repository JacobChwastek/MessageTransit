---
title: Monitor via Saga
---

# How to Monitor a Routing Slip with a Saga

Because routing slips carry their state on the wire, the state of a routing slip that is executing cannot be queried. To track the progress of a routing slip in flight, send its events to a saga state machine that correlates them by the routing slip's tracking number.

## Define the Saga Instance

The saga instance uses the tracking number of the routing slip as its `CorrelationId`.

```csharp
using MessageTransit;

public class MonitorState :
    SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }
}
```

## Build the State Machine

Every routing slip event carries the `TrackingNumber` of the routing slip, which the state machine uses to correlate the events. Routing slip events are not guaranteed to arrive in order, so each event can create the saga instance, and activity events that arrive after the routing slip has completed or faulted are ignored.

```csharp
using MessageTransit;
using MessageTransit.Courier.Contracts;

public class MonitorRoutingSlip :
    MessageTransitStateMachine<MonitorState>
{
    public MonitorRoutingSlip()
    {
        InstanceState(x => x.CurrentState);

        Event(() => ActivityCompleted, x => x.CorrelateById(context => context.Message.TrackingNumber));
        Event(() => Completed, x => x.CorrelateById(context => context.Message.TrackingNumber));
        Event(() => Faulted, x => x.CorrelateById(context => context.Message.TrackingNumber));

        Initially(
            When(ActivityCompleted)
                .TransitionTo(Executing),
            When(Completed)
                .TransitionTo(Succeeded),
            When(Faulted)
                .TransitionTo(Failed));

        During(Executing,
            Ignore(ActivityCompleted),
            When(Completed)
                .TransitionTo(Succeeded),
            When(Faulted)
                .TransitionTo(Failed));

        During(Succeeded, Failed,
            Ignore(ActivityCompleted));
    }

    public State Executing { get; private set; }
    public State Succeeded { get; private set; }
    public State Failed { get; private set; }

    public Event<RoutingSlipActivityCompleted> ActivityCompleted { get; private set; }
    public Event<RoutingSlipCompleted> Completed { get; private set; }
    public Event<RoutingSlipFaulted> Faulted { get; private set; }
}
```

## Register the Saga

Register the state machine with a known endpoint name, so the routing slip can address it. The in-memory repository keeps the example short; use a persistent saga repository in production.

```csharp
using MessageTransit;

services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<MonitorRoutingSlip, MonitorState>()
        .InMemoryRepository()
        .Endpoint(e => e.Name = "routing-slip-monitor");

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });
});
```

## Add the Subscription to the Routing Slip

Add a subscription for the events the saga handles, using the address of the saga's endpoint.

```csharp
using MessageTransit;
using MessageTransit.Courier.Contracts;

var builder = new RoutingSlipBuilder(NewId.NextGuid());

builder.AddActivity("DownloadImage", new Uri("rabbitmq://localhost/execute_downloadimage"),
    new
    {
        ImageUri = new Uri("http://images.google.com/someImage.jpg")
    });
builder.AddActivity("FilterImage", new Uri("rabbitmq://localhost/execute_filterimage"));
builder.AddVariable("WorkPath", @"\dfs\work");

builder.AddSubscription(new Uri("queue:routing-slip-monitor"),
    RoutingSlipEvents.ActivityCompleted | RoutingSlipEvents.Completed | RoutingSlipEvents.Faulted);

var routingSlip = builder.Build();

await bus.Execute(routingSlip);
```

> [!NOTE]
> Once a routing slip has a subscription, its events are sent to the subscribed addresses and are no longer published. To keep publishing the events as well, include `RoutingSlipEvents.Supplemental` in every subscription.
