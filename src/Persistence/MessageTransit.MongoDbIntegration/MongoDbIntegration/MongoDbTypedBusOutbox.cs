#nullable enable
namespace MessageTransit.MongoDbIntegration;

using System;
using System.Collections.Generic;
using DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Middleware.Outbox;


interface ITypedBusOutboxRegistrar
{
    void Register(IServiceCollection services, bool registerDeliveryService, Action<OutboxDeliveryServiceOptions> configureOptions);
}


/// <summary>
/// Registers the MongoDB bus outbox for a bus instance other than the default bus, so that the scoped capture provider, the delivery service,
/// the delivery options and the notification all belong to that bus.
/// </summary>
sealed class MongoDbTypedBusOutbox<TBus> : ITypedBusOutboxRegistrar
    where TBus : class, IBus
{
    public static readonly string OptionsName = $"{typeof(TBus).AssemblyQualifiedName}:{typeof(MongoDbContext).AssemblyQualifiedName}";

    public void Register(IServiceCollection services, bool registerDeliveryService, Action<OutboxDeliveryServiceOptions> configureOptions)
    {
        MongoDbBusOutboxOwnership.ThrowIfOwnedByAnotherBus(services, typeof(TBus));
        MongoDbBusOutboxOwnership.ThrowIfBusUsesAnotherProvider<TBus>(services);

        services.TryAddSingleton<MongoDbTypedBusOutboxNotification<TBus>>();
        services.ReplaceScoped<IScopedBusContextProvider<TBus>, MongoDbTypedBusScopedBusContextProvider<TBus>>();

        if (registerDeliveryService)
        {
            services.AddHostedService<MongoDbBusOutboxDeliveryService<TBus>>();
            services.AddOptions<OutboxDeliveryServiceOptions>(OptionsName).Configure(configureOptions);
        }
    }
}


/// <summary>
/// The outbox notification shared by the scoped capture provider and the delivery service of one bus.
/// </summary>
sealed class MongoDbTypedBusOutboxNotification<TBus> : BusOutboxNotification
    where TBus : class, IBus
{
    public MongoDbTypedBusOutboxNotification(IOptionsMonitor<OutboxDeliveryServiceOptions> options)
        : base(Options.Create(options.Get(MongoDbTypedBusOutbox<TBus>.OptionsName)))
    {
    }
}


/// <summary>
/// The scoped capture provider of the MongoDB bus outbox for one bus. It uses the notification of that bus.
/// </summary>
sealed class MongoDbTypedBusScopedBusContextProvider<TBus> : MongoDbScopedBusContextProvider<TBus>
    where TBus : class, IBus
{
    public MongoDbTypedBusScopedBusContextProvider(TBus bus, MongoDbContext dbContext, MongoDbTypedBusOutboxNotification<TBus> notification,
        Bind<TBus, IClientFactory> clientFactory, Bind<TBus, IScopedConsumeContextProvider> consumeContextProvider,
        IScopedConsumeContextProvider globalConsumeContextProvider, IServiceProvider provider)
        : base(bus, dbContext, notification, clientFactory, consumeContextProvider, globalConsumeContextProvider, provider)
    {
    }
}


static class MongoDbBusOutboxOwnership
{
    /// <summary>
    /// Selects the bus that the bus outbox is being configured for, from the closed <see cref="IBusRegistrationConfigurator{TBus}" />
    /// interface the configurator implements. Configurators that do not implement it configure the default bus.
    /// </summary>
    public static Type GetBusType(IBusRegistrationConfigurator configurator)
    {
        Type? busType = null;

        foreach (var interfaceType in configurator.GetType().GetInterfaces())
        {
            if (!interfaceType.IsGenericType || interfaceType.GetGenericTypeDefinition() != typeof(IBusRegistrationConfigurator<>))
                continue;

            var candidate = interfaceType.GetGenericArguments()[0];
            if (busType != null && busType != candidate)
            {
                throw new ConfigurationException($"The bus outbox cannot select a bus: the configurator {configurator.GetType().Name} "
                    + $"is registered for both {busType.Name} and {candidate.Name}");
            }

            busType = candidate;
        }

        return busType ?? typeof(IBus);
    }

