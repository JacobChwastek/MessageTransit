namespace MessageTransit.MongoDbIntegration.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Middleware.Outbox;
using MongoDB.Driver;
using NUnit.Framework;
using Outbox;
using TestFramework.Messages;
using Testing;
using Transports;


[TestFixture]
public class Configuring_the_bus_outbox_for_a_typed_bus
{
    [Test]
    public async Task Should_validate_a_typed_only_host()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices();

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        await using var scope = provider.CreateAsyncScope();

        var contextProvider = scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstOutboxBus>>();

        Assert.Multiple(() =>
        {
            Assert.That(contextProvider, Is.InstanceOf<MongoDbScopedBusContextProvider<IFirstOutboxBus>>());
            Assert.That(contextProvider.GetType(), Is.Not.EqualTo(typeof(MongoDbScopedBusContextProvider<IFirstOutboxBus>)),
                "The typed bus uses the provider subclass that takes the notification of that bus");
            Assert.That(contextProvider.Context, Is.InstanceOf<MongoDbScopedBusContext<IFirstOutboxBus>>());
        });
    }

    [Test]
    public async Task Should_register_the_delivery_service_for_the_typed_bus()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices();

        Assert.Multiple(() =>
        {
            Assert.That(services.Count(x => x.ServiceType == typeof(IHostedService)
                && x.ImplementationType == typeof(MongoDbBusOutboxDeliveryService<IFirstOutboxBus>)), Is.EqualTo(1));
            Assert.That(services.Any(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType == typeof(BusOutboxDeliveryService)), Is.False);
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        IHostedService[] hostedServices = provider.GetServices<IHostedService>().ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(hostedServices.OfType<MongoDbBusOutboxDeliveryService<IFirstOutboxBus>>().Count(), Is.EqualTo(1));
            Assert.That(hostedServices.Count(x => x.GetType() == typeof(BusOutboxDeliveryService)), Is.Zero);
        });
    }

    [Test]
    public async Task Should_not_register_any_default_bus_service()
    {
        var withoutBusOutbox = TypedBusOutbox.CreateTypedOnlyServices(useBusOutbox: false);
        var withBusOutbox = TypedBusOutbox.CreateTypedOnlyServices();

        List<ServiceDescriptor> added = TypedBusOutbox.Except(withBusOutbox, withoutBusOutbox);
        List<ServiceDescriptor> removed = TypedBusOutbox.Except(withoutBusOutbox, withBusOutbox);

        Assert.Multiple(() =>
        {
            Assert.That(added, Is.Not.Empty);
            Assert.That(added.Where(x => TypedBusOutbox.ReferencesDefaultBus(x.ServiceType)).Select(x => x.ServiceType), Is.Empty);
            Assert.That(added.Where(x => x.ImplementationType != null && TypedBusOutbox.ReferencesDefaultBus(x.ImplementationType))
                .Select(x => x.ImplementationType), Is.Empty);

            Assert.That(removed.Select(x => x.ServiceType), Is.EqualTo(new[] { typeof(IScopedBusContextProvider<IFirstOutboxBus>) }));

            Assert.That(withBusOutbox.Any(x => x.ServiceType == typeof(IBus)), Is.False);
            Assert.That(withBusOutbox.Any(x => x.ServiceType == typeof(IBusControl)), Is.False);
            Assert.That(withBusOutbox.Any(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)), Is.False);
            Assert.That(withBusOutbox.Any(x => x.ServiceType == typeof(IBusOutboxNotification)), Is.False);
        });

        IEnumerable<ConfigureNamedOptions<OutboxDeliveryServiceOptions>> deliveryOptions = added
            .Where(x => x.ServiceType == typeof(IConfigureOptions<OutboxDeliveryServiceOptions>))
            .Select(x => x.ImplementationInstance)
            .Cast<ConfigureNamedOptions<OutboxDeliveryServiceOptions>>();

        Assert.That(deliveryOptions.Select(x => x.Name), Is.EqualTo(new[] { TypedBusOutbox.OptionsName<IFirstOutboxBus>() }));

        await using var provider = withBusOutbox.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetService<IScopedBusContextProvider<IBus>>(), Is.Null);
            Assert.That(provider.GetService<IBusOutboxNotification>(), Is.Null);
            Assert.That(provider.GetService<IBus>(), Is.Null);
        });
    }

    [Test]
    public async Task Should_share_one_notification_for_the_typed_bus()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices();

        ServiceDescriptor[] notifications = services
            .Where(x => typeof(BusOutboxNotification).IsAssignableFrom(x.ServiceType))
            .ToArray();

        Assert.That(notifications, Has.Length.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(notifications[0].Lifetime, Is.EqualTo(ServiceLifetime.Singleton));
            Assert.That(notifications[0].ServiceType.GetGenericArguments(), Is.EqualTo(new[] { typeof(IFirstOutboxBus) }));
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        var first = provider.GetRequiredService(notifications[0].ServiceType);
        var second = provider.GetRequiredService(notifications[0].ServiceType);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.InstanceOf<BusOutboxNotification>());
            Assert.That(second, Is.SameAs(first));
        });
    }

    [Test]
    public async Task Should_configure_the_named_delivery_options()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices(o =>
        {
            o.QueryDelay = TimeSpan.FromSeconds(3);
            o.QueryMessageLimit = 17;
            o.QueryTimeout = TimeSpan.FromSeconds(19);
        }, bo =>
        {
            bo.MessageDeliveryLimit = 7;
            bo.MessageDeliveryTimeout = TimeSpan.FromSeconds(4);
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        var monitor = provider.GetRequiredService<IOptionsMonitor<OutboxDeliveryServiceOptions>>();

        var named = monitor.Get(TypedBusOutbox.OptionsName<IFirstOutboxBus>());
        var unnamed = monitor.Get(Options.DefaultName);
        var defaults = new OutboxDeliveryServiceOptions();

        Assert.Multiple(() =>
        {
            Assert.That(named.QueryDelay, Is.EqualTo(TimeSpan.FromSeconds(3)));
            Assert.That(named.QueryMessageLimit, Is.EqualTo(17));
            Assert.That(named.QueryTimeout, Is.EqualTo(TimeSpan.FromSeconds(19)));
            Assert.That(named.MessageDeliveryLimit, Is.EqualTo(7));
            Assert.That(named.MessageDeliveryTimeout, Is.EqualTo(TimeSpan.FromSeconds(4)));

            Assert.That(unnamed.QueryDelay, Is.EqualTo(defaults.QueryDelay), "The default bus options are not configured by the typed bus");
            Assert.That(unnamed.QueryMessageLimit, Is.EqualTo(defaults.QueryMessageLimit));
            Assert.That(unnamed.QueryTimeout, Is.EqualTo(defaults.QueryTimeout));
            Assert.That(unnamed.MessageDeliveryLimit, Is.EqualTo(defaults.MessageDeliveryLimit));
            Assert.That(unnamed.MessageDeliveryTimeout, Is.EqualTo(defaults.MessageDeliveryTimeout));
        });
    }

    [Test]
    public async Task Should_not_register_the_delivery_service_when_disabled()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices(configureBusOutbox: bo => bo.DisableDeliveryService());

        Assert.Multiple(() =>
        {
            var providerType = services.Single(x => x.ServiceType == typeof(IScopedBusContextProvider<IFirstOutboxBus>)).ImplementationType;
            Assert.That(typeof(MongoDbScopedBusContextProvider<IFirstOutboxBus>).IsAssignableFrom(providerType), Is.True);
            Assert.That(providerType, Is.Not.EqualTo(typeof(MongoDbScopedBusContextProvider<IFirstOutboxBus>)));
            Assert.That(services.Any(x => x.ServiceType == typeof(IHostedService)
                && x.ImplementationType == typeof(MongoDbBusOutboxDeliveryService<IFirstOutboxBus>)), Is.False);
            Assert.That(services.Any(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType == typeof(BusOutboxDeliveryService)), Is.False);
            Assert.That(services.Any(x => x.ServiceType == typeof(IConfigureOptions<OutboxDeliveryServiceOptions>)), Is.False);
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstOutboxBus>>().Context,
                Is.InstanceOf<MongoDbScopedBusContext<IFirstOutboxBus>>());
            Assert.That(provider.GetServices<IHostedService>().OfType<BusOutboxDeliveryService>(), Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Should_keep_the_default_bus_provider_when_only_the_typed_bus_uses_the_bus_outbox(bool typedBusFirst)
    {
        var services = new ServiceCollection()
            .AddBusOutboxServices()
            .AddMessageTransitTextWriterLogger()
            .AddSingleton<OutboxConsumptions>();

        if (typedBusFirst)
        {
            TypedBusOutbox.AddFirstBus(services);
            services.AddMessageTransit(x => x.UsingInMemory());
        }
        else
        {
            services.AddMessageTransit(x => x.UsingInMemory());
            TypedBusOutbox.AddFirstBus(services);
        }

        Assert.Multiple(() =>
        {
            Assert.That(services.Single(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)).ImplementationType,
                Is.EqualTo(typeof(ScopedBusContextProvider<IBus>)));
            Assert.That(services.Any(x => x.ServiceType == typeof(IBusOutboxNotification)), Is.False);
            Assert.That(services.Any(x => x.ServiceType == typeof(IHostedService) && x.ImplementationType == typeof(BusOutboxDeliveryService)), Is.False);
            Assert.That(services.Count(x => x.ServiceType == typeof(IHostedService)
                && x.ImplementationType == typeof(MongoDbBusOutboxDeliveryService<IFirstOutboxBus>)), Is.EqualTo(1));
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        await using var scope = provider.CreateAsyncScope();

        var defaultProvider = scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBus>>();
        var typedProvider = scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstOutboxBus>>();

        Assert.Multiple(() =>
        {
            Assert.That(defaultProvider, Is.Not.InstanceOf<MongoDbScopedBusContextProvider<IBus>>());
            Assert.That(defaultProvider.Context, Is.Not.InstanceOf<MongoDbScopedBusContext<IBus>>());
            Assert.That(typedProvider, Is.InstanceOf<MongoDbScopedBusContextProvider<IFirstOutboxBus>>());
            Assert.That(typedProvider.Context, Is.InstanceOf<MongoDbScopedBusContext<IFirstOutboxBus>>());
        });
    }

    [Test]
    public void Should_fail_when_a_second_typed_bus_uses_the_bus_outbox()
    {
        var services = new ServiceCollection();

        TypedBusOutbox.AddFirstBus(services);

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit<ISecondOutboxBus>(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/second-outbox-bus")));
        }));

        Assert.That(exception.Message, Does.Contain(nameof(IFirstOutboxBus)).And.Contain(nameof(ISecondOutboxBus)));
    }

    [Test]
    public void Should_fail_when_a_second_typed_bus_instance_uses_the_bus_outbox()
    {
        var services = new ServiceCollection();

        TypedBusOutbox.AddFirstBus(services);

        var exception = Assert.Throws<ConfigurationException>(() => services.AddMessageTransit<ISecondOutboxBus, SecondOutboxBusInstance>(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/second-outbox-bus")));
        }));

        Assert.That(exception.Message, Does.Contain(nameof(IFirstOutboxBus)).And.Contain(nameof(ISecondOutboxBus)));
    }

    [Test]
    public void Should_fail_when_the_default_bus_already_uses_the_bus_outbox()
    {
        var services = new ServiceCollection();

        services.AddMessageTransit(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory();
        });

        var exception = TypedBusOutbox.CatchConfigurationException(() => TypedBusOutbox.AddFirstBus(services));

        Assert.That(exception.Message, Does.Contain("default bus").And.Contain(nameof(IBus)).And.Contain(nameof(IFirstOutboxBus)));
    }

    [Test]
    public void Should_fail_when_the_default_bus_uses_the_bus_outbox_a_typed_bus_captures_into_directly()
    {
        var services = new ServiceCollection();

        services.AddMessageTransit<IFirstOutboxBus>(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x, useBusOutbox: false);
            x.AddScoped<IScopedBusContextProvider<IFirstOutboxBus>, MongoDbScopedBusContextProvider<IFirstOutboxBus>>();
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/first-outbox-bus")));
        });

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory();
        }));

        Assert.That(exception.Message, Does.Contain("default bus").And.Contain(nameof(IFirstOutboxBus)));
    }

    [Test]
    public void Should_fail_when_the_typed_bus_has_a_scoped_context_provider_factory()
    {
        var services = new ServiceCollection();

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit<IFirstOutboxBus>(x =>
        {
            x.AddScoped<IScopedBusContextProvider<IFirstOutboxBus>>(_ => throw new InvalidOperationException("The factory is not resolved"));

            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/first-outbox-bus")));
        }));

        Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstOutboxBus)} already sends and publishes in a scope")
            .And.Contain("a scoped context provider registered with a factory or an instance")
            .And.Contain("A bus has one scoped context provider"));
    }

    [Test]
    public void Should_fail_when_the_default_bus_uses_the_bus_outbox_after_a_typed_bus()
    {
        var services = new ServiceCollection();

        TypedBusOutbox.AddFirstBus(services);

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory();
        }));

        Assert.That(exception.Message, Does.Contain("default bus").And.Contain(nameof(IBus)).And.Contain(nameof(IFirstOutboxBus)));
    }

    [Test]
    public void Should_fail_when_the_typed_bus_uses_the_bus_outbox_of_another_integration()
    {
        var services = new ServiceCollection();

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit<IFirstOutboxBus>(x =>
        {
            x.AddScoped<IScopedBusContextProvider<IFirstOutboxBus>, EntityFrameworkTypedBusScopedBusContextProvider<IFirstOutboxBus, OrdersStore>>();

            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/first-outbox-bus")));
        }));

        Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstOutboxBus)} already sends and publishes in a scope")
            .And.Contain($"through the Entity Framework Core bus outbox for {nameof(OrdersStore)}")
            .And.Contain("so the MongoDB bus outbox cannot also be configured for it")
            .And.Contain("A bus can use the bus outbox of one store only."));
    }

    [Test]
    public void Should_register_the_capture_provider_under_the_name_other_integrations_recognize()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices();

        Assert.That(services.Single(x => x.ServiceType == typeof(IScopedBusContextProvider<IFirstOutboxBus>)).ImplementationType?.Name,
            Is.EqualTo("MongoDbTypedBusScopedBusContextProvider`1"), "The EF Core integration recognizes the MongoDB bus outbox by this type name");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Should_fail_when_the_typed_bus_is_a_transactional_bus(bool enlistment)
    {
        var services = new ServiceCollection();

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit<IFirstOutboxBus>(x =>
        {
            if (enlistment)
                x.AddTransactionalEnlistmentBus<IFirstOutboxBus>();
            else
                x.AddTransactionalBus<IFirstOutboxBus>();

            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/first-outbox-bus")));
        }));

        Assert.That(exception.Message, Does.Contain($"The bus {nameof(IFirstOutboxBus)} ")
            .And.Contain("a transactional bus")
            .And.Contain("MongoDB bus outbox")
            .And.Contain("one scoped context provider"));
    }

    [Test]
    public void Should_fail_when_the_typed_bus_registers_its_scoped_context_provider_directly()
    {
        var services = new ServiceCollection();

        var exception = TypedBusOutbox.CatchConfigurationException(() => services.AddMessageTransit<IFirstOutboxBus>(x =>
        {
            x.AddScoped<IScopedBusContextProvider<IFirstOutboxBus>, MongoDbScopedBusContextProvider<IFirstOutboxBus>>();

            TypedBusOutbox.AddMongoDbBusOutbox(x);
            x.UsingInMemory((context, cfg) => cfg.Host(new Uri("loopback://localhost/first-outbox-bus")));
        }));

        Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstOutboxBus)} already registers MongoDbScopedBusContextProvider directly.")
            .And.Contain("the MongoDB bus outbox registers the scoped context provider of the bus itself"));
    }

    [Test]
    public async Task Should_accept_the_bus_outbox_configured_twice_for_the_typed_bus()
    {
        var services = TypedBusOutbox.CreateTypedOnlyServices(o => o.UseBusOutbox());

        ServiceDescriptor[] contextProviders = services
            .Where(x => !x.IsKeyedService && x.ServiceType == typeof(IScopedBusContextProvider<IFirstOutboxBus>))
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(services.Count(x => x.ServiceType == typeof(IHostedService)
                && x.ImplementationType == typeof(MongoDbBusOutboxDeliveryService<IFirstOutboxBus>)), Is.EqualTo(1));
            Assert.That(contextProviders, Has.Length.EqualTo(1));
            Assert.That(typeof(MongoDbScopedBusContextProvider<IFirstOutboxBus>).IsAssignableFrom(contextProviders[0].ImplementationType), Is.True);
            Assert.That(services.Count(x => typeof(BusOutboxNotification).IsAssignableFrom(x.ServiceType)), Is.EqualTo(1));
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetServices<IHostedService>().OfType<MongoDbBusOutboxDeliveryService<IFirstOutboxBus>>().Count(), Is.EqualTo(1));
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstOutboxBus>>(),
                Is.InstanceOf<MongoDbScopedBusContextProvider<IFirstOutboxBus>>());
        });
    }
}


