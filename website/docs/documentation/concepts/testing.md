# Testing

> [!NOTE]
> The test examples use NUnit. `MessageTransit.TestFramework` depends on NUnit 5, and the test harness itself works with any test framework; see [Moving tests to NUnit 5](../../migration/nunit-5.md).

MessageTransit is an asynchronous framework that enables the development of high-performance and flexible distributed applications. Because of MessageTransit's asynchronous underpinning, unit testing consumers, sagas, and routing slip activities can be significantly more complex. To simplify the creation of unit and integration tests, MessageTransit includes a [Test Harness](../configuration/test-harness.md) that simplifies test creation.

## Test Harness Features

- Simplifies configuration for a majority of unit test scenarios
- Provides an in-memory transport, saga repository, and message scheduler 
- Exposes published, sent, and consumed messages
- Supports Web Application Factory for testing ASP.NET Applications

## Test Harness Concepts

As stated above, MessageTransit is an asynchronous framework. In most cases, developers want to test that message consumption is successful, consumer behavior is as expected, and messages are published and/or sent. Because these actions are performed asynchronously, MessageTransit's test harness exposes several asynchronous collections allowing test assertions verifying developer expectations. These asynchronous collections are backed by an overall test timer and an inactivity timer, so it's important to use a test harness only once for a given scenario. Multiple test assertions, messages, and behaviors are normal in a given test, but unrelated scenarios should not share a single test harness.

MessageTransit's test harness is built around Microsoft's Dependency Injection and is configured using the `AddMessageTransitTestHarness` extension method. A test example is shown below that verifies a `SubmitOrderConsumer` consumes a request and responds to the requester.

```csharp
[Test] 
public async Task An_example_unit_test() 
{
    await using var provider = new ServiceCollection()
        .AddYourBusinessServices() // register all of your normal business services
        .AddMessageTransitTestHarness(x =>
        {
            x.AddConsumer<SubmitOrderConsumer>();
        })
        .BuildServiceProvider(true);

    var harness = provider.GetRequiredService<ITestHarness>();

    await harness.Start();

    var client = harness.GetRequestClient<SubmitOrder>();

    var response = await client.GetResponse<OrderSubmitted>(new
    {
        OrderId = InVar.Id,
        OrderNumber = "123"
    });

    Assert.That(await harness.Sent.Any<OrderSubmitted>(), Is.True);

    Assert.That(await harness.Consumed.Any<SubmitOrder>(), Is.True);

    var consumerHarness = harness.GetConsumerHarness<SubmitOrderConsumer>();

    Assert.That(await consumerHarness.Consumed.Any<SubmitOrder>());

    // test side effects of the SubmitOrderConsumer here
}
```

In the example above, the `AddMessageTransitTestHarness` method is used to configure MessageTransit, the in-memory transport, and the test harness on the service collection using all the default settings. This simple method is the same as the configuration shown below. The default settings eliminate all the extra code, simplifying the test set up.

```csharp
.AddMessageTransitTestHarness(x =>
{
    x.AddDelayedMessageScheduler();
    
    x.AddConsumer<SubmitOrderConsumer>();
    
    x.UsingInMemory((context, cfg) =>
    {
        cfg.UseDelayedMessageScheduler();
        
        cfg.ConfigureEndpoints(context);
    });
})
```

### Transport Support

MessageTransit's test harness can be used with any supported transport, and can also be used to write rider integration tests (there is no in-memory rider implementation for unit testing). For example, to create an integration test using RabbitMQ, the RabbitMQ transport can be configured as shown.

```csharp
.AddMessageTransitTestHarness(x =>
{
    x.AddConsumer<SubmitOrderConsumer>();
    
    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });
})
```

In this example, RabbitMQ is configured using the default settings (which specifies a broker running on `localhost` using the default username and password of `guest`).

### SetTestTimeouts

