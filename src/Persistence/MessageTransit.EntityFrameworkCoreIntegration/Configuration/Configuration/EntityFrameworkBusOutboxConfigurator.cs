#nullable enable
namespace MessageTransit.Configuration;

using System;
using DependencyInjection;
using EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Middleware.Outbox;


public class EntityFrameworkBusOutboxConfigurator<TDbContext> : IEntityFrameworkBusOutboxConfigurator
    where TDbContext : DbContext
{
    readonly IBusRegistrationConfigurator _configurator;
    readonly EntityFrameworkOutboxConfigurator<TDbContext> _outboxConfigurator;
    bool _registerOutboxDeliveryService;

    public EntityFrameworkBusOutboxConfigurator(IBusRegistrationConfigurator configurator, EntityFrameworkOutboxConfigurator<TDbContext> outboxConfigurator)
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
    /// <exception cref="ConfigurationException">The bus outbox for <typeparamref name="TDbContext" /> is already configured for another bus,
    /// or a typed bus already uses another scoped context provider, such as the bus outbox of another store or a transactional bus</exception>
    public virtual void Configure(Action<IEntityFrameworkBusOutboxConfigurator>? configure)
    {
        configure?.Invoke(this);

        var busType = EntityFrameworkBusOutboxOwnership.GetBusType(_configurator);
        if (busType != typeof(IBus))
        {
            var registrar = (ITypedBusOutboxRegistrar)Activator.CreateInstance(typeof(EntityFrameworkTypedBusOutbox<,>)
                .MakeGenericType(busType, typeof(TDbContext)))!;

            registrar.Register(_configurator, _registerOutboxDeliveryService, ConfigureDeliveryServiceOptions);
            return;
        }

        EntityFrameworkBusOutboxOwnership.ThrowIfOwnedByAnotherBus<TDbContext>(_configurator, typeof(IBus));

        _configurator.ReplaceScoped<IScopedBusContextProvider<IBus>, EntityFrameworkScopedBusContextProvider<IBus, TDbContext>>();
        _configurator.AddSingleton<IBusOutboxNotification, BusOutboxNotification>();

        if (_registerOutboxDeliveryService)
        {
            _configurator.AddHostedService<BusOutboxDeliveryService<TDbContext>>();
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
