namespace MessageTransit.EntityFrameworkCoreIntegration.Tests.ReliableMessaging;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Middleware.Outbox;
using NUnit.Framework;


public interface IFirstBus : IBus
{
}


public interface ISecondBus : IBus
{
}


/// <summary>
/// A bus instance class for <see cref="IFirstBus" />, for buses registered with <c>AddMessageTransit&lt;TBus, TBusInstance&gt;</c>
/// </summary>
public sealed class FirstBusInstance : BusInstance<IFirstBus>, IFirstBus
{
    public FirstBusInstance(IBusControl busControl)
        : base(busControl)
    {
    }
}


public enum RegistrationOrder
{
    DefaultBusFirst,
    TypedBusFirst
}


/// <summary>
/// The registration a bus uses to make its scoped publish and send transactional
/// </summary>
public enum TransactionalBusRegistration
{
    TransactionalBus,
    TransactionalEnlistmentBus
}


public class TypedOutboxMessage
{
    public Guid Id { get; set; }
    public string PublishedBy { get; set; }
}


/// <summary>
/// Asks <see cref="RelayThroughFirstBusConsumer" /> to publish a <see cref="TypedOutboxMessage" /> with the same id
/// </summary>
public class TypedOutboxTrigger
{
    public Guid Id { get; set; }

    /// <summary>
    /// True when the consumer saves the changes of <see cref="FirstOutboxDbContext" /> itself
    /// </summary>
    public bool SaveChanges { get; set; }
}


/// <summary>
/// The outbox tables only, so each store can live in its own database without colliding with <see cref="ReliableDbContext" />
/// </summary>
public abstract class TypedOutboxDbContext : DbContext
{
    protected TypedOutboxDbContext(DbContextOptions options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}


public class FirstOutboxDbContext : TypedOutboxDbContext
{
    public FirstOutboxDbContext(DbContextOptions<FirstOutboxDbContext> options)
        : base(options)
    {
    }
}


public class SecondOutboxDbContext : TypedOutboxDbContext
{
    public SecondOutboxDbContext(DbContextOptions<SecondOutboxDbContext> options)
        : base(options)
    {
    }
}


public class DefaultOutboxDbContext : TypedOutboxDbContext
{
    public DefaultOutboxDbContext(DbContextOptions<DefaultOutboxDbContext> options)
        : base(options)
    {
    }
}


public class PostgresOutboxDbContext : TypedOutboxDbContext
{
    public PostgresOutboxDbContext(DbContextOptions<PostgresOutboxDbContext> options)
        : base(options)
    {
    }
}


public sealed record TypedOutboxDelivery(string Bus, Guid MessageId, Uri InputAddress, Guid? ConversationId);


/// <summary>
/// Records which bus consumed each <see cref="TypedOutboxMessage" />, shared by the consumers of every bus in the container
/// </summary>
public sealed class TypedOutboxDeliveries
{
    readonly ConcurrentQueue<TypedOutboxDelivery> _deliveries = new();
    readonly ConcurrentDictionary<Guid, TaskCompletionSource<TypedOutboxDelivery>> _waiting = new();

    public IReadOnlyList<TypedOutboxDelivery> All => _deliveries.ToArray();

    public void Record(string bus, ConsumeContext<TypedOutboxMessage> context)
    {
        var delivery = new TypedOutboxDelivery(bus, context.Message.Id, context.ReceiveContext.InputAddress, context.ConversationId);

        _deliveries.Enqueue(delivery);

        Waiting(delivery.MessageId).TrySetResult(delivery);
    }

