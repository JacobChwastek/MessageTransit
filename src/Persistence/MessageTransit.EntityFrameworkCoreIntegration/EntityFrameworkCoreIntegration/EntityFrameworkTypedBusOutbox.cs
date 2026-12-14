#nullable enable
namespace MessageTransit.EntityFrameworkCoreIntegration;

using System;
using System.Collections.Generic;
using DependencyInjection;
using Microsoft.EntityFrameworkCore;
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
/// Registers the bus outbox for a bus instance other than the default bus, so that the scoped capture provider, the delivery service,
/// the delivery options and the notification all belong to that bus and DbContext.
/// </summary>
sealed class EntityFrameworkTypedBusOutbox<TBus, TDbContext> : ITypedBusOutboxRegistrar
    where TBus : class, IBus
    where TDbContext : DbContext
{
    public static readonly string OptionsName = $"{typeof(TBus).AssemblyQualifiedName}:{typeof(TDbContext).AssemblyQualifiedName}";

    public void Register(IServiceCollection services, bool registerDeliveryService, Action<OutboxDeliveryServiceOptions> configureOptions)
    {
        EntityFrameworkBusOutboxOwnership.ThrowIfOwnedByAnotherBus<TDbContext>(services, typeof(TBus));
        EntityFrameworkBusOutboxOwnership.ThrowIfBusUsesAnotherProvider<TBus, TDbContext>(services);

        services.TryAddSingleton<EntityFrameworkTypedBusOutboxNotification<TBus, TDbContext>>();
        services.ReplaceScoped<IScopedBusContextProvider<TBus>, EntityFrameworkTypedBusScopedBusContextProvider<TBus, TDbContext>>();

        if (registerDeliveryService)
        {
            services.AddHostedService<BusOutboxDeliveryService<TBus, TDbContext>>();
            services.AddOptions<OutboxDeliveryServiceOptions>(OptionsName).Configure(configureOptions);
        }
    }
}


/// <summary>
/// The outbox notification shared by the scoped capture provider and the delivery service of one bus and DbContext.
/// </summary>
sealed class EntityFrameworkTypedBusOutboxNotification<TBus, TDbContext> : BusOutboxNotification
    where TBus : class, IBus
    where TDbContext : DbContext
{
    public EntityFrameworkTypedBusOutboxNotification(IOptionsMonitor<OutboxDeliveryServiceOptions> options)
        : base(Options.Create(options.Get(EntityFrameworkTypedBusOutbox<TBus, TDbContext>.OptionsName)))
    {
    }
}


/// <summary>
/// The scoped capture provider of the bus outbox for one bus and DbContext. It uses the notification of that bus and DbContext.
/// </summary>
sealed class EntityFrameworkTypedBusScopedBusContextProvider<TBus, TDbContext> : EntityFrameworkScopedBusContextProvider<TBus, TDbContext>
    where TBus : class, IBus
    where TDbContext : DbContext
{
    public EntityFrameworkTypedBusScopedBusContextProvider(TBus bus, TDbContext dbContext,
        EntityFrameworkTypedBusOutboxNotification<TBus, TDbContext> notification, Bind<TBus, IClientFactory> clientFactory,
        Bind<TBus, IScopedConsumeContextProvider> consumeContextProvider, IScopedConsumeContextProvider globalConsumeContextProvider, IServiceProvider provider)
        : base(bus, dbContext, notification, clientFactory, consumeContextProvider, globalConsumeContextProvider, provider)
    {
    }
}


