# Entity Framework

NuGet package: [MessageTransit.EntityFrameworkCore](https://nuget.org/packages/MessageTransit.EntityFrameworkCore/)

> [!NOTE]
> MessageTransit supports Entity Framework Core only; there is no Entity Framework 6 integration. To move an application from EF6, see [Migrating from Entity Framework 6 to EF Core](../../../migration/entity-framework-core.md).

An example saga instance is shown below, which is orchestrated using a saga state machine. The _CorrelationId_ will be the primary key, and
_CurrentState_ will be used to store the current state of the saga instance.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }

    // If using Optimistic concurrency, this property is required
    public byte[] RowVersion { get; set; }
}
```

The instance properties are configured using a _SagaClassMap_.

> [!WARNING]
> The `SagaClassMap` has a default mapping for the `CorrelationId` as the primary key. If you create your own mapping, you must follow the same convention, or at
> least make it a Clustered Index + Unique, otherwise you will likely experience deadlock exceptions and/or performance issues in high throughput scenarios.

```csharp
public class OrderStateMap : 
    SagaClassMap<OrderState>
{
    protected override void Configure(EntityTypeBuilder<OrderState> entity, ModelBuilder model)
    {
        entity.Property(x => x.CurrentState).HasMaxLength(64);
        entity.Property(x => x.OrderDate);

        // If using Optimistic concurrency, otherwise remove this property
        entity.Property(x => x.RowVersion).IsRowVersion();
    }
}
```

Include the instance map in a _DbContext_ class that will be used by the saga repository.

```csharp
public class OrderStateDbContext : 
    SagaDbContext
{
    public OrderStateDbContext(DbContextOptions options)
        : base(options)
    {
    }

    protected override IEnumerable<ISagaClassMap> Configurations
    {
        get { yield return new OrderStateMap(); }
    }
}
```

## Configuration

Once the class map and associated _DbContext_ class have been created, the saga repository can be configured with the saga registration, which is done using the
configuration method passed to _AddMessageTransit_. The following example shows how the repository is configured for using Microsoft Dependency Injection
Extensions, which are used by default with Entity Framework Core.

```csharp
services.AddMessageTransit(cfg =>
{
    cfg.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .EntityFrameworkRepository(r =>
        {
            r.ConcurrencyMode = ConcurrencyMode.Pessimistic; // or use Optimistic, which requires RowVersion

            r.AddDbContext<DbContext, OrderStateDbContext>((provider,builder) =>
            {
                builder.UseSqlServer(connectionString, m =>
                {
                    m.MigrationsAssembly(Assembly.GetExecutingAssembly().GetName().Name);
                    m.MigrationsHistoryTable($"__{nameof(OrderStateDbContext)}");
                });
            });
        });
});
```

### PostgreSQL

By default, MessageTransit uses Microsoft SQL Server locking statements to handle concurrency. When using PostgreSQL, MySQL, or SQLite, specify the matching
lock statement provider in the repository configuration, such as `UsePostgres`, `UseMySql`, or `UseSqlite`.

The following shows an example for PostgreSQL.

```csharp
services.AddMessageTransit(cfg =>
{
    cfg.AddSagaStateMachine<OrderStateMachine, OrderState>()
        .EntityFrameworkRepository(r =>
        {
            r.ConcurrencyMode = ConcurrencyMode.Optimistic; // or use Pessimistic, which does not require RowVersion

            r.AddDbContext<DbContext, OrderStateDbContext>((provider,builder) =>
            {
                builder.UseNpgsql(connectionString, m =>
                {
                    m.MigrationsAssembly(Assembly.GetExecutingAssembly().GetName().Name);
                    m.MigrationsHistoryTable($"__{nameof(OrderStateDbContext)}");
                });
            });

            //This line is added to enable PostgreSQL features
            r.UsePostgres();
        });
});
```

In PostgreSQL, every table already has a [hidden system column](https://www.postgresql.org/docs/current/ddl-system-columns.html) named `xmin`, of type
`xid`, that can be used as the row version. For this reason, a separate RowVersion column is not needed when using optimistic concurrency. Instead, declare the
RowVersion property as a `uint` and map it in the `OrderStateMap` class.

The example below shows the `OrderState` model using the PostgreSQL row version.

```csharp
public class OrderState :
    SagaStateMachineInstance
{
    public Guid CorrelationId { get; set; }
    public string CurrentState { get; set; }

    public DateTime? OrderDate { get; set; }

    // If using Optimistic concurrency, this property is required
    public uint RowVersion { get; set; }
}
```

The state mapping must also be modified to use the PostgreSQL `xmin` column.

```csharp
public class OrderStateMap : 
    SagaClassMap<OrderState>
{
    protected override void Configure(EntityTypeBuilder<OrderState> entity, ModelBuilder model)
    {
        entity.Property(x => x.CurrentState).HasMaxLength(64);
        entity.Property(x => x.OrderDate);

        // If using Optimistic concurrency, otherwise remove this property
        entity.Property(x => x.RowVersion)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .IsRowVersion();
    }
}
```

### Job Saga

A single `DbContext` can be registered in the container which can then be used to configure sagas that are mapped by the `DbContext`. For
example, [Job Consumers](../../patterns/job-consumers.md) use three saga state machines, and the Entity Framework Core package includes the
`JobServiceSagaDbContext`, which maps all three. Register the `DbContext` using the standard Entity Framework configuration extensions (PostgreSQL in
this example), then configure the job saga state machines to use it.

```csharp
services.AddDbContext<JobServiceSagaDbContext>(builder =>
    builder.UseNpgsql(Configuration.GetConnectionString("JobService"), m =>
    {
        m.MigrationsAssembly(Assembly.GetExecutingAssembly().GetName().Name);
        m.MigrationsHistoryTable($"__{nameof(JobServiceSagaDbContext)}");
    }));

services.AddMessageTransit(x =>
{
    x.AddJobSagaStateMachines()
        .EntityFrameworkRepository(r =>
        {
            r.ExistingDbContext<JobServiceSagaDbContext>();
            r.UsePostgres();
        });

    // other configuration, such as consumers, etc.
});
```

## Multiple DbContexts

Multiple `DbContext` can be registered in the container which can then be used to configure sagas that are mapped by the `DbContext` and injected into other
components. Calling the `AddDbContext` extension method will register a scoped `DbContext` by default. For simple scenarios where there is a single `DbContext`
this will work. However, in scenarios where there is at least one other `DbContext` the dotnet command that generates Entity Framework migrations will not work.
To resolve this issue, you'll need to perform the following steps:

1. Make sure that each `DbContext` has a constructor that takes `DbContextOptions<TContext>` instead of `DbContextOptions`.

2. Run the Entity Framework Core command to create your migrations as shown below.

    ```bash
    dotnet ef migrations add InitialCreate -c JobServiceSagaDbContext
    ```

3. Run the Entity Framework Core command to sync with the database as shown below.

    ```bash
    dotnet ef database update -c JobServiceSagaDbContext
    ```