    /// <summary>
    /// The first delivery of the message, or null when it is not consumed within <paramref name="timeout" />
    /// </summary>
    public async Task<TypedOutboxDelivery> Delivered(Guid messageId, TimeSpan timeout)
    {
        try
        {
            return await Waiting(messageId).Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    TaskCompletionSource<TypedOutboxDelivery> Waiting(Guid messageId)
    {
        return _waiting.GetOrAdd(messageId, _ => new TaskCompletionSource<TypedOutboxDelivery>(TaskCreationOptions.RunContinuationsAsynchronously));
    }
}


public sealed class FirstBusConsumer : IConsumer<TypedOutboxMessage>
{
    readonly TypedOutboxDeliveries _deliveries;

    public FirstBusConsumer(TypedOutboxDeliveries deliveries)
    {
        _deliveries = deliveries;
    }

    public Task Consume(ConsumeContext<TypedOutboxMessage> context)
    {
        _deliveries.Record(nameof(IFirstBus), context);
        return Task.CompletedTask;
    }
}


public sealed class SecondBusConsumer : IConsumer<TypedOutboxMessage>
{
    readonly TypedOutboxDeliveries _deliveries;

    public SecondBusConsumer(TypedOutboxDeliveries deliveries)
    {
        _deliveries = deliveries;
    }

    public Task Consume(ConsumeContext<TypedOutboxMessage> context)
    {
        _deliveries.Record(nameof(ISecondBus), context);
        return Task.CompletedTask;
    }
}


public sealed class DefaultBusConsumer : IConsumer<TypedOutboxMessage>
{
    readonly TypedOutboxDeliveries _deliveries;

    public DefaultBusConsumer(TypedOutboxDeliveries deliveries)
    {
        _deliveries = deliveries;
    }

    public Task Consume(ConsumeContext<TypedOutboxMessage> context)
    {
        _deliveries.Record(nameof(IBus), context);
        return Task.CompletedTask;
    }
}


/// <summary>
/// What <see cref="RelayThroughFirstBusConsumer" /> saw when it published through the scoped endpoint of <see cref="IFirstBus" />
/// </summary>
public sealed record TypedOutboxRelay(Guid MessageId, Type ScopedContextType, int TrackedOutboxMessages, bool DeliveredBeforeCompletion,
    Guid? ConversationId);


public sealed class TypedOutboxRelays
{
    readonly ConcurrentDictionary<Guid, TaskCompletionSource<TypedOutboxRelay>> _relays = new();

    public void Record(TypedOutboxRelay relay)
    {
        Waiting(relay.MessageId).TrySetResult(relay);
    }

    public Task<TypedOutboxRelay> Relayed(Guid messageId, TimeSpan timeout)
    {
        return Waiting(messageId).Task.WaitAsync(timeout);
    }

    TaskCompletionSource<TypedOutboxRelay> Waiting(Guid messageId)
    {
        return _relays.GetOrAdd(messageId, _ => new TaskCompletionSource<TypedOutboxRelay>(TaskCreationOptions.RunContinuationsAsynchronously));
    }
}


/// <summary>
/// Publishes through the scoped publish endpoint of <see cref="IFirstBus" /> while it consumes a message, on whichever bus it is registered
/// </summary>
public sealed class RelayThroughFirstBusConsumer : IConsumer<TypedOutboxTrigger>
{
    readonly FirstOutboxDbContext _dbContext;
    readonly TypedOutboxDeliveries _deliveries;
    readonly MessageTransit.DependencyInjection.IScopedBusContextProvider<IFirstBus> _provider;
    readonly MessageTransit.DependencyInjection.Bind<IFirstBus, IPublishEndpoint> _publishEndpoint;
    readonly TypedOutboxRelays _relays;

    public RelayThroughFirstBusConsumer(MessageTransit.DependencyInjection.Bind<IFirstBus, IPublishEndpoint> publishEndpoint,
        MessageTransit.DependencyInjection.IScopedBusContextProvider<IFirstBus> provider, FirstOutboxDbContext dbContext,
        TypedOutboxDeliveries deliveries, TypedOutboxRelays relays)
    {
        _publishEndpoint = publishEndpoint;
        _provider = provider;
        _dbContext = dbContext;
        _deliveries = deliveries;
        _relays = relays;
    }

    public async Task Consume(ConsumeContext<TypedOutboxTrigger> context)
    {
        var id = context.Message.Id;

        await _publishEndpoint.Value.Publish(new TypedOutboxMessage
        {
            Id = id,
            PublishedBy = nameof(IFirstBus)
        });

        var tracked = _dbContext.ChangeTracker.Entries<OutboxMessage>().Count();
        var delivered = await _deliveries.Delivered(id, TypedOutbox.NegativeWindow) != null;

        _relays.Record(new TypedOutboxRelay(id, _provider.Context.GetType(), tracked, delivered, context.ConversationId));

        if (context.Message.SaveChanges)
            await _dbContext.SaveChangesAsync(context.CancellationToken);
    }
}


/// <summary>
/// Stands in for the scoped context provider of the MongoDB bus outbox. The EF Core integration does not reference the MongoDB
/// integration, so it recognizes that provider by its type name.
/// </summary>
public sealed class MongoDbTypedBusScopedBusContextProvider<TBus> : MessageTransit.DependencyInjection.IScopedBusContextProvider<TBus>
    where TBus : class, IBus
{
    public MessageTransit.DependencyInjection.ScopedBusContext Context => throw new NotSupportedException();
}


public static class TypedOutbox
{
    public const string FirstHost = "first";
    public const string SecondHost = "second";
    public const string DefaultHost = "default";
    public const string RelayQueueName = "typed-outbox-relay";

    public static readonly TimeSpan QueryDelay = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan DeliveryTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How soon a signalled notification must end a wait, and the margin a delivery service gets on top of its query delay to find and
    /// deliver a saved message
    /// </summary>
    public static readonly TimeSpan WakeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long a negative assertion waits for a message that must not arrive
    /// </summary>
    public static readonly TimeSpan NegativeWindow = TimeSpan.FromSeconds(1);

    public static ServiceProviderOptions ValidatingOptions => new() { ValidateOnBuild = true, ValidateScopes = true };

    /// <summary>
    /// Long enough that a delivery within <see cref="WakeTimeout" /> was woken by the notification, and short enough that a wake-up
    /// the delivery service missed while it was still querying is followed by a poll within the test
    /// </summary>
    public static readonly TimeSpan WakeQueryDelay = TimeSpan.FromSeconds(20);

    /// <summary>
    /// True for the per-bus notification the bus outbox registers for <paramref name="busType" /> (any bus when null) and <paramref name="dbContextType" />
    /// </summary>
    public static bool IsTypedNotification(ServiceDescriptor descriptor, Type busType, Type dbContextType)
    {
        if (descriptor.IsKeyedService || !descriptor.ServiceType.IsGenericType || !typeof(BusOutboxNotification).IsAssignableFrom(descriptor.ServiceType))
            return false;

        Type[] arguments = descriptor.ServiceType.GetGenericArguments();

        return arguments.Length == 2 && (busType == null || arguments[0] == busType) && arguments[1] == dbContextType;
    }

    /// <summary>
    /// The notification the delivery service waits on between polls
    /// </summary>
    public static IBusOutboxNotification NotificationOf<TDbContext>(BusOutboxDeliveryService<TDbContext> service)
        where TDbContext : DbContext
    {
        var field = typeof(BusOutboxDeliveryService<TDbContext>).GetField("_notification", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.That(field, Is.Not.Null, "BusOutboxDeliveryService<TDbContext> no longer keeps its notification in _notification, update this test");

        return (IBusOutboxNotification)field.GetValue(service);
    }

    /// <summary>
    /// The single per-bus notification the bus outbox registers for <typeparamref name="TBus" /> and <typeparamref name="TDbContext" />
    /// </summary>
    public static IBusOutboxNotification TypedNotification<TBus, TDbContext>(IServiceCollection services, IServiceProvider provider)
        where TBus : class, IBus
        where TDbContext : DbContext
    {
        var descriptor = services.Single(x => IsTypedNotification(x, typeof(TBus), typeof(TDbContext)));

        return (IBusOutboxNotification)provider.GetRequiredService(descriptor.ServiceType);
    }

    public static string QueueName(string host)
    {
        return $"typed-outbox-{host}";
    }

    /// <summary>
    /// The options name the bus outbox of a typed bus uses for its delivery service options
    /// </summary>
    public static string OptionsName<TBus, TDbContext>()
    {
        return $"{typeof(TBus).AssemblyQualifiedName}:{typeof(TDbContext).AssemblyQualifiedName}";
    }

    /// <summary>
    /// Logging, host options and the delivery recorder, without any bus
    /// </summary>
    public static IServiceCollection CreateServices()
    {
        var services = new ServiceCollection();

        services.AddMessageTransitTextWriterLogger();
        services.AddOptions<TextWriterLoggerOptions>().Configure(options => options.Disable("Microsoft"));

        services.AddOptions<MessageTransitHostOptions>().Configure(options =>
        {
            options.WaitUntilStarted = true;
            options.StartTimeout = TimeSpan.FromSeconds(30);
            options.StopTimeout = TimeSpan.FromSeconds(10);
        });

        services.AddSingleton<TypedOutboxDeliveries>();
        services.AddSingleton<TypedOutboxRelays>();

        return services;
    }

    /// <summary>
    /// Registers the default bus and <see cref="IFirstBus" /> in the container, in the given order
    /// </summary>
    public static void AddBuses(IServiceCollection services, RegistrationOrder order, Action<IBusRegistrationConfigurator> configureDefaultBus,
        Action<IBusRegistrationConfigurator<IFirstBus>> configureFirstBus)
    {
        if (order == RegistrationOrder.DefaultBusFirst)
        {
            services.AddMessageTransit(configureDefaultBus);
            services.AddMessageTransit<IFirstBus>(configureFirstBus);
        }
        else
        {
            services.AddMessageTransit<IFirstBus>(configureFirstBus);
            services.AddMessageTransit(configureDefaultBus);
        }
    }

    /// <summary>
    /// An in-memory transport on its own host, with one receive endpoint for <typeparamref name="TConsumer" />
    /// </summary>
    public static void UseTestTransport<TConsumer>(this IBusRegistrationConfigurator configurator, string host)
        where TConsumer : class, IConsumer
    {
        configurator.AddConsumer<TConsumer>();

        configurator.UsingInMemory((context, cfg) =>
        {
            cfg.Host(new Uri($"loopback://{host}/"));

            cfg.ReceiveEndpoint(QueueName(host), e => e.ConfigureConsumer<TConsumer>(context));
        });
    }

    /// <summary>
    /// Registers a DbContext without a connection, for registration tests that never open the database
    /// </summary>
    public static IServiceCollection AddUnconnectedStore<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        return services.AddDbContext<TDbContext>(builder => builder.UseSqlServer());
    }

    public static IServiceCollection AddSqlServerStore<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        return services.AddDbContext<TDbContext>(UseSqlServer<TDbContext>);
    }

    public static void UseSqlServer<TDbContext>(DbContextOptionsBuilder builder)
        where TDbContext : DbContext
    {
        builder.UseSqlServer(TestDatabases.SqlServerConnectionString($"MessageTransitUnitTests_TypedOutbox_{typeof(TDbContext).Name}"),
            options => options.MinBatchSize(1));
    }

    public static IServiceCollection AddPostgresStore<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        return services.AddDbContext<TDbContext>(UsePostgres<TDbContext>);
    }