[TestFixture]
public class Configuring_the_bus_outbox_for_the_default_bus
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Should_replace_only_the_default_bus_context_provider(bool disableDeliveryService)
    {
        Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = disableDeliveryService ? bo => bo.DisableDeliveryService() : null;

        var withoutBusOutbox = TypedBusOutbox.CreateDefaultOnlyServices(useBusOutbox: false);
        var withBusOutbox = TypedBusOutbox.CreateDefaultOnlyServices(configureBusOutbox);

        List<ServiceDescriptor> added = TypedBusOutbox.Except(withBusOutbox, withoutBusOutbox);
        List<ServiceDescriptor> removed = TypedBusOutbox.Except(withoutBusOutbox, withBusOutbox);

        var expectedAdded = new List<(Type, ServiceLifetime, Type)>
        {
            (typeof(IScopedBusContextProvider<IBus>), ServiceLifetime.Scoped, typeof(MongoDbScopedBusContextProvider<IBus>)),
            (typeof(IBusOutboxNotification), ServiceLifetime.Singleton, typeof(BusOutboxNotification))
        };

        if (!disableDeliveryService)
        {
            expectedAdded.Add((typeof(IHostedService), ServiceLifetime.Singleton, typeof(BusOutboxDeliveryService)));
            expectedAdded.Add((typeof(IConfigureOptions<OutboxDeliveryServiceOptions>), ServiceLifetime.Singleton,
                typeof(ConfigureNamedOptions<OutboxDeliveryServiceOptions>)));
        }

        IEnumerable<string> deliveryOptionNames = added
            .Where(x => x.ServiceType == typeof(IConfigureOptions<OutboxDeliveryServiceOptions>))
            .Select(x => x.ImplementationInstance)
            .Cast<ConfigureNamedOptions<OutboxDeliveryServiceOptions>>()
            .Select(x => x.Name);

        Assert.Multiple(() =>
        {
            Assert.That(added.Concat(removed).Where(x => x.IsKeyedService), Is.Empty);

            Assert.That(added.Select(TypedBusOutbox.Registration), Is.EquivalentTo(expectedAdded));
            Assert.That(removed.Select(TypedBusOutbox.Registration), Is.EqualTo(new[]
            {
                (typeof(IScopedBusContextProvider<IBus>), ServiceLifetime.Scoped, typeof(ScopedBusContextProvider<IBus>))
            }));

            Assert.That(deliveryOptionNames, Is.EqualTo(disableDeliveryService ? Array.Empty<string>() : new[] { Options.DefaultName }),
                "The default bus configures the unnamed delivery options");
        });

        await using var provider = withBusOutbox.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        await using var scope = provider.CreateAsyncScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBus>>(),
            Is.TypeOf<MongoDbScopedBusContextProvider<IBus>>());
    }
}


