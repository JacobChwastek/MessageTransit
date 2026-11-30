#nullable enable
namespace MessageTransit.Configuration;

using System;
using DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Middleware.Outbox;
using MongoDbIntegration;


public class MongoDbBusOutboxConfigurator : IMongoDbBusOutboxConfigurator
{
    readonly IBusRegistrationConfigurator _configurator;
    readonly MongoDbOutboxConfigurator _outboxConfigurator;
    bool _registerOutboxDeliveryService;

    public MongoDbBusOutboxConfigurator(IBusRegistrationConfigurator configurator, MongoDbOutboxConfigurator outboxConfigurator)
    {
        _outboxConfigurator = outboxConfigurator;
        _configurator = configurator;

        _registerOutboxDeliveryService = true;
    }

    /// <summary>
    /// The number of message to deliver at a time from the outbox
    /// </summary>
    public int MessageDeliveryLimit { get; set; } = 100;

    /// <summary>
    /// Transport Send timeout when delivering messages to the transport
    /// </summary>
    public TimeSpan MessageDeliveryTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public void DisableDeliveryService()
    {
        _registerOutboxDeliveryService = false;
    }

    /// <summary>
    /// Registers the bus outbox for the bus being configured. Inside <c>AddMessageTransit&lt;TBus&gt;</c>, the outbox and its
    /// delivery service belong to <c>TBus</c>; otherwise they belong to the default bus.
    /// </summary>
    /// <exception cref="ConfigurationException">The MongoDB bus outbox is already configured for another bus,
    /// or a typed bus already uses another scoped context provider, such as the bus outbox of another store or a transactional bus</exception>
    public virtual void Configure(Action<IMongoDbBusOutboxConfigurator>? configure)
    {
        configure?.Invoke(this);

        var busType = MongoDbBusOutboxOwnership.GetBusType(_configurator);
        if (busType != typeof(IBus))
        {
            var registrar = (ITypedBusOutboxRegistrar)Activator.CreateInstance(typeof(MongoDbTypedBusOutbox<>).MakeGenericType(busType))!;

            registrar.Register(_configurator, _registerOutboxDeliveryService, ConfigureDeliveryServiceOptions);
            return;
        }

        MongoDbBusOutboxOwnership.ThrowIfOwnedByAnotherBus(_configurator, typeof(IBus));

        _configurator.ReplaceScoped<IScopedBusContextProvider<IBus>, MongoDbScopedBusContextProvider<IBus>>();
        _configurator.AddSingleton<IBusOutboxNotification, BusOutboxNotification>();

        if (_registerOutboxDeliveryService)
        {
            _configurator.AddHostedService<BusOutboxDeliveryService>();
            _configurator.AddOptions<OutboxDeliveryServiceOptions>()
                .Configure(ConfigureDeliveryServiceOptions);
        }
    }

    void ConfigureDeliveryServiceOptions(OutboxDeliveryServiceOptions options)
    {
        options.QueryDelay = _outboxConfigurator.QueryDelay;
        options.QueryMessageLimit = _outboxConfigurator.QueryMessageLimit;
        options.QueryTimeout = _outboxConfigurator.QueryTimeout;
        options.MessageDeliveryLimit = MessageDeliveryLimit;
        options.MessageDeliveryTimeout = MessageDeliveryTimeout;
    }
}
