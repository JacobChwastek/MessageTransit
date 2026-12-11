# Dapper

NuGet package: [MessageTransit.DapperIntegration](https://nuget.org/packages/MessageTransit.DapperIntegration/)

> [!NOTE]
> `MessageTransit.DapperIntegration` depends on Microsoft.Data.SqlClient 7; see [Upgrading the SQL Server packages to Microsoft.Data.SqlClient 7](../../../migration/sql-server.md).

[Dapper][1] is a lightweight micro-ORM usable for saga persistence with Microsoft SQL Server. Dapper.Contrib is used for inserts and updates. To use custom SQL, implement `DatabaseContext<TSaga>` (in the `MessageTransit.DapperIntegration.Saga` namespace) and assign a factory to the `ContextFactory` property when configuring the repository.

When the default SQL is used, the `CorrelationId` property must have the `ExplicitKey` attribute. Properties that are not available as columns can be excluded from the generated SQL with the `Computed` attribute. If events are correlated using other properties, create indices on those columns for performance.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    [ExplicitKey]
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }
}
```

## Configuration

To configure Dapper as the saga repository for a saga, use the code shown below using the _AddMessageTransit_ container extension.

```csharp
services.AddMessageTransit(x =>
{
    x.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .DapperRepository(connectionString);
});
```

### Table Names

By default, the table name is the class name with an `s` suffix, so `OrderState` is stored in the `OrderStates` table. To use a different table name, add the Dapper.Contrib `[Table]` attribute to the saga class.

```csharp
[Table("OrderState")]
public class OrderState :
    SagaStateMachineInstance
{
    [ExplicitKey]
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }
}
```

## Limitations

### Correlation Expressions

The expressions that can be used for correlation are limited. These types of expressions are handled:

```csharp
x => x.CorrelationId == someGuid;
x => x.IsDone;
x => x.CorrelationId == someGuid && x.IsDone;
```

Multiple `&&` operators can be used in the expression, but `||` and negations are not supported. A `bool` property used as `x.IsDone` is only matched as `true`.

[1]: https://github.com/DapperLib/Dapper
