namespace MessageTransit.MongoDbIntegration;

using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transports;


/// <summary>
/// Delivers the MongoDB bus outbox messages through the bus instance <typeparamref name="TBus" />.
/// It is registered when the bus outbox is configured inside <c>AddMessageTransit&lt;TBus&gt;</c>.
/// </summary>
/// <typeparam name="TBus">The bus instance type that owns the outbox</typeparam>
public class MongoDbBusOutboxDeliveryService<TBus> : BusOutboxDeliveryService
    where TBus : class, IBus
{
    public MongoDbBusOutboxDeliveryService(IBusInstance<TBus> busInstance, IOptionsMonitor<OutboxDeliveryServiceOptions> options,
        ILogger<BusOutboxDeliveryService> logger, IServiceProvider provider)
        : base(busInstance.BusControl, Options.Create(options.Get(MongoDbTypedBusOutbox<TBus>.OptionsName)),
            provider.GetRequiredService<MongoDbTypedBusOutboxNotification<TBus>>(), logger, provider)
    {
    }
}