[TestFixture]
public class Using_the_bus_outbox_on_a_typed_bus
{
    [Test]
    public async Task Should_deliver_through_the_typed_bus_after_commit()
    {
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost();

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var messageId = NewId.NextGuid();
            var sentId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

                await publishEndpoint.Publish(new PingMessage(messageId));

                var sendEndpointProvider = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, ISendEndpointProvider>>().Value;

                var sendEndpoint = await sendEndpointProvider.GetSendEndpoint(TypedBusOutbox.FirstBusPingAddress);

                await sendEndpoint.Send(new PingMessage(sentId));

                Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.NegativeWait), Is.Null, "Delivered before the transaction was committed");
                Assert.That(consumptions.ConsumersOf(sentId), Is.Empty, "Sent before the transaction was committed");

                await dbContext.CommitTransaction(CancellationToken.None);
            }

            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
            Assert.That(await consumptions.WaitFor(sentId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)),
                "The message sent through the typed bus was not delivered after the commit");

            Assert.Multiple(() =>
            {
                Assert.That(consumptions.ConsumersOf(messageId), Is.EqualTo(new[] { typeof(FirstBusPingConsumer) }));
                Assert.That(consumptions.ConsumersOf(sentId), Is.EqualTo(new[] { typeof(FirstBusPingConsumer) }));
            });
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_deliver_through_a_typed_bus_registered_with_its_own_bus_instance()
    {
        var services = TypedBusOutbox.CreateHostServices();

        services.AddMessageTransit<IFirstOutboxBus, FirstOutboxBusInstance>(x => TypedBusOutbox.ConfigureFirstBus(x));

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        Assert.That(provider.GetRequiredService<IFirstOutboxBus>(), Is.TypeOf<FirstOutboxBusInstance>());

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var messageId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

                await publishEndpoint.Publish(new PingMessage(messageId));

                Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.NegativeWait), Is.Null, "Delivered before the transaction was committed");

                await dbContext.CommitTransaction(CancellationToken.None);
            }

            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_not_deliver_when_the_transaction_is_aborted()
    {
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost();

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var abortedId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

                await publishEndpoint.Publish(new PingMessage(abortedId));

                await dbContext.AbortTransaction(CancellationToken.None);
            }

            Assert.That(await TypedBusOutbox.CountOutboxMessages(provider), Is.Zero);

            // three query delays of the typed bus pass without the aborted message
            Assert.That(await consumptions.WaitFor(abortedId, TimeSpan.FromSeconds(3)), Is.Null);

            // the delivery service is still running, so the negative assertion above is meaningful
            var committedId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

                await publishEndpoint.Publish(new PingMessage(committedId));

                await dbContext.CommitTransaction(CancellationToken.None);
            }

            Assert.That(await consumptions.WaitFor(committedId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));
            Assert.That(consumptions.ConsumersOf(abortedId), Is.Empty);
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_wake_the_typed_delivery_service_when_the_scope_is_disposed()
    {
        IServiceCollection services = null;

        await using var provider = TypedBusOutbox.BuildTypedOnlyHost(o => o.QueryDelay = TypedBusOutbox.WakeQueryDelay,
            configureServices: x => services = x);

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();
        var notification = TypedBusOutbox.TypedNotification<IFirstOutboxBus>(services, provider);

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var worker = hostedServices.OfType<MongoDbBusOutboxDeliveryService<IFirstOutboxBus>>().Single();

            Assert.That(TypedBusOutbox.NotificationOf(worker), Is.SameAs(notification), "The typed delivery service waits on the typed notification");

            var messageId = NewId.NextGuid();
            Task wait;

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

                await publishEndpoint.Publish(new PingMessage(messageId));

                wait = notification.WaitForDelivery(CancellationToken.None);

                Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.NegativeWait), Is.Null);
                Assert.That(wait.IsCompleted, Is.False, "The typed notification was signalled before the transaction was committed");

                await dbContext.CommitTransaction(CancellationToken.None);
            }

            Assert.That(await Task.WhenAny(wait, Task.Delay(TypedBusOutbox.WakeTimeout)), Is.SameAs(wait),
                "Committing and disposing the scope of the typed bus did not signal the typed notification");

            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.WakeQueryDelay + TypedBusOutbox.PositiveWait),
                Is.EqualTo(typeof(FirstBusPingConsumer)));
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_use_the_typed_bus_query_delay()
    {
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost(configureServices: services =>
            services.AddOptions<OutboxDeliveryServiceOptions>().Configure(options => options.QueryDelay = TimeSpan.FromMinutes(5)));

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var messageId = NewId.NextGuid();

            await using var scope = provider.CreateAsyncScope();

            var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

            await dbContext.BeginTransaction(CancellationToken.None);

            var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

            await publishEndpoint.Publish(new PingMessage(messageId));

            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.NegativeWait), Is.Null);

            await dbContext.CommitTransaction(CancellationToken.None);

            // the scope stays open, so only the next query finds the message: one second for the typed bus, five minutes for the default name
            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)),
                "The typed delivery service did not query with the QueryDelay of the typed bus");
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_commit_a_delivered_outbox_when_the_delivery_service_is_stopped_before_the_commit()
    {
        var interceptor = new CommitInterceptor();

        await using var provider = TypedBusOutbox.BuildTypedOnlyHost(configureServices: services => services.AddScoped<MongoDbContext>(scopeProvider =>
            new InterceptedMongoDbContext(ActivatorUtilities.CreateInstance<TransactionMongoDbContext>(scopeProvider), interceptor)));

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var worker = hostedServices.OfType<MongoDbBusOutboxDeliveryService<IFirstOutboxBus>>().Single();

            var stopping = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);

            // the first commit is the one of the scope below, the second is the delivery service committing the outbox it delivered
            interceptor.BeforeCommit(2, () => stopping.TrySetResult(worker.StopAsync(CancellationToken.None)));

            var messageId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                await scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value.Publish(new PingMessage(messageId));

                await dbContext.CommitTransaction(CancellationToken.None);
            }

            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));

            var stopped = await stopping.Task.WaitAsync(TypedBusOutbox.PositiveWait);
            await stopped.WaitAsync(TypedBusOutbox.PositiveWait);

            Assert.That(await TypedBusOutbox.CountDeliveredOutboxes(provider), Is.EqualTo(1),
                "The delivery service did not commit the outbox it had delivered when it was stopped");
            Assert.That(await TypedBusOutbox.CountOutboxMessages(provider), Is.Zero, "The delivery service did not remove the message it had delivered");

            // a transaction left open by the delivery service would block this write until the server expires the transaction
            await TypedBusOutbox.ClearOutbox(provider).WaitAsync(TypedBusOutbox.PositiveWait);
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_keep_messages_in_the_outbox_when_the_delivery_service_is_disabled()
    {
        await using var provider = TypedBusOutbox.BuildTypedOnlyHost(configureBusOutbox: bo => bo.DisableDeliveryService());

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            Assert.That(hostedServices.OfType<BusOutboxDeliveryService>(), Is.Empty);

            var messageId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(CancellationToken.None);

                var publishEndpoint = scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value;

                await publishEndpoint.Publish(new PingMessage(messageId));

                await dbContext.CommitTransaction(CancellationToken.None);
            }

            Assert.That(await TypedBusOutbox.CountOutboxMessages(provider), Is.EqualTo(1));
            Assert.That(await consumptions.WaitFor(messageId, TypedBusOutbox.NegativeWait), Is.Null);
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }
}


