# SignalR

The `MessageTransit.SignalR` package provides a SignalR backplane that can be configured with a few lines of code. The concept of a SignalR backplane is described in [Introduction to Scaleout in SignalR](https://learn.microsoft.com/en-us/aspnet/signalr/overview/performance/scaleout-in-signalr). That article covers ASP.NET SignalR for .NET Framework, but the scale-out concepts are the same for ASP.NET Core SignalR.

**.NET Framework SignalR _(which MessageTransit does not support)_ Backplane Options:**

* SQLServer
* Redis
* Azure Service Bus

**.NET Core SignalR (which MessageTransit _WILL_ work for) Backplane Options:**

* Redis (official)
* Azure SignalR Service (official)
* MessageTransit (unofficial)
    * RabbitMq
    * ActiveMq
    * Azure Service Bus

## Quickstart

Add the `MessageTransit.SignalR` package and the transport package (`MessageTransit.RabbitMQ` in this example), then configure SignalR and the backplane in
`Program.cs`.

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();

builder.Services.AddMessageTransit(x =>
{
    // add each hub that uses the backplane
    x.AddSignalRHub<ChatHub>();

    x.UsingRabbitMq((context, cfg) =>
    {
        cfg.Host("localhost", "/", h =>
        {
            h.Username("guest");
            h.Password("guest");
        });

        // configures the consumer and hub endpoints
        cfg.ConfigureEndpoints(context);
    });
});

var app = builder.Build();

app.MapHub<ChatHub>("/chat");

app.Run();

public class ChatHub : Hub
{
}
```

The consumers needed for the backplane are configured on temporary endpoints, which are non-durable and auto-deleted when the bus stops.

## Hub Endpoints

The core of communication contracts between the client and server are hubs. Depending on your application and complexity you might have a few hubs as a separation of concern for your application. The backplanes work through 5 types of events **per hub**.

Each of these maps to a MessageTransit message type:

* `All<THub>` - Invokes the method (with args) for each connection on the specified hub
    * The `ExcludedConnectionIds` property allows exclusion of specific connection ids
* `Connection<THub>` - Invokes the method (with args) for the specific connection
    * The `ConnectionId` indicates which connection id to send the message to. If no active connection was found for this id, no exception will be thrown and the message will be completed without further processing.
* `Group<THub>` - Invokes the method (with args) for all connections belonging to the specified group
    * The `GroupName` property indicates the name of the target group
    * The `ExcludedConnectionIds` property allows exclusion of specific connection ids
* `GroupManagement<THub>` - Adds or removes a connection to the group (on a remote server)
* `User<THub>` - Invokes the method (with args) for all connections belonging to the specific user id
    * The `UserId` property indicates the id of the user to be targeted. Note that although similar, this differs from `Connection<THub>` since the user id is generally a specific identifier given to a user, whereas the connection id is usually a random identifier assigned to each connection

All event types contain a property `Messages` which transports the payload as an `IReadOnlyDictionary<string, byte[]>`.

Each of these message types has a corresponding consumer, which gets a `HubLifetimeManager<THub>` through DI to perform the specific task. Messages sent through these endpoints will be published on your configured message broker, and once consumed, will be sent to your SignalR clients according to the configured message type.

In case an exception occurs while sending a message through the SignalR connection, an exception will be logged, but the message itself will still be marked as completed.

MessageTransit's helper extension method will create an endpoint per consumer per hub, which follows the typical recommendation of one consumer per endpoint. Because of this, the number of endpoints can grow quickly if you have many hubs. It's best to also read some [SignalR Limitations](https://learn.microsoft.com/en-us/aspnet/signalr/overview/performance/scaleout-in-signalr#limitations), to understand what can become potential bottlenecks with SignalR and your backplane. SignalR recommends re-thinking your strategy for very high throughput, real-time applications (video games).

## Interop

With MessageTransit as the backplane, other services can interact with it by publishing the appropriate message for the hub.

`GroupManagement<THub>` is sent by the backplane itself when connections are added to or removed from groups, and should not be published by applications.
Only `All<THub>`, `Connection<THub>`, `Group<THub>`, and `User<THub>` should be used.

To publish a message from a back-end service (for example a worker service):

```csharp
IReadOnlyList<IHubProtocol> protocols = new IHubProtocol[] { new JsonHubProtocol() };

await busControl.Publish<All<ChatHub>>(new
{
    Messages = protocols.ToProtocolDictionary("broadcastMessage", new object[] { "backend-process", "Hello" })
});
```

The lifetime of the message looks like this:

1. An `All<ChatHub>` message, including your payload will be published to your configured broker.
2. All (or a select few, depending on how you configured MessageTransit) consumers which registered `.AddSignalRHub<ChatHub>(...)` will receive the message.
3. The message will be published through the SignalR connection.
4. Your client will receive the message.

A slightly more complex example of how you would send a message to a specific group, but exclude specific connection ids would look like this:

```csharp
await busControl.Publish<Group<ChatHub>>(new
{
    GroupName = "ServiceDeskEmployees",
    ExcludedConnectionIds = new [] { "11b9c749-69a2-4f3e-8a8b-968122156220", "1737778b-c836-4023-a255-51c2e4898c43" },
    Messages = protocols.ToProtocolDictionary("broadcastMessage", new object[] { "backend-process", "Hello" })
});
```

This example would send the message to a group called "ServiceDeskEmployees", but exclude the specified connection ids from receiving the message.

## Complex Hubs

Your ASP.NET Core might have complex Hubs, with multiple interfaces injected.

```csharp
public class ProductHub : Hub
{
    public ProductHub(
        IService1 service1,
        IService2 service2,
        ICache cache,
        IMapper mapper
    )
    {
        //...
    }

    // Hub Methods...
}
```

Your back end service might exist in a separate project and namespace, with no knowledge of the hubs or injected services. However, even if said service does not use SignalR, you might still want to publish messages which pass through the broker and end up being sent to your client.

Because MessageTransit routes messages by message type, and the hub type (including its namespace) is part of the message type, create marker hubs in the back-end service with the same namespace and name, used only for publishing. The back-end service then does not need the hub dependencies, and the messages it publishes are still picked up by the SignalR integration.

```csharp
namespace YourNamespace.Should.Match.The.Hubs
{
    public class ProductHub : Hub
    {
        // That's it, nothing more needed.
    }
}
```

## Protocol Dictionary

SignalR supports multiple protocols for communicating with the Hub, the "serialized message" that is sent over the backplane is translated for each protocol method supported. The Extension method `.ToProtocolDictionary(...)` helps facilitate this translation into the protocol for communication.

## Considerations

-   [Sticky Sessions is required, unless you force Websockets only](https://github.com/aspnet/SignalR/issues/2002#issuecomment-383622076)
- [Also a good read](https://rolandguijt.com/scaling-out-your-asp-net-core-signalr-application/)
- Although [Introduction to Scaleout in SignalR](https://learn.microsoft.com/en-us/aspnet/signalr/overview/performance/scaleout-in-signalr) is written for ASP.NET SignalR for .NET Framework, the scale-out concepts still apply.
- Having a single hub is fine, but only use multiple hubs [for organization, not performance](https://stackoverflow.com/a/22151160).