    /// <summary>
    /// Throws when the MongoDB bus outbox is already configured for a bus other than <paramref name="busType" />. Every bus in the container
    /// shares one MongoDB outbox store, and the outbox does not record which bus saved a message, so two buses would deliver each other's messages.
    /// </summary>
    public static void ThrowIfOwnedByAnotherBus(IServiceCollection services, Type busType)
    {
        foreach (var owner in GetOwners(services))
        {
            if (owner == busType)
                continue;

            throw new ConfigurationException($"The MongoDB bus outbox is already configured for {Describe(owner)}, "
                + $"so it cannot also be configured for {Describe(busType)}. The MongoDB outbox store is shared by every bus in the container, "
                + "so the MongoDB bus outbox can be used by one bus only.");
        }
    }

    /// <summary>
    /// Throws when the bus <typeparamref name="TBus" /> already uses a scoped context provider other than the default one or the MongoDB
    /// bus outbox, such as the bus outbox of another store or a transactional bus. Replacing it would leave the other registration in
    /// place while the bus no longer uses it. Only providers registered before the bus outbox are detected.
    /// </summary>
    public static void ThrowIfBusUsesAnotherProvider<TBus>(IServiceCollection services)
        where TBus : class, IBus
    {
        var descriptor = GetProviderDescriptor(services, typeof(IScopedBusContextProvider<TBus>));
        if (descriptor == null)
            return;

        var implementationType = descriptor.ImplementationType;
        if (implementationType == typeof(ScopedBusContextProvider<TBus>) || implementationType == typeof(MongoDbTypedBusScopedBusContextProvider<TBus>))
            return;

        if (implementationType == typeof(MongoDbScopedBusContextProvider<TBus>))
        {
            throw new ConfigurationException($"The bus {typeof(TBus).Name} already registers MongoDbScopedBusContextProvider directly. "
                + "Remove that registration: the MongoDB bus outbox registers the scoped context provider of the bus itself.");
        }

        var isBusOutbox = false;
        var description = implementationType == null
            ? "a scoped context provider registered with a factory or an instance"
            : DescribeProvider(implementationType, out isBusOutbox);

        throw new ConfigurationException($"The bus {typeof(TBus).Name} already sends and publishes in a scope through {description}, "
            + "so the MongoDB bus outbox cannot also be configured for it. "
            + (isBusOutbox
                ? "A bus can use the bus outbox of one store only."
                : "A bus has one scoped context provider, so remove the other registration or the bus outbox."));
    }

    static ServiceDescriptor? GetProviderDescriptor(IServiceCollection services, Type providerType)
    {
        ServiceDescriptor? current = null;
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];
            if (!descriptor.IsKeyedService && descriptor.ServiceType == providerType)
                current = descriptor;
        }

        return current;
    }

    static IEnumerable<Type> GetOwners(IServiceCollection services)
    {
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];
            if (descriptor.IsKeyedService)
                continue;

            var serviceType = descriptor.ServiceType;

            if (serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(IScopedBusContextProvider<>))
            {
                var definition = descriptor.ImplementationType is { IsGenericType: true } implementationType
                    ? implementationType.GetGenericTypeDefinition()
                    : null;

                if (definition == typeof(MongoDbScopedBusContextProvider<>) || definition == typeof(MongoDbTypedBusScopedBusContextProvider<>))
                    yield return serviceType.GetGenericArguments()[0];
            }
            else if (serviceType == typeof(IHostedService))
            {
                if (descriptor.ImplementationType == typeof(BusOutboxDeliveryService))
                    yield return typeof(IBus);
            }
            else if (serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(MongoDbTypedBusOutboxNotification<>))
                yield return serviceType.GetGenericArguments()[0];
        }
    }

    static string DescribeProvider(Type providerType, out bool isBusOutbox)
    {
        var name = providerType.Name;
        var arity = name.IndexOf('`');
        if (arity > 0)
            name = name.Substring(0, arity);

        Type[] arguments = providerType.IsGenericType ? providerType.GetGenericArguments() : Type.EmptyTypes;

        isBusOutbox = true;

        if (name is "EntityFrameworkTypedBusScopedBusContextProvider" or "EntityFrameworkScopedBusContextProvider" && arguments.Length == 2)
            return $"the Entity Framework Core bus outbox for {arguments[1].Name}";

        isBusOutbox = false;

        return name == "TransactionalScopedBusContextProvider"
            ? "a transactional bus (AddTransactionalBus or AddTransactionalEnlistmentBus)"
            : name;
    }

    static string Describe(Type busType)
    {
        return busType == typeof(IBus)
            ? "the default bus (IBus)"
            : $"the bus {busType.Name}";
    }
}