    public static void UsePostgres<TDbContext>(DbContextOptionsBuilder builder)
        where TDbContext : DbContext
    {
        builder.UseNpgsql(TestDatabases.PostgresConnectionString($"messagetransit_typed_outbox_{typeof(TDbContext).Name.ToLowerInvariant()}"));
    }

    public static TDbContext CreateDbContext<TDbContext>(Action<DbContextOptionsBuilder> configure)
        where TDbContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TDbContext>();

        configure(builder);

        return (TDbContext)Activator.CreateInstance(typeof(TDbContext), builder.Options);
    }

    public static async Task RecreateDatabase<TDbContext>(Action<DbContextOptionsBuilder> configure)
        where TDbContext : DbContext
    {
        await using var dbContext = CreateDbContext<TDbContext>(configure);

        await dbContext.Database.EnsureDeletedAsync();
        await dbContext.Database.EnsureCreatedAsync();
    }

    public static async Task ClearOutbox<TDbContext>(Action<DbContextOptionsBuilder> configure)
        where TDbContext : DbContext
    {
        await using var dbContext = CreateDbContext<TDbContext>(configure);

        await dbContext.Set<OutboxMessage>().ExecuteDeleteAsync();
        await dbContext.Set<OutboxState>().ExecuteDeleteAsync();
        await dbContext.Set<InboxState>().ExecuteDeleteAsync();
    }

