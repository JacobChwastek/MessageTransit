# Azure Cosmos DB

> [!WARNING]
> `MessageTransit.Azure.Cosmos` is not yet published on NuGet.org. To use it, [build the packages from source](https://github.com/JacobChwastek/MessageTransit#build-source-and-local-packages).

NuGet package: `MessageTransit.Azure.Cosmos` (not yet published)

When using Azure Cosmos DB, no additional saga properties are required. An Azure Cosmos DB document has an `_etag` used for optimistic concurrency, however, the saga instance class does not require it. MessageTransit manages the *_etag* property under the hood using a *payload* on the `SagaConsumeContext`.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }
}
```

To obtain the saga instance *_etag* value:

```csharp
string eTag = context.TryGetPayload<SagaETag>(out var payload) ? payload.ETag : null;
```

## Configuration

To configure Cosmos DB as the saga repository for a saga, use the code shown below using the _AddMessageTransit_ container extension.

```csharp
services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .CosmosRepository(endpointUri, key, r =>
        {
            r.DatabaseId = "production-db"; // required

            // kebab case formatter is used by default if not specified (OrderState -> order-state)
            r.CollectionId = "sagas";
        });
});
```

To use the CosmosDb emulator, specify it in the configuration.

```csharp
services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .CosmosRepository(r =>
        {
            r.ConfigureEmulator();

            r.DatabaseId = "test";
        });
});
```

The container extension will register the saga repository in the container. For more details on container configuration, review the [configuration](../../patterns/saga/index.md) section of the documentation.

## Other Considerations

When using Azure Cosmos, documents must have an `id` property which is used as the document's identity. MessageTransit saga instance use a `CorrelationId` property to identify the instance. 

So there are two ways to create your Cosmos DB saga class, which can have different implications depending on your usage. ETag must also be present, which is used for optimistic concurrency. Never set this property in application code; it is managed by Cosmos DB.

If event correlation expressions are used which include the _CorrelationId_ property, it's important to add the JSON property names that match what's used in Cosmos DB.
The Cosmos DB saga repository uses `System.Text.Json` by default, so use the `JsonPropertyName` attribute from `System.Text.Json.Serialization`.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    [JsonPropertyName("id")]
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }

    [JsonPropertyName("_etag")]
    public string ETag { get; set; }
}
```

If you call `r.UseNewtonsoftJson()` when configuring the repository, use the Newtonsoft `JsonProperty` attribute instead.