[TestFixture]
public class Using_the_bus_outbox_on_a_typed_bus_beside_the_default_bus
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Should_capture_only_the_typed_bus_messages(bool typedBusFirst)
    {
        var services = new ServiceCollection()
            .AddBusOutboxServices()
            .AddSingleton<OutboxConsumptions>();

        if (typedBusFirst)
        {
            TypedBusOutbox.AddFirstBus(services);
            services.AddMessageTransitTestHarness(x => x.AddConsumer<DefaultBusPingConsumer>());
        }
        else
        {
            services.AddMessageTransitTestHarness(x => x.AddConsumer<DefaultBusPingConsumer>());
            TypedBusOutbox.AddFirstBus(services);
        }

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        var harness = provider.GetTestHarness();

        await TypedBusOutbox.ClearOutbox(provider);

        await harness.Start();
        try
        {
            var defaultBusId = NewId.NextGuid();
            var typedBusId = NewId.NextGuid();

            await using (var scope = provider.CreateAsyncScope())
            {
                Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBus>>(),
                    Is.Not.InstanceOf<MongoDbScopedBusContextProvider<IBus>>());

                var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

                await dbContext.BeginTransaction(harness.CancellationToken);

                await scope.ServiceProvider.GetRequiredService<IPublishEndpoint>().Publish(new PingMessage(defaultBusId), harness.CancellationToken);

                await scope.ServiceProvider.GetRequiredService<Bind<IFirstOutboxBus, IPublishEndpoint>>().Value
                    .Publish(new PingMessage(typedBusId), harness.CancellationToken);

                Assert.That(await consumptions.WaitFor(defaultBusId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(DefaultBusPingConsumer)),
                    "The default bus does not use the bus outbox, so it delivers before the commit");

                Assert.That(await consumptions.WaitFor(typedBusId, TypedBusOutbox.NegativeWait), Is.Null,
                    "The typed bus delivered before the transaction was committed");

                await dbContext.CommitTransaction(harness.CancellationToken);
            }

            Assert.That(await consumptions.WaitFor(typedBusId, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));

            Assert.Multiple(() =>
            {
                Assert.That(consumptions.ConsumersOf(defaultBusId), Is.EqualTo(new[] { typeof(DefaultBusPingConsumer) }));
                Assert.That(consumptions.ConsumersOf(typedBusId), Is.EqualTo(new[] { typeof(FirstBusPingConsumer) }));
            });
        }
        finally
        {
            await harness.Stop();
        }
    }
}