    /// <summary>
    /// The number of outbox messages and outbox states saved in <typeparamref name="TDbContext" />
    /// </summary>
    public static async Task<int> CountOutboxRows<TDbContext>(IServiceProvider provider)
        where TDbContext : DbContext
    {
        await using var scope = provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<TDbContext>();

        return await dbContext.Set<OutboxMessage>().CountAsync() + await dbContext.Set<OutboxState>().CountAsync();
    }

    /// <summary>
    /// Waits until the delivery service has removed the delivered messages and their outbox from <typeparamref name="TDbContext" />
    /// </summary>
    public static async Task AssertDrained<TDbContext>(IServiceProvider provider)
        where TDbContext : DbContext
    {
        var deadline = DateTime.UtcNow + DeliveryTimeout;

        int remaining;
        do
        {
            remaining = await CountOutboxRows<TDbContext>(provider);
            if (remaining == 0)
                return;

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < deadline);

        Assert.Fail($"{typeof(TDbContext).Name} still holds {remaining} outbox rows {DeliveryTimeout} after delivery");
    }

    public static async Task<Guid> PublishThrough<TBus>(IServiceProvider scopeProvider)
        where TBus : class, IBus
    {
        var id = NewId.NextGuid();

        var publishEndpoint = scopeProvider.GetRequiredService<MessageTransit.DependencyInjection.Bind<TBus, IPublishEndpoint>>().Value;

        await publishEndpoint.Publish(new TypedOutboxMessage
        {
            Id = id,
            PublishedBy = typeof(TBus).Name
        });

        return id;
    }

