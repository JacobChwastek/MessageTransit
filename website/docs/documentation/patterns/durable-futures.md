# Durable Futures

## Introduction

Durable futures address the complexity inherent in a distributed, event-based architecture.

## Request, Response

One of the most understood concepts in software development is request/response. In the simplest form, call/return, this conversation pattern between a client and a service, is the most commonly used idiom in software development.

```csharp
var response = service.Method(request);
```

As programming languages have evolved, along with the common use of asynchronous programming models, remote procedure calls (RPC) via HTTP and other protocols, and message-based systems, the most understood pattern continues to be request/response.

#### HTTP Client

```csharp
var responseMessage = await httpClient.GetAsync();
```

#### MessageTransit Request Client

```csharp
var response = await client.GetResponse<TResponse>(new Request());
```

In each of these examples, _await_ is a key enabler. Requests are sent asynchronously over a network connection to the remote service that produces a response which is then delivered to the client. 

With HTTP, a connection is maintained by the client on which the response is sent. With MessageTransit, a _requestId_ and _responseAddress_ passed to the service are used to send the response which is then read from the queue by the client bus and correlated back to the request.

![Request Response](../../assets/requestResponse.svg "Request Response")

## Task

The return type, `Task<T>`, is a C# language feature that represents a _future_. It's a reference type which means it is only accessible by reference. Since `Task<T>` is a future, it promises to deliver at some point:

- `T` _(completed)_
- An exception _(faulted)_
- A task canceled exception _(canceled)_

`ValueTask<T>` is not covered here; it behaves similarly but should only be awaited once.

> [!NOTE]
> Prior to the addition of `async` and `await`, writing asynchronous code was significantly more complex. _Continuation passing_ was commonly used, resulting in deeply nested code that was difficult to understand and even more difficult to debug. Without a doubt, `async` and `await` are two of the best keywords in C#.

## Futures

A durable future applies the same idea to messaging. It is a saga state machine whose instance, a `FutureState`, represents the result of a command. A client sends the command and waits for the result, while the future coordinates the work and stores its progress in a saga repository. Because that state is persisted, a result can outlive the process that started the work.

A future is defined by deriving from `Future<TCommand, TResult>`. In the example below, the future is started by an `OrderShake` command and completes with a `ShakeCompleted` result.

```csharp
public interface OrderShake
{
    Guid OrderId { get; }
    Guid OrderLineId { get; }
    string Flavor { get; }
}

public interface PourShake
{
    Guid OrderLineId { get; }
    string Flavor { get; }
}

public interface ShakeReady
{
    Guid OrderLineId { get; }
    string Flavor { get; }
}

public interface ShakeCompleted
{
    Guid OrderId { get; }
    Guid OrderLineId { get; }
    string Description { get; }
}

public class ShakeFuture :
    Future<OrderShake, ShakeCompleted>
{
    public ShakeFuture()
    {
        ConfigureCommand(x => x.CorrelateById(context => context.Message.OrderLineId));

        SendRequest<PourShake>()
            .OnResponseReceived<ShakeReady>(x =>
                x.SetCompletedUsingInitializer(context => new { Description = $"{context.Message.Flavor} shake" }));
    }
}
```

When the future receives an `OrderShake` command, it creates a `PourShake` request from the command's properties and publishes it, since no request address is set. When the `ShakeReady` response arrives, the future completes. The `ShakeCompleted` result is initialized from the command first, and then from the values returned by the initializer. If the request faults, the future faults, and the fault is returned to the client.

The request is handled by an ordinary consumer that responds to it:

```csharp
public class PourShakeConsumer :
    IConsumer<PourShake>
{
    public Task Consume(ConsumeContext<PourShake> context)
    {
        return context.RespondAsync<ShakeReady>(new
        {
            context.Message.OrderLineId,
            context.Message.Flavor
        });
    }
}
```

The future, its saga repository, and the consumer that handles the request are registered with the bus:

```csharp
services.AddMessageTransit(x =>
{
    x.AddSagaRepository<FutureState>()
        .InMemoryRepository();

    x.AddFuture<ShakeFuture>();

    x.AddConsumer<PourShakeConsumer>();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.ConfigureEndpoints(context);
    });
});
```

The in-memory repository does not persist future state. To keep it across restarts, use a durable saga repository such as [Entity Framework Core](../configuration/persistence/entity-framework.md) for `FutureState`.

A client calls the future with the request client, in the same way it would call a request consumer:

```csharp
var client = serviceProvider.GetRequiredService<IRequestClient<OrderShake>>();

Response<ShakeCompleted> response = await client.GetResponse<ShakeCompleted>(new
{
    OrderId = NewId.NextGuid(),
    OrderLineId = NewId.NextGuid(),
    Flavor = "Chocolate"
});
```
