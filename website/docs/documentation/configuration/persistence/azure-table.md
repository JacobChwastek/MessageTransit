# Azure Table Storage

NuGet package: [MessageTransit.Azure.Cosmos.Table](https://nuget.org/packages/MessageTransit.Azure.Cosmos.Table/)

Azure Tables are exposed in two ways in Azure - via Storage accounts & via the premium offering within Cosmos DB APIs. This persistence supports both implementations and behind the curtains uses the Azure.Data.Tables library for communication.

> [!TIP]
> Azure Tables currently only supports Optimistic Concurrency. MessageTransit manages the ETag property in the payload context and uses this property for state machine updates. Concurrency errors can be spotted in logs via standard "Precondition Failed" errors from Table Storage.

> [!WARNING]
> Be sure to set DateTime properties as nullable when updated later in the saga. Failure to do this can result in 400 bad requests from Table Storage.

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

To configure a Table as the saga repository for a saga, use the code shown below using the _AddMessageTransit_ container extension.

```csharp
var cloudTable = new TableServiceClient("<storage account connection string>").GetTableClient("sagas");

services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .AzureTableRepository(r =>
        {
            r.ConnectionFactory(() => cloudTable);
        });
});
```

The container extension will register the saga repository in the container.

To configure the saga repository with a specific key formatter, use the code shown below with _KeyFormatter_ configuration extension.

```csharp
var cloudTable = new TableServiceClient("<storage account connection string>").GetTableClient("sagas");

services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .AzureTableRepository(r =>
        {
            r.ConnectionFactory(() => cloudTable);
            r.KeyFormatter(() => new ConstRowSagaKeyFormatter<OrderState>(typeof(OrderState).Name));
        });
});
```

Unlike the default `ConstPartitionSagaKeyFormatter`, `ConstRowSagaKeyFormatter` in this example uses `PartitionKey` to store the correlationId which may benefit from [scale-out capability of Tables](https://learn.microsoft.com/en-us/rest/api/storageservices/designing-a-scalable-partitioning-strategy-for-azure-table-storage#scalability).