[TestFixture]
public class Publishing_through_a_typed_bus_in_a_consumer
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Should_publish_through_the_consume_context_in_a_consumer_of_the_typed_bus(bool endpointOutbox)
    {
        var services = TypedBusOutbox.CreateHostServices();

        services.AddMessageTransit<IFirstOutboxBus>(x =>
        {
            TypedBusOutbox.AddMongoDbBusOutbox(x);

            x.AddConsumer<FirstBusPingConsumer>();
            x.AddConsumer<RelayThroughFirstBusConsumer>();

            x.UsingInMemory((context, cfg) =>
            {
                cfg.Host(TypedBusOutbox.FirstBusHostAddress);

                cfg.ReceiveEndpoint(TypedBusOutbox.PingQueueName, e => e.ConfigureConsumer<FirstBusPingConsumer>(context));
                cfg.ReceiveEndpoint(TypedBusOutbox.RelayQueueName, e =>
                {
                    if (endpointOutbox)
                        e.UseMongoDbOutbox(context);

                    e.ConfigureConsumer<RelayThroughFirstBusConsumer>(context);
                });
            });
        });

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var id = NewId.NextGuid();

            await provider.GetRequiredService<IFirstOutboxBus>().Publish(new OutboxRelayTrigger { Id = id });

            var relay = await provider.GetRequiredService<OutboxRelays>().Relayed(id, TypedBusOutbox.PositiveWait);

            Assert.Multiple(() =>
            {
                Assert.That(relay.ScopedContextType, Is.EqualTo(typeof(ConsumeContextScopedBusContext)),
                    "A consumer of the typed bus publishes through its consume context, not through the bus outbox");
                Assert.That(relay.StoredOutboxMessages, Is.EqualTo(endpointOutbox ? 1 : 0),
                    "Only the outbox of the receive endpoint stores the message in the transaction of the consumer");
                Assert.That(relay.DeliveredBeforeCompletion, Is.EqualTo(!endpointOutbox),
                    "The outbox of the receive endpoint holds the message until the consumer completes; without it the message is sent at once");
            });

            Assert.That(await consumptions.WaitFor(id, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)));

            await TypedBusOutbox.AssertOutboxDrained(provider);

            await Task.Delay(TypedBusOutbox.NegativeWait);

            Assert.That(consumptions.ConsumersOf(id), Is.EqualTo(new[] { typeof(FirstBusPingConsumer) }), "The message is delivered once");
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }

    [Test]
    public async Task Should_capture_a_publish_through_the_typed_bus_in_a_consumer_of_another_bus()
    {
        var services = TypedBusOutbox.CreateHostServices();

        services.AddMessageTransit(x =>
        {
            x.AddConsumer<RelayThroughFirstBusConsumer>();

            x.UsingInMemory((context, cfg) =>
            {
                cfg.Host(new Uri("loopback://localhost/default-outbox-bus"));

                cfg.ReceiveEndpoint(TypedBusOutbox.RelayQueueName, e => e.ConfigureConsumer<RelayThroughFirstBusConsumer>(context));
            });
        });

        TypedBusOutbox.AddFirstBus(services);

        await using var provider = services.BuildServiceProvider(TypedBusOutbox.ValidatingOptions);

        var consumptions = provider.GetRequiredService<OutboxConsumptions>();

        await TypedBusOutbox.ClearOutbox(provider);

        IHostedService[] hostedServices = await TypedBusOutbox.StartHostedServices(provider);
        try
        {
            var id = NewId.NextGuid();

            await provider.GetRequiredService<IBus>().Publish(new OutboxRelayTrigger
            {
                Id = id,
                Commit = true
            });

            var relay = await provider.GetRequiredService<OutboxRelays>().Relayed(id, TypedBusOutbox.PositiveWait);

            Assert.Multiple(() =>
            {
                Assert.That(relay.ScopedContextType, Is.EqualTo(typeof(MongoDbConsumeContextScopedBusContext<IFirstOutboxBus>)),
                    "A consumer of another bus publishes through the bus outbox of the typed bus");
                Assert.That(relay.StoredOutboxMessages, Is.EqualTo(1), "The message is stored in the transaction of the consumer");
                Assert.That(relay.DeliveredBeforeCompletion, Is.False, "The message is not sent before the consumer commits the transaction");
                Assert.That(relay.ConversationId, Is.Not.Null);
            });

            Assert.That(await consumptions.WaitFor(id, TypedBusOutbox.PositiveWait), Is.EqualTo(typeof(FirstBusPingConsumer)),
                "The message was not delivered through the typed bus after the consumer committed the transaction");

            Assert.That(consumptions.ConversationOf(id), Is.EqualTo(relay.ConversationId),
                "The message continues the conversation of the consumed message");

            await TypedBusOutbox.AssertOutboxDrained(provider);
        }
        finally
        {
            await TypedBusOutbox.StopHostedServices(hostedServices);
        }
    }
}