    public static async Task<Guid> SendThrough<TBus>(IServiceProvider scopeProvider, string host)
        where TBus : class, IBus
    {
        var id = NewId.NextGuid();

        var sendEndpointProvider = scopeProvider.GetRequiredService<MessageTransit.DependencyInjection.Bind<TBus, ISendEndpointProvider>>().Value;

        var endpoint = await sendEndpointProvider.GetSendEndpoint(new Uri($"queue:{QueueName(host)}"));

        await endpoint.Send(new TypedOutboxMessage
        {
            Id = id,
            PublishedBy = typeof(TBus).Name
        });

        return id;
    }

    /// <summary>
    /// Publishes through the untyped <see cref="IPublishEndpoint" /> of the scope, which belongs to the default bus
    /// </summary>
    public static async Task<Guid> PublishThroughDefaultBus(IServiceProvider scopeProvider)
    {
        var id = NewId.NextGuid();

        var publishEndpoint = scopeProvider.GetRequiredService<IPublishEndpoint>();

        await publishEndpoint.Publish(new TypedOutboxMessage
        {
            Id = id,
            PublishedBy = nameof(IBus)
        });

        return id;
    }

    /// <summary>
    /// Asserts that <paramref name="dbContext" /> tracks one new outbox holding exactly the messages <paramref name="ids" />, all captured
    /// by the bus on <paramref name="host" />
    /// </summary>
    public static void AssertCaptured(DbContext dbContext, string host, params Guid[] ids)
    {
        List<OutboxMessage> messages = dbContext.ChangeTracker.Entries<OutboxMessage>().Select(x => x.Entity).ToList();
        var messageStates = dbContext.ChangeTracker.Entries<OutboxMessage>().Select(x => x.State).ToList();
        var outboxStates = dbContext.ChangeTracker.Entries<OutboxState>().Select(x => x.State).ToList();

        var name = dbContext.GetType().Name;

        Assert.Multiple(() =>
        {
            Assert.That(outboxStates, Is.EqualTo(new[] { EntityState.Added }), $"{name} should track one new OutboxState");
            Assert.That(messageStates, Has.Count.EqualTo(ids.Length), $"{name} should track one OutboxMessage per message");
            Assert.That(messageStates, Is.All.EqualTo(EntityState.Added), $"{name} should track the OutboxMessages as new");

            foreach (var id in ids)
                Assert.That(messages.Count(x => x.Body.Contains(id.ToString())), Is.EqualTo(1), $"{name} should track message {id}");

            Assert.That(messages.Select(x => x.DestinationAddress?.Host), Is.All.EqualTo(host), $"{name} messages should be addressed on the {host} bus");
        });
    }

