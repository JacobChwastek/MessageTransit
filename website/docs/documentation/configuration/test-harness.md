# Test Harness

The MessageTransit [test harness](../concepts/testing.md) adds a testable bus to an existing service collection. Register it with `AddMessageTransitTestHarness`, then resolve `ITestHarness` from the service provider.

```csharp
await using var provider = new ServiceCollection()
    .AddMessageTransitTestHarness(x =>
    {
        x.AddConsumer<SubmitOrderConsumer>();
    })
    .BuildServiceProvider(true);

var harness = provider.GetRequiredService<ITestHarness>();

await harness.Start();
```

## Lifecycle Methods

- `await harness.Start()` starts the hosted services registered in the container, including the bus, and begins capturing messages. `await provider.StartTestHarness()` resolves the harness and starts it in one call.
- `await harness.Stop()` stops the hosted services in reverse order.
- `harness.TestTimeout` and `harness.TestInactivityTimeout` limit how long the harness waits for messages. To configure them, see [SetTestTimeouts](../concepts/testing.md#settesttimeouts).

## Communication Methods

- `await harness.Bus.Publish(new MessageToPublish())` publishes a message.
- `harness.GetRequestClient<T>()` returns a request client for the message type `T`.
- `await harness.GetConsumerEndpoint<TConsumer>()` returns the send endpoint for a consumer, using the endpoint name formatter.

## Instance Methods

- `Sent`: messages that were sent
- `Consumed`: messages that were consumed
- `Published`: messages that were published

Each list is checked asynchronously. For example, `await harness.Consumed.Any<SubmitOrder>()` returns `true` when a matching message is consumed, or `false` when the test timeout or the inactivity timeout elapses first.

## Component Harnesses

- `harness.GetConsumerHarness<TConsumer>()` returns the harness for a consumer registered with `AddConsumer`. Its `Consumed` list contains the messages consumed by that consumer.
- `harness.GetSagaStateMachineHarness<TStateMachine, TInstance>()` returns the harness for a saga state machine. Use `Exists(correlationId, x => x.Submitted)` to wait for an instance to reach the `Submitted` state, and the `Created`, `Sagas`, and `Consumed` lists to inspect instances and messages.
- `harness.GetSagaHarness<TSaga>()` returns the harness for a consumer saga.