public interface IFirstOutboxBus : IBus
{
}


public interface ISecondOutboxBus : IBus
{
}


public class FirstOutboxBusInstance : BusInstance<IFirstOutboxBus>, IFirstOutboxBus
{
    public FirstOutboxBusInstance(IBusControl busControl)
        : base(busControl)
    {
    }
}


public class SecondOutboxBusInstance : BusInstance<ISecondOutboxBus>, ISecondOutboxBus
{
    public SecondOutboxBusInstance(IBusControl busControl)
        : base(busControl)
    {
    }
}


/// <summary>
/// Records which consumer received each <see cref="PingMessage" />, by its correlation id
/// </summary>
public sealed class OutboxConsumptions
{
    readonly ConcurrentQueue<(Guid Id, Type Consumer, Guid? ConversationId)> _consumed = new();
    readonly ConcurrentDictionary<Guid, TaskCompletionSource<Type>> _signals = new();

    public void Add(Guid id, Type consumerType, Guid? conversationId = null)
    {
        _consumed.Enqueue((id, consumerType, conversationId));

        Signal(id).TrySetResult(consumerType);
    }

    /// <summary>
    /// Returns the first consumer of the message, or null when the message is not consumed within <paramref name="timeout" />
    /// </summary>
    public async Task<Type> WaitFor(Guid id, TimeSpan timeout)
    {
        Task<Type> consumed = Signal(id).Task;

        using var delaySource = new CancellationTokenSource();

        var completed = await Task.WhenAny(consumed, Task.Delay(timeout, delaySource.Token));

        await delaySource.CancelAsync();

        return completed == consumed ? await consumed : null;
    }

    public Type[] ConsumersOf(Guid id)
    {
        return _consumed.Where(x => x.Id == id).Select(x => x.Consumer).ToArray();
    }

    /// <summary>
    /// The conversation the message belonged to when it was first consumed
    /// </summary>
    public Guid? ConversationOf(Guid id)
    {
        return _consumed.First(x => x.Id == id).ConversationId;
    }

    TaskCompletionSource<Type> Signal(Guid id)
    {
        return _signals.GetOrAdd(id, _ => new TaskCompletionSource<Type>(TaskCreationOptions.RunContinuationsAsynchronously));
    }
}


class FirstBusPingConsumer : IConsumer<PingMessage>
{
    readonly OutboxConsumptions _consumptions;

    public FirstBusPingConsumer(OutboxConsumptions consumptions)
    {
        _consumptions = consumptions;
    }

    public Task Consume(ConsumeContext<PingMessage> context)
    {
        _consumptions.Add(context.Message.CorrelationId, GetType(), context.ConversationId);

        return Task.CompletedTask;
    }
}


/// <summary>
/// Asks <see cref="RelayThroughFirstBusConsumer" /> to publish a <see cref="PingMessage" /> with the same id
/// </summary>
public class OutboxRelayTrigger
{
    public Guid Id { get; set; }

    /// <summary>
    /// True when the consumer commits the transaction of its <see cref="MongoDbContext" /> itself
    /// </summary>
    public bool Commit { get; set; }
}


/// <summary>
/// What <see cref="RelayThroughFirstBusConsumer" /> saw when it published through the scoped endpoint of <see cref="IFirstOutboxBus" />
/// </summary>
public sealed record OutboxRelay(Guid MessageId, Type ScopedContextType, long StoredOutboxMessages, bool DeliveredBeforeCompletion,
    Guid? ConversationId);


public sealed class OutboxRelays
{
    readonly ConcurrentDictionary<Guid, TaskCompletionSource<OutboxRelay>> _relays = new();

    public void Record(OutboxRelay relay)
    {
        Waiting(relay.MessageId).TrySetResult(relay);
    }

    public Task<OutboxRelay> Relayed(Guid messageId, TimeSpan timeout)
    {
        return Waiting(messageId).Task.WaitAsync(timeout);
    }

    TaskCompletionSource<OutboxRelay> Waiting(Guid messageId)
    {
        return _relays.GetOrAdd(messageId, _ => new TaskCompletionSource<OutboxRelay>(TaskCreationOptions.RunContinuationsAsynchronously));
    }
}


/// <summary>
/// Publishes through the scoped publish endpoint of <see cref="IFirstOutboxBus" /> while it consumes a message, on whichever bus it is registered
/// </summary>
class RelayThroughFirstBusConsumer : IConsumer<OutboxRelayTrigger>
{
    readonly OutboxConsumptions _consumptions;
    readonly MongoDbContext _dbContext;
    readonly IScopedBusContextProvider<IFirstOutboxBus> _provider;
    readonly Bind<IFirstOutboxBus, IPublishEndpoint> _publishEndpoint;
    readonly OutboxRelays _relays;

    public RelayThroughFirstBusConsumer(Bind<IFirstOutboxBus, IPublishEndpoint> publishEndpoint, IScopedBusContextProvider<IFirstOutboxBus> provider,
        MongoDbContext dbContext, OutboxConsumptions consumptions, OutboxRelays relays)
    {
        _publishEndpoint = publishEndpoint;
        _provider = provider;
        _dbContext = dbContext;
        _consumptions = consumptions;
        _relays = relays;
    }

    public async Task Consume(ConsumeContext<OutboxRelayTrigger> context)
    {
        var id = context.Message.Id;

        await _publishEndpoint.Value.Publish(new PingMessage(id), context.CancellationToken);

        // counted in the session of the consumer, so it includes the messages of a transaction that is not committed yet
        var stored = await _dbContext.GetCollection<OutboxMessage>().Find(Builders<OutboxMessage>.Filter.Empty)
            .CountDocumentsAsync(context.CancellationToken);
        var delivered = await _consumptions.WaitFor(id, TypedBusOutbox.NegativeWait) != null;

        _relays.Record(new OutboxRelay(id, _provider.Context.GetType(), stored, delivered, context.ConversationId));

        if (context.Message.Commit)
            await _dbContext.CommitTransaction(context.CancellationToken);
    }
}