    public static void AssertNothingCaptured(DbContext dbContext)
    {
        var name = dbContext.GetType().Name;

        Assert.Multiple(() =>
        {
            Assert.That(dbContext.ChangeTracker.Entries<OutboxMessage>(), Is.Empty, $"{name} should not track any OutboxMessage");
            Assert.That(dbContext.ChangeTracker.Entries<OutboxState>(), Is.Empty, $"{name} should not track any OutboxState");
        });
    }

    public static async Task AssertNotDelivered(this TypedOutboxDeliveries deliveries, Guid id, TimeSpan window)
    {
        var delivery = await deliveries.Delivered(id, window);

        Assert.That(delivery, Is.Null, $"message {id} should not be delivered yet, but {delivery?.Bus} consumed it on {delivery?.InputAddress}");
    }

    public static Task AssertDeliveredBy(this TypedOutboxDeliveries deliveries, Guid id, string bus, string host)
    {
        return deliveries.AssertDeliveredBy(id, bus, host, DeliveryTimeout);
    }

    public static async Task AssertDeliveredBy(this TypedOutboxDeliveries deliveries, Guid id, string bus, string host, TimeSpan timeout)
    {
        var delivery = await deliveries.Delivered(id, timeout);

        Assert.That(delivery, Is.Not.Null, $"message {id} was not delivered within {timeout}");
        Assert.Multiple(() =>
        {
            Assert.That(delivery.Bus, Is.EqualTo(bus), $"message {id} was consumed by the wrong bus");
            Assert.That(delivery.InputAddress.Host, Is.EqualTo(host), $"message {id} was received on the wrong transport");
        });
    }
}


/// <summary>
/// Starts and stops the hosted services of a validated service provider in registration order, like the generic host does
/// </summary>
public sealed class TypedOutboxHost : IAsyncDisposable
{
    readonly IHostedService[] _hostedServices;

    TypedOutboxHost(ServiceProvider provider, IHostedService[] hostedServices)
    {
        Provider = provider;
        _hostedServices = hostedServices;
    }

    public ServiceProvider Provider { get; }

    public TypedOutboxDeliveries Deliveries => Provider.GetRequiredService<TypedOutboxDeliveries>();

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            foreach (var hostedService in _hostedServices.Reverse())
                await hostedService.StopAsync(timeout.Token);
        }
        finally
        {
            await Provider.DisposeAsync();
        }
    }

    public static async Task<TypedOutboxHost> Start(IServiceCollection services)
    {
        var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);

        try
        {
            IHostedService[] hostedServices = provider.GetServices<IHostedService>().ToArray();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            foreach (var hostedService in hostedServices)
                await hostedService.StartAsync(timeout.Token);

            return new TypedOutboxHost(provider, hostedServices);
        }
        catch
        {
            await provider.DisposeAsync();
            throw;
        }
    }
}