In the example above, `await harness.Consumed.Any<SubmitOrder>()` returns `true` as soon as a matching message is consumed. Otherwise it returns `false` once the bus has been inactive for `TestInactivityTimeout` (default 1.2 seconds, 30 minutes while debugging) or `TestTimeout` elapses (default 30 seconds, 50 minutes while debugging), whichever comes first. Both values come from [`TestHarnessOptions`](https://github.com/JacobChwastek/MessageTransit/blob/master/src/MessageTransit/Configuration/DependencyInjection/TestHarnessOptions.cs).

To set both the overall test timeout and the test inactivity timeout, call `SetTestTimeouts` on the configurator passed to `AddMessageTransitTestHarness`:

```csharp
.AddMessageTransitTestHarness(x =>
{
    x.SetTestTimeouts(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(5));

    x.AddConsumer<SubmitOrderConsumer>();
})
```

Either timeout value can be set individually using the appropriately named parameter:

```csharp
x.SetTestTimeouts(testTimeout: TimeSpan.FromSeconds(60));

x.SetTestTimeouts(testInactivityTimeout: TimeSpan.FromSeconds(5));
```

### Message Assertions

To read the messages that were sent you can use the `Select` or `SelectAsync` methods:

```csharp
var messageSent = await harness.Sent.SelectAsync<OrderSubmitted>()
    .FirstOrDefault();

Assert.That(messageSent?.Context.Message.OrderId, Is.EqualTo(orderId));
```

<details markdown>
<summary>If you don't limit the number of messages to wait for, e.g. by using the <code>.FirstOrDefault()</code>, then the <code>Select</code> and <code>SelectAsync</code> methods <strong>wait until the bus is inactive for <code>TestInactivityTimeout</code> or the <code>TestTimeout</code> elapses.</strong> While debugging, this means <strong>up to 30 minutes</strong> by default, making the debugging experience unpleasant.</summary>

For example, using Fluent Assertions the line below looks reasonable, but it blocks the test until the inactivity timeout or the test timeout expires.

```csharp
// Avoid: waits until the bus is inactive or the TestTimeout elapses
harness.Sent.Select<OrderSubmitted>()
    .Should().HaveCountGreaterThan(0);
```

</details>

## Web Application Factory

MessageTransit's test harness can be used with Microsoft's Web Application Factory, allowing unit and/or integration testing of ASP.NET applications. 

To configure MessageTransit's test harness for use with the Web Application Factory, call `AddMessageTransitTestHarness` in the set up as shown below.

```csharp
await using var application = new WebApplicationFactory<Program>()
    .WithWebHostBuilder(builder => 
        builder.ConfigureServices(services => 
            services.AddMessageTransitTestHarness()));

var testHarness = application.Services.GetTestHarness();

using var client = application.CreateClient();

var orderId = NewId.NextGuid();

var submitOrderResponse = await client.PostAsync("/Order", JsonContent.Create(new Order
{
    OrderId = orderId
}));

var consumerTestHarness = testHarness.GetConsumerHarness<SubmitOrderConsumer>();

Assert.That(await consumerTestHarness.Consumed.Any<SubmitOrder>(x => x.Context.Message.OrderId == orderId), Is.True);
```

## Examples

The following are examples of using the `TestHarness` to test various components.

### Consumer 

To test a consumer using the MessageTransit Test Harness:

```csharp
[Test]
public async Task ASampleTest() 
{
    await using var provider = new ServiceCollection()
        .AddMessageTransitTestHarness(cfg =>
        {
            cfg.AddConsumer<SubmitOrderConsumer>();
        })
        .BuildServiceProvider(true);

    var harness = provider.GetRequiredService<ITestHarness>();

    await harness.Start();

    var client = harness.GetRequestClient<SubmitOrder>();

    await client.GetResponse<OrderSubmitted>(new
    {
        OrderId = InVar.Id,
        OrderNumber = "123"
    });

    Assert.That(await harness.Sent.Any<OrderSubmitted>(), Is.True);

    Assert.That(await harness.Consumed.Any<SubmitOrder>(), Is.True);

    var consumerHarness = harness.GetConsumerHarness<SubmitOrderConsumer>();

    Assert.That(await consumerHarness.Consumed.Any<SubmitOrder>());

    // test side effects of the SubmitOrderConsumer here
}
```

### Request / Response

To test a Request using the MessageTransit Test Harness:

```csharp
[Test]
public async Task ASampleTest()
{
    await using var provider = new ServiceCollection()
        .AddMessageTransitTestHarness(cfg =>
        {
            cfg.AddHandler<SubmitOrder>(async context =>
            {
                await context.RespondAsync(new OrderResponse("OK"));
            });
        })
        .BuildServiceProvider(true);

    var harness = provider.GetRequiredService<ITestHarness>();

    await harness.Start();

    var client = harness.GetRequestClient<SubmitOrder>();

    var response = await client.GetResponse<OrderResponse>(new SubmitOrder
    {
        OrderNumber = "123"
    });

    Assert.That(response.Message.Status, Is.EqualTo("OK"));
}
```

### Saga State Machine

To test a saga state machine using the MessageTransit Test Harness:

```csharp
[Test]
public async Task ASampleTest()
{
    await using var provider = new ServiceCollection()
        .AddMessageTransitTestHarness(cfg =>
        {
            cfg.AddSagaStateMachine<OrderStateMachine, OrderState>();
        })
        .BuildServiceProvider(true);

    var harness = provider.GetRequiredService<ITestHarness>();

    await harness.Start();

    var sagaId = Guid.NewGuid();
    var orderNumber = "ORDER123";

    await harness.Bus.Publish(new OrderSubmitted
    {
        CorrelationId = sagaId,
        OrderNumber = orderNumber
    });

    Assert.That(await harness.Consumed.Any<OrderSubmitted>());

    var sagaHarness = harness.GetSagaStateMachineHarness<OrderStateMachine, OrderState>();

    Assert.That(await sagaHarness.Consumed.Any<OrderSubmitted>());

    Assert.That(await sagaHarness.Created.Any(x => x.CorrelationId == sagaId));

    var instance = sagaHarness.Created.ContainsInState(sagaId, sagaHarness.StateMachine, sagaHarness.StateMachine.Submitted);
    Assert.That(instance, Is.Not.Null, "Saga instance not found");
    Assert.That(instance.OrderNumber, Is.EqualTo(orderNumber));

    Assert.That(await harness.Published.Any<OrderApprovalRequired>(), Is.True);

    // test side effects of OrderState here
}
```

### Routing Slips

To test a routing slip activity using the MessageTransit Test Harness:

```csharp
[Test]
public async Task ASampleTest()
{
    await using var provider = new ServiceCollection()
        .AddMessageTransitTestHarness(cfg =>
        {
            cfg.AddActivity<MyActivity, MyActivityArgs, MyActivityLog>();
        })
        .BuildServiceProvider(true);

    var harness = provider.GetRequiredService<ITestHarness>();

    await harness.Start();

    var addr = harness.GetExecuteActivityAddress<MyActivity, MyActivityArgs>();
    var builder = new RoutingSlipBuilder(NewId.NextGuid());
    builder.AddActivity("test", addr, new {
        OrderNumber = "ORDER123"
    });

    await harness.Bus.Execute(builder.Build());

    Assert.That(await harness.Published.Any<RoutingSlipActivityCompleted>(), Is.True);

    // test side effects of MyActivity here
}
```