static class EntityFrameworkBusOutboxOwnership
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
    /// Throws when the bus outbox of <typeparamref name="TDbContext" /> is already configured for a bus other than <paramref name="busType" />.
    /// The outbox tables do not record which bus saved a message, so two buses sharing one set of outbox tables would deliver each other's messages.
    /// The check compares DbContext types; it cannot see two DbContext types that map the same tables.
    /// </summary>
    public static void ThrowIfOwnedByAnotherBus<TDbContext>(IServiceCollection services, Type busType)
        where TDbContext : DbContext
    {
        foreach (var owner in GetOwners<TDbContext>(services))
        {
            if (owner == busType)
                continue;

            throw new ConfigurationException($"The bus outbox for {typeof(TDbContext).Name} is already configured for {Describe(owner)}, "
                + $"so it cannot also be configured for {Describe(busType)}. The outbox tables do not record which bus saved a message, "
                + "so each set of outbox tables can be used by the bus outbox of one bus only. "
                + $"Configure a separate DbContext type for {Describe(busType)} whose outbox entities map to their own tables "
                + "(another database, schema or table names).");
        }
    }

    /// <summary>
    /// Throws when the bus <typeparamref name="TBus" /> already uses a scoped context provider other than the default one or the bus outbox
    /// of <typeparamref name="TDbContext" />, such as the bus outbox of another store or a transactional bus. Replacing it would leave
    /// the other registration in place while the bus no longer uses it. Only providers registered before the bus outbox are detected.
    /// </summary>
    public static void ThrowIfBusUsesAnotherProvider<TBus, TDbContext>(IServiceCollection services)
        where TBus : class, IBus
        where TDbContext : DbContext
    {
        var descriptor = GetProviderDescriptor(services, typeof(IScopedBusContextProvider<TBus>));
        if (descriptor == null)
            return;

        var implementationType = descriptor.ImplementationType;
        if (implementationType == typeof(ScopedBusContextProvider<TBus>)
            || implementationType == typeof(EntityFrameworkTypedBusScopedBusContextProvider<TBus, TDbContext>))
            return;

        if (implementationType == typeof(EntityFrameworkScopedBusContextProvider<TBus, TDbContext>))
        {
            throw new ConfigurationException($"The bus {typeof(TBus).Name} already registers EntityFrameworkScopedBusContextProvider directly. "
                + $"Remove that registration: the bus outbox for {typeof(TDbContext).Name} registers the scoped context provider of the bus itself.");
        }

        var isBusOutbox = false;
        var description = implementationType == null
            ? "a scoped context provider registered with a factory or an instance"
            : DescribeProvider(implementationType, out isBusOutbox);

        throw new ConfigurationException($"The bus {typeof(TBus).Name} already sends and publishes in a scope through {description}, "
            + $"so the bus outbox for {typeof(TDbContext).Name} cannot also be configured for it. "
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

    static IEnumerable<Type> GetOwners<TDbContext>(IServiceCollection services)
        where TDbContext : DbContext
    {
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];
            if (descriptor.IsKeyedService)
                continue;

            var serviceType = descriptor.ServiceType;

            if (serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(IScopedBusContextProvider<>))
            {
                if (IsProviderFor<TDbContext>(descriptor.ImplementationType))
                    yield return serviceType.GetGenericArguments()[0];
            }
            else if (serviceType == typeof(IHostedService))
            {
                if (descriptor.ImplementationType == typeof(BusOutboxDeliveryService<TDbContext>))
                    yield return typeof(IBus);
            }
            else if (serviceType.IsGenericType && serviceType.GetGenericTypeDefinition() == typeof(EntityFrameworkTypedBusOutboxNotification<,>))
            {
                Type[] arguments = serviceType.GetGenericArguments();
                if (arguments[1] == typeof(TDbContext))
                    yield return arguments[0];
            }
        }
    }

    static bool IsProviderFor<TDbContext>(Type? implementationType)
        where TDbContext : DbContext
    {
        if (implementationType is not { IsGenericType: true })
            return false;

        var definition = implementationType.GetGenericTypeDefinition();

        return (definition == typeof(EntityFrameworkScopedBusContextProvider<,>) || definition == typeof(EntityFrameworkTypedBusScopedBusContextProvider<,>))
            && implementationType.GetGenericArguments()[1] == typeof(TDbContext);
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

        if (name is "MongoDbTypedBusScopedBusContextProvider" or "MongoDbScopedBusContextProvider")
            return "the MongoDB bus outbox";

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
