# Integrating with other systems

Often you need to consume messages from your broker that come from non-MessageTransit
systems. The key points are below.

## Key Points

> [!NOTE]
> You must specifically configure the receive endpoint

Exclude this endpoint from the topology mapping. Since this endpoint is defined
by a different system, MessageTransit does not need to create its topology.

```csharp
endpointConfigurator.ConfigureConsumeTopology = false;
```

Add the `RawJsonSerializer` to the list of serializers supported. The serializer 
specifically looks for `application/json` versus the standard content-type used
by MessageTransit which is `application/vnd.messagetransit+json`.

```csharp
endpointConfigurator.UseRawJsonDeserializer();
```

If you want MessageTransit to bind the endpoint to the correct topic you can do the following:

```csharp
if(endpointConfigurator is IRabbitMqReceiveEndpointConfigurator rabbit) 
{
    rabbit.Bind("your-target-topic");
}
```

## If the existing system isn't setting the content type

If the messages doesn't have a content-type set, you can tell MessageTransit
what the default content type should be. Since, as the app developer, you know
the content is `application/json` you can set that manually. Then when a 
message comes in without a header, MessageTransit will select the correct deserializer.

```csharp
endpointConfigurator.DefaultContentType = new ContentType("application/json");
endpointConfigurator.UseRawJsonDeserializer();
```