class DefaultBusPingConsumer : IConsumer<PingMessage>
{
    readonly OutboxConsumptions _consumptions;

    public DefaultBusPingConsumer(OutboxConsumptions consumptions)
    {
        _consumptions = consumptions;
    }

    public Task Consume(ConsumeContext<PingMessage> context)
    {
        _consumptions.Add(context.Message.CorrelationId, GetType());

        return Task.CompletedTask;
    }
}


/// <summary>
/// Stands in for the scoped context provider of the EF Core bus outbox. The MongoDB integration does not reference the EF Core
/// integration, so it recognizes that provider by its type name.
/// </summary>
class EntityFrameworkTypedBusScopedBusContextProvider<TBus, TStore> : IScopedBusContextProvider<TBus>
    where TBus : class, IBus
{
    public ScopedBusContext Context => throw new NotSupportedException();
}


class OrdersStore
{
}


/// <summary>
/// Runs an action just before one chosen commit made through an <see cref="InterceptedMongoDbContext" />
/// </summary>
sealed class CommitInterceptor
{
    Action _action;
    int _commits;
    int _number;

    public void BeforeCommit(int number, Action action)
    {
        _action = action;
        _number = number;
    }

    public void Committing()
    {
        if (Interlocked.Increment(ref _commits) == _number)
            _action();
    }
}


sealed class InterceptedMongoDbContext : MongoDbContext
{
    readonly MongoDbContext _context;
    readonly CommitInterceptor _interceptor;

    public InterceptedMongoDbContext(MongoDbContext context, CommitInterceptor interceptor)
    {
        _context = context;
        _interceptor = interceptor;
    }

    public IClientSessionHandle Session => _context.Session;

    public Guid? TransactionId => _context.TransactionId;

    public void Dispose()
    {
        _context.Dispose();
    }

    public Task<IClientSessionHandle> StartSession(CancellationToken cancellationToken)
    {
        return _context.StartSession(cancellationToken);
    }

    public Task BeginTransaction(CancellationToken cancellationToken)
    {
        return _context.BeginTransaction(cancellationToken);
    }

    public Task CommitTransaction(CancellationToken cancellationToken)
    {
        _interceptor.Committing();

        return _context.CommitTransaction(cancellationToken);
    }

    public Task AbortTransaction(CancellationToken cancellationToken)
    {
        return _context.AbortTransaction(cancellationToken);
    }

    public MongoDbCollectionContext<T> GetCollection<T>()
    {
        return _context.GetCollection<T>();
    }
}


static class TypedBusOutbox
{
    const string DatabaseName = "typedBusOutboxTest";

    public static readonly TimeSpan NegativeWait = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PositiveWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How soon a signalled notification must wake a waiter
    /// </summary>
    public static readonly TimeSpan WakeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Long enough that a waiter woken within <see cref="WakeTimeout" /> was woken by the notification, and short enough that a wake-up
    /// the delivery service missed while it was still querying is followed by a poll within the test
    /// </summary>
    public static readonly TimeSpan WakeQueryDelay = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The receive endpoint of <see cref="FirstBusPingConsumer" />, which <c>ConfigureEndpoints</c> names with the default formatter
    /// </summary>
    public static readonly Uri FirstBusPingAddress = new($"queue:{DefaultEndpointNameFormatter.Instance.Consumer<FirstBusPingConsumer>()}");

    public static readonly Uri FirstBusHostAddress = new("loopback://localhost/first-outbox-bus");

    public const string PingQueueName = "typed-bus-outbox-ping";
    public const string RelayQueueName = "typed-bus-outbox-relay";

    public static readonly ServiceProviderOptions ValidatingOptions = new()
    {
        ValidateOnBuild = true,
        ValidateScopes = true
    };

    /// <summary>
    /// The single per-bus notification the MongoDB bus outbox registers for <typeparamref name="TBus" />
    /// </summary>
    public static IBusOutboxNotification TypedNotification<TBus>(IServiceCollection services, IServiceProvider provider)
        where TBus : class, IBus
    {
        var descriptor = services.Single(x => !x.IsKeyedService && x.ServiceType.IsGenericType
            && typeof(BusOutboxNotification).IsAssignableFrom(x.ServiceType) && x.ServiceType.GetGenericArguments()[0] == typeof(TBus));

        return (IBusOutboxNotification)provider.GetRequiredService(descriptor.ServiceType);
    }

