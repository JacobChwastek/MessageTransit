# Upgrading the Quartz scheduler to Quartz 4

In the first release after 1.0.0, `MessageTransit.Quartz` depends on Quartz 4 instead of Quartz 3. Release 1.0.0 depends on Quartz 3. An application that references Quartz 3.x directly must move that reference to 4.x as well, because NuGet resolves one version per application and a lower direct reference is reported as a package downgrade. `MessageTransit.Quartz` no longer references `Quartz.Extensions.Hosting`: in Quartz 4, `AddQuartz` and `AddQuartzHostedService` are part of the `Quartz` package, so remove any `Quartz.Extensions.Hosting` 3.x reference.

Most of the MessageTransit API is unchanged. `UseInMemoryScheduler` and its overloads, `AddQuartzConsumers()` and `ConfigureQuartzConsumers()` keep their signatures. Scheduled messages are still stored by the durable `MessageTransitScheduleMessageJob` job, with the same job data as before.

## Changes in MessageTransit.Quartz

Quartz 4 cannot start a scheduler again after it shuts down. To let a bus stop and start again, MessageTransit now decides whether to shut a scheduler down by who created it.

| Change | Effect | What to do |
| --- | --- | --- |
| `QuartzSchedulerOptions.JobFactoryFactory` is removed. | Code that assigns the property no longer compiles. | Remove the assignment. When the bus starts the in-memory scheduler, it stores itself in the scheduler context, and scheduled message jobs send through that bus, so no job factory is needed. |
| The default `QuartzSchedulerOptions.SchedulerFactory` is built with Quartz 4's `QuartzSchedulerBuilder`. Setting the property to `null` throws `ArgumentNullException`. | A scheduler that MessageTransit creates, for example with `UseInMemoryScheduler()`, shuts down when the bus stops, and a new one is built when the bus starts again. | Nothing. To configure the scheduler yourself, build a factory with `QuartzSchedulerBuilder.Create(...)` and pass it to `UseInMemoryScheduler`. |
| A scheduler from your own factory, passed to `UseInMemoryScheduler(schedulerFactory)` or set as `QuartzSchedulerOptions.SchedulerFactory`, goes into standby when the bus stops. The bus used to shut it down. | The bus can start the same scheduler again, and the scheduler stays alive until its owner shuts it down. | Dispose the factory, or shut the scheduler down, when the application no longer needs it. |
| With `AddQuartz()` and `AddQuartzConsumers()`, the scheduler goes into standby when the bus stops and shuts down when the service provider is disposed, honoring `QuartzHostedServiceOptions.WaitForJobsToComplete`. A start delayed by `QuartzHostedServiceOptions.StartDelay` is canceled if the bus stops first. | Stopping and starting the bus in the same container reuses one scheduler. | Nothing in a hosted application, which disposes the service provider on shutdown. Elsewhere, dispose the service provider. |
| `QuartzTimeAdjustment` moves the clock of its own scheduler instead of a process-wide clock. | `AdvanceTime` throws `InvalidOperationException` when the scheduler does not use an `AdjustableTimeProvider`. Disposing the adjustment moves the clock back by the total time it advanced. | Build the test scheduler with `UseTimeProvider(new AdjustableTimeProvider())`, as shown below. |

A scheduler factory owned by the application is disposed after the bus that uses it. In the example below, the service provider, and with it the bus, is disposed before the factory:

```csharp
await using var schedulerFactory = QuartzSchedulerBuilder.Create().Build();

var services = new ServiceCollection();

services.AddMessageTransit(x =>
{
    x.UsingInMemory((context, cfg) =>
    {
        cfg.UseInMemoryScheduler(schedulerFactory);

        cfg.ConfigureEndpoints(context);
    });
});

await using var provider = services.BuildServiceProvider();

var busControl = provider.GetRequiredService<IBusControl>();

await busControl.StartAsync();

// schedule messages

await busControl.StopAsync();
```

Tests that use `QuartzTimeAdjustment` give the scheduler an `AdjustableTimeProvider`. Both types are in the `MessageTransit.QuartzIntegration` namespace. With a container-registered scheduler:

```csharp
services.AddQuartz(q => q.UseTimeProvider(new AdjustableTimeProvider()));
```

With a scheduler factory passed to `UseInMemoryScheduler`:

```csharp
await using var schedulerFactory = QuartzSchedulerBuilder.Create(q => q.UseTimeProvider(new AdjustableTimeProvider())).Build();

using var adjustment = new QuartzTimeAdjustment(schedulerFactory);

await adjustment.AdvanceTime(TimeSpan.FromMinutes(10));
```

## Changes that come from Quartz 4

The [Quartz.NET documentation](https://www.quartz-scheduler.net/documentation/) describes Quartz 4 in full. These are the changes an application using `MessageTransit.Quartz` may notice:

| Change in Quartz 4 | Effect on scheduling | What to do |
| --- | --- | --- |
| Persistent job stores use the Quartz 4 database schema. | MessageTransit does not create or upgrade the store schema. | Create new stores with the Quartz 4 schema. `store.ProvisionSchema()` creates whatever the schema is missing when the scheduler starts. Check the Quartz 4 documentation before using a store created for Quartz 3. |
| The System.Text.Json serializer for persistent stores is part of the `Quartz` package. | A persistent store needs a serializer. | Configure it in code with `store.UseSystemTextJsonSerializer()`, as shown below. |
| A trigger group cannot be `null`. | Recurring schedules without a schedule group are stored in the Quartz default group, as they were with Quartz 3. | Nothing. |
| A scheduler takes its time from the `TimeProvider` set with `UseTimeProvider`. | `QuartzTimeAdjustment` changes that clock. | See the table above. |

```csharp
services.AddQuartz(q =>
{
    q.UsePersistentStore(store =>
    {
        store.UsePostgres(connectionString);
        store.UseSystemTextJsonSerializer();
    });
});
```

Other libraries in the application that reference Quartz are resolved to 4.x as well. Check that each one supports Quartz 4 before upgrading.

## Regression coverage

The [Quartz integration tests](https://github.com/JacobChwastek/MessageTransit/tree/master/tests/MessageTransit.QuartzIntegration.Tests) cover scheduling, rescheduling, canceling and recurring schedules, and restarting the bus with the default scheduler, a supplied scheduler factory and the Quartz consumers. They also cover canceling a delayed start when the bus stops, a persistent SQLite store that sends a message that was due while the scheduler was stopped and keeps a recurring schedule across a restart, recurring misfire policies, pausing and resuming, the default schedule group, and sending through the bus that owns the scheduler when several buses are configured.