    /// <summary>
    /// The notification the delivery service waits on between polls
    /// </summary>
    public static IBusOutboxNotification NotificationOf(BusOutboxDeliveryService service)
    {
        var field = typeof(BusOutboxDeliveryService).GetField("_notification", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.That(field, Is.Not.Null, "BusOutboxDeliveryService no longer keeps its notification in _notification, update this test");

        return (IBusOutboxNotification)field.GetValue(service);
    }

    public static string OptionsName<TBus>()
        where TBus : class, IBus
    {
        return $"{typeof(TBus).AssemblyQualifiedName}:{typeof(MongoDbContext).AssemblyQualifiedName}";
    }

    public static void AddMongoDbBusOutbox(IBusRegistrationConfigurator configurator, Action<IMongoDbOutboxConfigurator> configureOutbox = null,
        Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = null, bool useBusOutbox = true)
    {
        configurator.AddMongoDbOutbox(o =>
        {
            o.Connection = TestMongo.ConnectionString;
            o.DatabaseName = DatabaseName;
            o.QueryDelay = TimeSpan.FromSeconds(1);
            o.DisableInboxCleanupService();

            configureOutbox?.Invoke(o);

            if (useBusOutbox)
            {
                o.UseBusOutbox(bo =>
                {
                    bo.MessageDeliveryLimit = 10;

                    configureBusOutbox?.Invoke(bo);
                });
            }
        });
    }

    public static IServiceCollection AddFirstBus(IServiceCollection services, Action<IMongoDbOutboxConfigurator> configureOutbox = null,
        Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = null, bool useBusOutbox = true)
    {
        return services.AddMessageTransit<IFirstOutboxBus>(x => ConfigureFirstBus(x, configureOutbox, configureBusOutbox, useBusOutbox));
    }

    /// <summary>
    /// The MongoDB bus outbox, <see cref="FirstBusPingConsumer" /> and an in-memory transport on the host of the first bus
    /// </summary>
    public static void ConfigureFirstBus(IBusRegistrationConfigurator<IFirstOutboxBus> configurator, Action<IMongoDbOutboxConfigurator> configureOutbox = null,
        Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = null, bool useBusOutbox = true)
    {
        AddMongoDbBusOutbox(configurator, configureOutbox, configureBusOutbox, useBusOutbox);

        configurator.AddConsumer<FirstBusPingConsumer>();

        configurator.UsingInMemory((context, cfg) =>
        {
            cfg.Host(FirstBusHostAddress);
            cfg.ConfigureEndpoints(context);
        });
    }

    /// <summary>
    /// Logging, the recorders and a host that waits for its buses to start, without any bus
    /// </summary>
    public static IServiceCollection CreateHostServices()
    {
        var services = new ServiceCollection()
            .AddBusOutboxServices()
            .AddMessageTransitTextWriterLogger()
            .AddSingleton<OutboxConsumptions>()
            .AddSingleton<OutboxRelays>();

        services.AddOptions<MessageTransitHostOptions>().Configure(options => options.WaitUntilStarted = true);

        return services;
    }

    public static IServiceCollection CreateTypedOnlyServices(Action<IMongoDbOutboxConfigurator> configureOutbox = null,
        Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = null, bool useBusOutbox = true)
    {
        var services = new ServiceCollection()
            .AddBusOutboxServices()
            .AddMessageTransitTextWriterLogger()
            .AddSingleton<OutboxConsumptions>();

        return AddFirstBus(services, configureOutbox, configureBusOutbox, useBusOutbox);
    }

    public static IServiceCollection CreateDefaultOnlyServices(Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = null, bool useBusOutbox = true)
    {
        var services = new ServiceCollection()
            .AddBusOutboxServices()
            .AddMessageTransitTextWriterLogger();

        return services.AddMessageTransit(x =>
        {
            AddMongoDbBusOutbox(x, configureBusOutbox: configureBusOutbox, useBusOutbox: useBusOutbox);

            x.UsingInMemory();
        });
    }

    public static ServiceProvider BuildTypedOnlyHost(Action<IMongoDbOutboxConfigurator> configureOutbox = null,
        Action<IMongoDbBusOutboxConfigurator> configureBusOutbox = null, Action<IServiceCollection> configureServices = null)
    {
        var services = CreateHostServices();

        configureServices?.Invoke(services);

        AddFirstBus(services, configureOutbox, configureBusOutbox);

        return services.BuildServiceProvider(ValidatingOptions);
    }

    public static async Task<IHostedService[]> StartHostedServices(IServiceProvider provider)
    {
        IHostedService[] hostedServices = provider.GetServices<IHostedService>().ToArray();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        foreach (var hostedService in hostedServices)
            await hostedService.StartAsync(timeout.Token);

        await provider.GetRequiredService<IBusInstance<IFirstOutboxBus>>().BusControl.WaitForHealthStatus(BusHealthStatus.Healthy, timeout.Token);

        return hostedServices;
    }

    public static async Task StopHostedServices(IEnumerable<IHostedService> hostedServices)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        foreach (var hostedService in hostedServices.Reverse())
            await hostedService.StopAsync(timeout.Token);
    }

    public static async Task ClearOutbox(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

        await dbContext.GetCollection<OutboxMessage>().DeleteMany(Builders<OutboxMessage>.Filter.Empty, CancellationToken.None);
        await dbContext.GetCollection<OutboxState>().DeleteMany(Builders<OutboxState>.Filter.Empty, CancellationToken.None);
    }

    public static async Task<long> CountOutboxMessages(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

        return await dbContext.GetCollection<OutboxMessage>().Find(Builders<OutboxMessage>.Filter.Empty).CountDocumentsAsync();
    }

    /// <summary>
    /// Waits until the delivered messages and their outbox are removed from the store
    /// </summary>
    public static async Task AssertOutboxDrained(IServiceProvider provider)
    {
        var deadline = DateTime.UtcNow + PositiveWait;

        long remaining;
        do
        {
            remaining = await CountOutboxMessages(provider) + await CountOutboxStates(provider);
            if (remaining == 0)
                return;

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < deadline);

        Assert.Fail($"The outbox still holds {remaining} documents {PositiveWait} after delivery");
    }

    static async Task<long> CountOutboxStates(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

        return await dbContext.GetCollection<OutboxState>().Find(Builders<OutboxState>.Filter.Empty).CountDocumentsAsync();
    }

    /// <summary>
    /// The number of committed outboxes the delivery service has marked as delivered
    /// </summary>
    public static async Task<long> CountDeliveredOutboxes(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<MongoDbContext>();

        return await dbContext.GetCollection<OutboxState>().Find(Builders<OutboxState>.Filter.Ne(x => x.Delivered, null)).CountDocumentsAsync();
    }

    /// <summary>
    /// Runs a registration that is expected to fail and returns the <see cref="ConfigurationException" /> it fails with.
    /// </summary>
    public static ConfigurationException CatchConfigurationException(Action register)
    {
        Exception exception = null;
        try
        {
            register();
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        Assert.That(exception, Is.Not.Null, "The registration did not fail");

        Assert.That(exception, Is.TypeOf<ConfigurationException>(), () => exception?.ToString());

        return (ConfigurationException)exception;
    }

    public static bool ReferencesDefaultBus(Type type)
    {
        if (type == typeof(IBus) || type == typeof(IBusControl) || type == typeof(IBusOutboxNotification))
            return true;

        return type.IsGenericType && type.GetGenericArguments().Any(ReferencesDefaultBus);
    }

    /// <summary>
    /// Returns the descriptors of <paramref name="services" /> that <paramref name="other" /> does not have, compared as a multiset
    /// </summary>
    public static List<ServiceDescriptor> Except(IEnumerable<ServiceDescriptor> services, IEnumerable<ServiceDescriptor> other)
    {
        Dictionary<string, int> remaining = other.GroupBy(Describe).ToDictionary(x => x.Key, x => x.Count());

        var result = new List<ServiceDescriptor>();
        foreach (var descriptor in services)
        {
            var key = Describe(descriptor);
            if (remaining.TryGetValue(key, out var count) && count > 0)
                remaining[key] = count - 1;
            else
                result.Add(descriptor);
        }

        return result;
    }

    /// <summary>
    /// Returns the service type, lifetime and implementation of an unkeyed descriptor. The implementation is the type of the instance
    /// when the descriptor holds one, and null when it holds a factory.
    /// </summary>
    public static (Type ServiceType, ServiceLifetime Lifetime, Type Implementation) Registration(ServiceDescriptor descriptor)
    {
        return (descriptor.ServiceType, descriptor.Lifetime, descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType());
    }

    static string Describe(ServiceDescriptor descriptor)
    {
        var implementation = descriptor.IsKeyedService
            ? descriptor.KeyedImplementationType?.FullName ?? descriptor.KeyedImplementationInstance?.GetType().FullName
            ?? descriptor.KeyedImplementationFactory?.Method.ToString()
            : descriptor.ImplementationType?.FullName ?? descriptor.ImplementationInstance?.GetType().FullName
            ?? descriptor.ImplementationFactory?.Method.ToString();

        return $"{descriptor.ServiceType.FullName}|{descriptor.Lifetime}|{descriptor.ServiceKey}|{implementation}";
    }
}
