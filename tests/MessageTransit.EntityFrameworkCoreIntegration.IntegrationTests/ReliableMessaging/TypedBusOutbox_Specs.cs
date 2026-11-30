namespace MessageTransit.EntityFrameworkCoreIntegration.Tests.ReliableMessaging;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MessageTransit.DependencyInjection;
using MessageTransit.Middleware.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NUnit.Framework;


/// <summary>
/// What <c>UseBusOutbox()</c> registers for the default bus and for buses added with <c>AddMessageTransit&lt;TBus&gt;</c>.
/// None of these tests opens a database.
/// </summary>
public class Registering_the_bus_outbox_for_a_typed_bus
{
    [Test]
    public void Should_build_a_typed_only_host_with_validation_enabled()
    {
        var services = TypedOnlyServices(o => o.UseBusOutbox());

        Assert.Multiple(() =>
        {
            Assert.That(services.Where(x => x.ServiceType == typeof(IBus) || x.ServiceType == typeof(IBusControl)), Is.Empty,
                "a typed-only host registers no default bus");
            Assert.That(services.Where(x => x.ServiceType == typeof(IBusOutboxNotification)), Is.Empty,
                "the typed bus outbox does not register the default bus notification");
            Assert.That(services.Where(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)), Is.Empty,
                "the typed bus outbox does not register a scoped provider for the default bus");
        });

        ServiceProvider provider = null;
        try
        {
            Assert.That(() => provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions), Throws.Nothing);

            Assert.Multiple(() =>
            {
                Assert.That(provider.GetService<IBus>(), Is.Null);
                Assert.That(provider.GetService<IBusControl>(), Is.Null);
                Assert.That(provider.GetService<IFirstBus>(), Is.Not.Null);
            });
        }
        finally
        {
            provider?.Dispose();
        }
    }

    [Test]
    public async Task Should_start_the_typed_delivery_service_after_the_bus_and_before_the_inbox_cleanup()
    {
        var services = TypedOnlyServices(o => o.UseBusOutbox());

        Type[] expected =
        [
            typeof(MessageTransitHostedService),
            typeof(BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>),
            typeof(InboxCleanupService<FirstOutboxDbContext>)
        ];

        List<Type> registered = HostedServiceTypes(services).Where(x => expected.Contains(x)).ToList();

        Assert.That(registered, Is.EqualTo(expected), "hosted service registration order");

        await using var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);

        List<Type> resolved = provider.GetServices<IHostedService>().Select(x => x.GetType()).Where(x => expected.Contains(x)).ToList();

        Assert.That(resolved, Is.EqualTo(expected), "resolved hosted service order");
    }

    [Test]
    public async Task Should_register_the_capture_provider_and_delivery_service_for_the_typed_bus()
    {
        var services = TypedOnlyServices(o =>
        {
            o.QueryDelay = TimeSpan.FromSeconds(3);
            o.QueryMessageLimit = 17;
            o.QueryTimeout = TimeSpan.FromSeconds(19);

            o.UseBusOutbox(bo =>
            {
                bo.MessageDeliveryLimit = 7;
                bo.MessageDeliveryTimeout = TimeSpan.FromSeconds(11);
            });
        });

        var providerDescriptor = services.Single(x => x.ServiceType == typeof(IScopedBusContextProvider<IFirstBus>));

        Assert.Multiple(() =>
        {
            Assert.That(providerDescriptor.Lifetime, Is.EqualTo(ServiceLifetime.Scoped));
            Assert.That(
                typeof(EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>).IsAssignableFrom(providerDescriptor.ImplementationType),
                Is.True, $"the typed capture provider is {providerDescriptor.ImplementationType}");

            Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>)));
            Assert.That(HostedServiceTypes(services), Has.None.EqualTo(typeof(BusOutboxDeliveryService<FirstOutboxDbContext>)),
                "the default bus delivery service must not be registered for a typed bus");

            Assert.That(DeliveryOptionNames(services), Is.EqualTo(new[] { TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>() }),
                "the typed bus configures only its named delivery options");
            Assert.That(services.Where(x => TypedOutbox.IsTypedNotification(x, typeof(IFirstBus), typeof(FirstOutboxDbContext))).ToList(),
                Has.Count.EqualTo(1));
        });

        await using var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);

        var named = provider.GetRequiredService<IOptionsMonitor<OutboxDeliveryServiceOptions>>()
            .Get(TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>());
        var unnamed = provider.GetRequiredService<IOptions<OutboxDeliveryServiceOptions>>().Value;
        var defaults = new OutboxDeliveryServiceOptions();

        var worker = provider.GetServices<IHostedService>().OfType<BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>>().Single();
        var workerOptions = DeliveryOptionsOf(worker);
        var notification = TypedOutbox.NotificationOf(worker);

        Assert.Multiple(() =>
        {
            Assert.That(named.QueryDelay, Is.EqualTo(TimeSpan.FromSeconds(3)));
            Assert.That(named.QueryMessageLimit, Is.EqualTo(17));
            Assert.That(named.QueryTimeout, Is.EqualTo(TimeSpan.FromSeconds(19)));
            Assert.That(named.MessageDeliveryLimit, Is.EqualTo(7));
            Assert.That(named.MessageDeliveryTimeout, Is.EqualTo(TimeSpan.FromSeconds(11)));

            Assert.That(unnamed.QueryDelay, Is.EqualTo(defaults.QueryDelay), "the unnamed options belong to the default bus");
            Assert.That(unnamed.MessageDeliveryLimit, Is.EqualTo(defaults.MessageDeliveryLimit), "the unnamed options belong to the default bus");

            Assert.That(workerOptions.QueryMessageLimit, Is.EqualTo(17), "the typed worker uses its named options");
            Assert.That(workerOptions.QueryTimeout, Is.EqualTo(TimeSpan.FromSeconds(19)), "the typed worker uses its named options");
            Assert.That(workerOptions.MessageDeliveryLimit, Is.EqualTo(7), "the typed worker uses its named options");
            Assert.That(workerOptions.MessageDeliveryTimeout, Is.EqualTo(TimeSpan.FromSeconds(11)), "the typed worker uses its named options");

            Assert.That(notification, Is.SameAs(TypedOutbox.TypedNotification<IFirstBus, FirstOutboxDbContext>(services, provider)),
                "the typed worker waits on the notification of its bus and DbContext");
            Assert.That(QueryDelayOf(notification), Is.EqualTo(TimeSpan.FromSeconds(3)), "the typed worker polls with its named QueryDelay");
        });

        await using var scope = provider.CreateAsyncScope();

        var scopedProvider = scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstBus>>();

        Assert.Multiple(() =>
        {
            Assert.That(scopedProvider, Is.InstanceOf<EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>());
            Assert.That(scopedProvider.Context, Is.InstanceOf<EntityFrameworkScopedBusContext<IFirstBus, FirstOutboxDbContext>>());
        });
    }

    [Test]
    public async Task Should_resolve_the_typed_delivery_service_as_the_delivery_service_of_its_DbContext()
    {
        var services = TypedOnlyServices(o => o.UseBusOutbox());

        await using var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);

        List<BusOutboxDeliveryService<FirstOutboxDbContext>> workers =
            provider.GetServices<IHostedService>().OfType<BusOutboxDeliveryService<FirstOutboxDbContext>>().ToList();

        Assert.That(workers, Has.Count.EqualTo(1));
        Assert.That(workers[0], Is.InstanceOf<BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>>());
    }

    [Test]
    public async Task Should_register_only_the_typed_capture_provider_when_delivery_is_disabled()
    {
        var before = TypedOnlyServices(_ =>
        {
        });
        var after = TypedOnlyServices(o => o.UseBusOutbox(bo => bo.DisableDeliveryService()));

        var (added, removed) = Difference(before, after);

        Assert.Multiple(() =>
        {
            Assert.That(added, Has.Count.EqualTo(2), "added: " + Describe(added));

            Assert.That(added.Where(x => TypedOutbox.IsTypedNotification(x, typeof(IFirstBus), typeof(FirstOutboxDbContext))
                && x.Lifetime == ServiceLifetime.Singleton
                && x.ImplementationType == x.ServiceType).ToList(), Has.Count.EqualTo(1), "the per-bus notification; added: " + Describe(added));

            Assert.That(added.Where(x => x.ServiceType == typeof(IScopedBusContextProvider<IFirstBus>)
                && x.Lifetime == ServiceLifetime.Scoped
                && typeof(EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>).IsAssignableFrom(x.ImplementationType)).ToList(),
                Has.Count.EqualTo(1), "the typed capture provider; added: " + Describe(added));

            Assert.That(removed.Select(Describe), Is.EqualTo(new[]
            {
                Describe(ServiceDescriptor.Scoped(typeof(IScopedBusContextProvider<IFirstBus>), typeof(ScopedBusContextProvider<IFirstBus>)))
            }), "the typed capture provider replaces the plain scoped provider of the typed bus");

            Assert.That(added.Concat(removed).Where(IsDefaultBusService).ToList(), Is.Empty, "no default bus service may be added or replaced");

            Assert.That(HostedServiceTypes(after).Where(x => typeof(BusOutboxDeliveryService<FirstOutboxDbContext>).IsAssignableFrom(x)), Is.Empty,
                "no delivery service is registered when delivery is disabled");
            Assert.That(DeliveryOptionNames(after), Is.Empty, "no delivery options are configured when delivery is disabled");
        });

        await using var provider = after.BuildServiceProvider(TypedOutbox.ValidatingOptions);
        await using var scope = provider.CreateAsyncScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstBus>>(),
            Is.InstanceOf<EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>());
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Should_register_the_default_bus_outbox_as_before(bool disableDelivery)
    {
        var before = DefaultOnlyServices(_ =>
        {
        });
        var after = DefaultOnlyServices(o => o.UseBusOutbox(bo =>
        {
            if (disableDelivery)
                bo.DisableDeliveryService();
        }));

        var (added, removed) = Difference(before, after);

        List<string> expectedAdded =
        [
            Describe(ServiceDescriptor.Scoped(typeof(IScopedBusContextProvider<IBus>),
                typeof(EntityFrameworkScopedBusContextProvider<IBus, DefaultOutboxDbContext>))),
            Describe(ServiceDescriptor.Singleton(typeof(IBusOutboxNotification), typeof(BusOutboxNotification)))
        ];

        if (!disableDelivery)
        {
            expectedAdded.Add(Describe(ServiceDescriptor.Singleton(typeof(IHostedService), typeof(BusOutboxDeliveryService<DefaultOutboxDbContext>))));
            expectedAdded.Add(Describe(ServiceDescriptor.Singleton<IConfigureOptions<OutboxDeliveryServiceOptions>>(
                new ConfigureNamedOptions<OutboxDeliveryServiceOptions>(Options.DefaultName, _ =>
                {
                }))));
        }

        Assert.Multiple(() =>
        {
            Assert.That(added.Select(Describe), Is.EquivalentTo(expectedAdded));
            Assert.That(removed.Select(Describe), Is.EqualTo(new[]
            {
                Describe(ServiceDescriptor.Scoped(typeof(IScopedBusContextProvider<IBus>), typeof(ScopedBusContextProvider<IBus>)))
            }));
        });

        await using var provider = after.BuildServiceProvider(TypedOutbox.ValidatingOptions);
        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<IBusOutboxNotification>().GetType(), Is.EqualTo(typeof(BusOutboxNotification)));
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBus>>().GetType(),
                Is.EqualTo(typeof(EntityFrameworkScopedBusContextProvider<IBus, DefaultOutboxDbContext>)));
        });
    }

    [Test]
    public void Should_register_the_bus_outbox_of_the_test_harness_for_the_default_bus()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<DefaultOutboxDbContext>();

        services.AddMessageTransitTestHarness(x => x.AddEntityFrameworkOutbox<DefaultOutboxDbContext>(o => o.UseBusOutbox()));

        Assert.Multiple(() =>
        {
            Assert.That(services.Where(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)).Select(x => x.ImplementationType),
                Is.EqualTo(new[] { typeof(EntityFrameworkScopedBusContextProvider<IBus, DefaultOutboxDbContext>) }));
            Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<DefaultOutboxDbContext>)));
            Assert.That(services.Where(x => TypedOutbox.IsTypedNotification(x, null, typeof(DefaultOutboxDbContext))), Is.Empty);
        });
    }

    [TestCase(RegistrationOrder.DefaultBusFirst)]
    [TestCase(RegistrationOrder.TypedBusFirst)]
    public async Task Should_keep_the_plain_default_bus_provider_when_only_the_typed_bus_uses_the_outbox(RegistrationOrder order)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        TypedOutbox.AddBuses(services, order,
            x => x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost),
            x =>
            {
                x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
                x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
            });

        Assert.Multiple(() =>
        {
            Assert.That(services.Where(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)).Select(x => x.ImplementationType),
                Is.EqualTo(new[] { typeof(ScopedBusContextProvider<IBus>) }), "the default bus keeps its plain scoped provider");
            Assert.That(services.Where(x => x.ServiceType == typeof(IBusOutboxNotification)), Is.Empty);
            Assert.That(HostedServiceTypes(services), Has.None.EqualTo(typeof(BusOutboxDeliveryService<FirstOutboxDbContext>)));
            Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>)));
        });

        await using var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);
        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBus>>().GetType(),
                Is.EqualTo(typeof(ScopedBusContextProvider<IBus>)));
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstBus>>(),
                Is.InstanceOf<EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>());
        });
    }

    [TestCase(RegistrationOrder.DefaultBusFirst)]
    [TestCase(RegistrationOrder.TypedBusFirst)]
    public async Task Should_give_the_default_and_the_typed_bus_their_own_outbox(RegistrationOrder order)
    {
        var services = TypedOutbox.CreateServices()
            .AddUnconnectedStore<DefaultOutboxDbContext>()
            .AddUnconnectedStore<FirstOutboxDbContext>();

        TypedOutbox.AddBuses(services, order,
            x =>
            {
                x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost);
                x.AddEntityFrameworkOutbox<DefaultOutboxDbContext>(o =>
                {
                    o.QueryDelay = TimeSpan.FromSeconds(4);
                    o.UseBusOutbox(bo => bo.MessageDeliveryLimit = 5);
                });
            },
            x =>
            {
                x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
                x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
                {
                    o.QueryDelay = TimeSpan.FromSeconds(6);
                    o.UseBusOutbox(bo => bo.MessageDeliveryLimit = 9);
                });
            });

        Assert.Multiple(() =>
        {
            Assert.That(services.Where(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)).Select(x => x.ImplementationType),
                Is.EqualTo(new[] { typeof(EntityFrameworkScopedBusContextProvider<IBus, DefaultOutboxDbContext>) }));
            Assert.That(services.Where(x => x.ServiceType == typeof(IBusOutboxNotification)).Select(x => x.ImplementationType),
                Is.EqualTo(new[] { typeof(BusOutboxNotification) }));
            Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<DefaultOutboxDbContext>)));
            Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>)));
            Assert.That(HostedServiceTypes(services), Has.None.EqualTo(typeof(BusOutboxDeliveryService<FirstOutboxDbContext>)));
            Assert.That(DeliveryOptionNames(services),
                Is.EquivalentTo(new[] { Options.DefaultName, TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>() }));
        });

        await using var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);

        IHostedService[] hostedServices = provider.GetServices<IHostedService>().ToArray();
        var defaultWorker = hostedServices.Single(x => x.GetType() == typeof(BusOutboxDeliveryService<DefaultOutboxDbContext>));
        var typedWorker = hostedServices.OfType<BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>>().Single();

        var unnamed = provider.GetRequiredService<IOptions<OutboxDeliveryServiceOptions>>().Value;
        var named = provider.GetRequiredService<IOptionsMonitor<OutboxDeliveryServiceOptions>>()
            .Get(TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>());

        var defaultNotification = TypedOutbox.NotificationOf((BusOutboxDeliveryService<DefaultOutboxDbContext>)defaultWorker);
        var typedNotification = TypedOutbox.NotificationOf(typedWorker);

        Assert.Multiple(() =>
        {
            Assert.That(unnamed.QueryDelay, Is.EqualTo(TimeSpan.FromSeconds(4)));
            Assert.That(unnamed.MessageDeliveryLimit, Is.EqualTo(5));
            Assert.That(named.QueryDelay, Is.EqualTo(TimeSpan.FromSeconds(6)));
            Assert.That(named.MessageDeliveryLimit, Is.EqualTo(9));

            Assert.That(DeliveryOptionsOf((BusOutboxDeliveryService<DefaultOutboxDbContext>)defaultWorker).MessageDeliveryLimit, Is.EqualTo(5));
            Assert.That(DeliveryOptionsOf(typedWorker).MessageDeliveryLimit, Is.EqualTo(9));

            Assert.That(defaultNotification, Is.SameAs(provider.GetRequiredService<IBusOutboxNotification>()),
                "the default worker waits on the default bus notification");
            Assert.That(typedNotification, Is.SameAs(TypedOutbox.TypedNotification<IFirstBus, FirstOutboxDbContext>(services, provider)),
                "the typed worker waits on the notification of its bus and DbContext");
            Assert.That(QueryDelayOf(defaultNotification), Is.EqualTo(TimeSpan.FromSeconds(4)), "the default worker polls with the unnamed QueryDelay");
            Assert.That(QueryDelayOf(typedNotification), Is.EqualTo(TimeSpan.FromSeconds(6)), "the typed worker polls with its named QueryDelay");
        });

        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IBus>>().GetType(),
                Is.EqualTo(typeof(EntityFrameworkScopedBusContextProvider<IBus, DefaultOutboxDbContext>)));
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstBus>>(),
                Is.InstanceOf<EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>());
        });
    }

    [Test]
    public async Task Should_configure_the_delivery_options_of_each_typed_bus_by_name()
    {
        var services = TypedOutbox.CreateServices()
            .AddUnconnectedStore<FirstOutboxDbContext>()
            .AddUnconnectedStore<SecondOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
            {
                o.QueryDelay = TimeSpan.FromSeconds(2);
                o.UseBusOutbox(bo => bo.MessageDeliveryLimit = 7);
            });
        });

        services.AddMessageTransit<ISecondBus>(x =>
        {
            x.UseTestTransport<SecondBusConsumer>(TypedOutbox.SecondHost);
            x.AddEntityFrameworkOutbox<SecondOutboxDbContext>(o =>
            {
                o.QueryDelay = TimeSpan.FromSeconds(8);
                o.UseBusOutbox(bo => bo.MessageDeliveryLimit = 3);
            });
        });

        Assert.Multiple(() =>
        {
            Assert.That(DeliveryOptionNames(services), Is.EquivalentTo(new[]
            {
                TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>(),
                TypedOutbox.OptionsName<ISecondBus, SecondOutboxDbContext>()
            }));
            Assert.That(services.Where(x => x.ServiceType == typeof(IBusOutboxNotification)), Is.Empty);
            Assert.That(services.Where(x => x.ServiceType == typeof(IScopedBusContextProvider<IBus>)), Is.Empty);
        });

        await using var provider = services.BuildServiceProvider(TypedOutbox.ValidatingOptions);

        var monitor = provider.GetRequiredService<IOptionsMonitor<OutboxDeliveryServiceOptions>>();
        var first = monitor.Get(TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>());
        var second = monitor.Get(TypedOutbox.OptionsName<ISecondBus, SecondOutboxDbContext>());
        var unnamed = monitor.Get(Options.DefaultName);
        var defaults = new OutboxDeliveryServiceOptions();

        IHostedService[] hostedServices = provider.GetServices<IHostedService>().ToArray();
        var firstWorker = hostedServices.OfType<BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>>().Single();
        var secondWorker = hostedServices.OfType<BusOutboxDeliveryService<ISecondBus, SecondOutboxDbContext>>().Single();

        Assert.Multiple(() =>
        {
            Assert.That(first.QueryDelay, Is.EqualTo(TimeSpan.FromSeconds(2)));
            Assert.That(first.MessageDeliveryLimit, Is.EqualTo(7));
            Assert.That(second.QueryDelay, Is.EqualTo(TimeSpan.FromSeconds(8)));
            Assert.That(second.MessageDeliveryLimit, Is.EqualTo(3));
            Assert.That(unnamed.QueryDelay, Is.EqualTo(defaults.QueryDelay), "no typed bus configures the unnamed options");
            Assert.That(unnamed.MessageDeliveryLimit, Is.EqualTo(defaults.MessageDeliveryLimit), "no typed bus configures the unnamed options");

            Assert.That(DeliveryOptionsOf(firstWorker).MessageDeliveryLimit, Is.EqualTo(7));
            Assert.That(DeliveryOptionsOf(secondWorker).MessageDeliveryLimit, Is.EqualTo(3));

            Assert.That(QueryDelayOf(TypedOutbox.NotificationOf(firstWorker)), Is.EqualTo(TimeSpan.FromSeconds(2)),
                "the first worker polls with its named QueryDelay");
            Assert.That(QueryDelayOf(TypedOutbox.NotificationOf(secondWorker)), Is.EqualTo(TimeSpan.FromSeconds(8)),
                "the second worker polls with its named QueryDelay");
            Assert.That(TypedOutbox.NotificationOf(firstWorker), Is.Not.SameAs(TypedOutbox.NotificationOf(secondWorker)),
                "each typed worker has its own notification");
        });

        await using var scope = provider.CreateAsyncScope();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<IFirstBus>>(),
                Is.InstanceOf<EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>());
            Assert.That(scope.ServiceProvider.GetRequiredService<IScopedBusContextProvider<ISecondBus>>(),
                Is.InstanceOf<EntityFrameworkScopedBusContextProvider<ISecondBus, SecondOutboxDbContext>>());
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Should_reject_a_second_typed_bus_on_the_DbContext_of_another_typed_bus(bool disableFirstDelivery)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox(bo => DisableDelivery(bo, disableFirstDelivery)));
        });

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<ISecondBus>(x =>
        {
            x.UseTestTransport<SecondBusConsumer>(TypedOutbox.SecondHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        AssertNamesTheOwners(exception, nameof(FirstOutboxDbContext), nameof(IFirstBus), nameof(ISecondBus));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Should_reject_a_typed_bus_on_the_DbContext_of_the_default_bus(bool disableDefaultDelivery)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        services.AddMessageTransit(x =>
        {
            x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox(bo => DisableDelivery(bo, disableDefaultDelivery)));
        });

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        AssertNamesTheOwners(exception, nameof(FirstOutboxDbContext), nameof(IBus), nameof(IFirstBus));
        Assert.That(exception.Message, Does.Contain("default bus"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Should_reject_the_default_bus_on_the_DbContext_of_a_typed_bus(bool disableTypedDelivery)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox(bo => DisableDelivery(bo, disableTypedDelivery)));
        });

        var exception = AssertRegistrationFails(() => services.AddMessageTransit(x =>
        {
            x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        AssertNamesTheOwners(exception, nameof(FirstOutboxDbContext), nameof(IFirstBus), nameof(IBus));
        Assert.That(exception.Message, Does.Contain("default bus"));
    }

    [Test]
    public void Should_reject_a_second_DbContext_for_the_bus_outbox_of_one_typed_bus()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>().AddUnconnectedStore<SecondOutboxDbContext>();

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
            x.AddEntityFrameworkOutbox<SecondOutboxDbContext>(o => o.UseBusOutbox());
        }));

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstBus)} already sends and publishes in a scope"), "names the bus");
            Assert.That(exception.Message, Does.Contain($"through the Entity Framework Core bus outbox for {nameof(FirstOutboxDbContext)}"),
                "names the DbContext the bus already uses");
            Assert.That(exception.Message, Does.Contain($"so the bus outbox for {nameof(SecondOutboxDbContext)} cannot also be configured for it"),
                "names the DbContext that was rejected");
            Assert.That(exception.Message, Does.Contain("A bus can use the bus outbox of one store only."));
        });
    }

    [TestCase(TransactionalBusRegistration.TransactionalBus)]
    [TestCase(TransactionalBusRegistration.TransactionalEnlistmentBus)]
    public void Should_reject_the_bus_outbox_for_a_typed_bus_that_uses_a_transactional_bus(TransactionalBusRegistration registration)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);

            if (registration == TransactionalBusRegistration.TransactionalBus)
                x.AddTransactionalBus();
            else
                x.AddTransactionalEnlistmentBus();

            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstBus)} already sends and publishes in a scope"), "names the bus");
            Assert.That(exception.Message, Does.Contain("through a transactional bus (AddTransactionalBus or AddTransactionalEnlistmentBus)"));
            Assert.That(exception.Message, Does.Contain($"so the bus outbox for {nameof(FirstOutboxDbContext)} cannot also be configured for it"));
            Assert.That(exception.Message, Does.Contain("A bus has one scoped context provider, so remove the other registration or the bus outbox."));
            Assert.That(exception.Message, Does.Not.Contain("one store only"), "a transactional bus is not a bus outbox");
        });
    }

    [Test]
    public void Should_reject_the_bus_outbox_for_a_typed_bus_that_registers_its_scoped_context_provider_directly()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddScoped<IScopedBusContextProvider<IFirstBus>, EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>();
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstBus)} already registers EntityFrameworkScopedBusContextProvider directly.")
            .And.Contain($"the bus outbox for {nameof(FirstOutboxDbContext)} registers the scoped context provider of the bus itself"));
    }

    [Test]
    public void Should_reject_the_default_bus_on_a_DbContext_that_a_typed_bus_captures_into_directly()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddScoped<IScopedBusContextProvider<IFirstBus>, EntityFrameworkScopedBusContextProvider<IFirstBus, FirstOutboxDbContext>>();
        });

        var exception = AssertRegistrationFails(() => services.AddMessageTransit(x =>
        {
            x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        AssertNamesTheOwners(exception, nameof(FirstOutboxDbContext), nameof(IFirstBus), nameof(IBus));
    }

    [Test]
    public void Should_reject_the_bus_outbox_for_a_typed_bus_with_a_scoped_context_provider_factory()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddScoped<IScopedBusContextProvider<IFirstBus>>(_ => throw new InvalidOperationException("The factory is not resolved"));
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstBus)} already sends and publishes in a scope")
            .And.Contain("a scoped context provider registered with a factory or an instance")
            .And.Contain("A bus has one scoped context provider"));
    }

    [Test]
    public void Should_reject_the_bus_outbox_for_a_typed_bus_that_uses_the_bus_outbox_of_another_integration()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        var exception = AssertRegistrationFails(() => services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddScoped<IScopedBusContextProvider<IFirstBus>, MongoDbTypedBusScopedBusContextProvider<IFirstBus>>();
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        }));

        Assert.That(exception.Message, Does.StartWith($"The bus {nameof(IFirstBus)} already sends and publishes in a scope")
            .And.Contain("through the MongoDB bus outbox")
            .And.Contain($"so the bus outbox for {nameof(FirstOutboxDbContext)} cannot also be configured for it")
            .And.Contain("A bus can use the bus outbox of one store only."));
    }

    [Test]
    public void Should_register_the_typed_capture_provider_under_the_name_other_integrations_recognize()
    {
        var services = TypedOnlyServices(o => o.UseBusOutbox());

        Assert.That(services.Single(x => x.ServiceType == typeof(IScopedBusContextProvider<IFirstBus>)).ImplementationType?.Name,
            Is.EqualTo("EntityFrameworkTypedBusScopedBusContextProvider`2"), "the MongoDB integration recognizes the EF Core bus outbox by this type name");
    }

    [Test]
    public void Should_accept_the_bus_outbox_for_a_typed_bus_beside_a_keyed_scoped_context_provider()
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddKeyedScoped<IScopedBusContextProvider<IFirstBus>>("custom", (_, _) => throw new InvalidOperationException("The factory is not resolved"));
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o => o.UseBusOutbox());
        });

        Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>)));
    }

    [Test]
    public void Should_accept_the_bus_outbox_of_the_same_typed_bus_and_DbContext_twice()
    {
        var services = TypedOnlyServices(o =>
        {
            o.UseBusOutbox();
            o.UseBusOutbox();
        });

        Assert.Multiple(() =>
        {
            Assert.That(HostedServiceTypes(services), Has.Exactly(1).EqualTo(typeof(BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>)));
            Assert.That(services.Count(x => x.ServiceType == typeof(IScopedBusContextProvider<IFirstBus>)), Is.EqualTo(1));
        });

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    static IServiceCollection TypedOnlyServices(Action<IEntityFrameworkOutboxConfigurator> configureOutbox)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(configureOutbox);
        });

        return services;
    }

    static IServiceCollection DefaultOnlyServices(Action<IEntityFrameworkOutboxConfigurator> configureOutbox)
    {
        var services = TypedOutbox.CreateServices().AddUnconnectedStore<DefaultOutboxDbContext>();

        services.AddMessageTransit(x =>
        {
            x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost);
            x.AddEntityFrameworkOutbox<DefaultOutboxDbContext>(configureOutbox);
        });

        return services;
    }

    static void DisableDelivery(IEntityFrameworkBusOutboxConfigurator configurator, bool disable)
    {
        if (disable)
            configurator.DisableDeliveryService();
    }

    /// <summary>
    /// Runs the registration and returns the <see cref="ConfigurationException" /> it fails with.
    /// </summary>
    static ConfigurationException AssertRegistrationFails(Action register)
    {
        Exception exception = null;
        try
        {
            register();
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        Assert.That(exception, Is.Not.Null, "the registration should fail");
        Assert.That(exception, Is.TypeOf<ConfigurationException>(), exception.ToString());

        return (ConfigurationException)exception;
    }

    static void AssertNamesTheOwners(Exception exception, string dbContextName, string ownerName, string rejectedName)
    {
        Assert.Multiple(() =>
        {
            Assert.That(exception.Message, Does.Contain(dbContextName), "the message names the DbContext");
            Assert.That(exception.Message, Does.Contain(ownerName), "the message names the bus that owns the outbox");
            Assert.That(exception.Message, Does.Contain(rejectedName), "the message names the bus that was rejected");
        });
    }

    static IEnumerable<Type> HostedServiceTypes(IServiceCollection services)
    {
        return services.Where(x => x.ServiceType == typeof(IHostedService) && !x.IsKeyedService && x.ImplementationType != null)
            .Select(x => x.ImplementationType);
    }

    static List<string> DeliveryOptionNames(IServiceCollection services)
    {
        return services.Where(x => x.ServiceType == typeof(IConfigureOptions<OutboxDeliveryServiceOptions>) && !x.IsKeyedService)
            .Select(x => x.ImplementationInstance)
            .OfType<ConfigureNamedOptions<OutboxDeliveryServiceOptions>>()
            .Select(x => x.Name)
            .ToList();
    }

    static bool IsDefaultBusService(ServiceDescriptor descriptor)
    {
        var serviceType = descriptor.ServiceType;

        return serviceType == typeof(IBus)
            || serviceType == typeof(IBusControl)
            || serviceType == typeof(IBusOutboxNotification)
            || (serviceType.IsGenericType && serviceType.GetGenericArguments().Contains(typeof(IBus)))
            || (!descriptor.IsKeyedService && descriptor.ImplementationType == typeof(BusOutboxDeliveryService<FirstOutboxDbContext>));
    }

    /// <summary>
    /// The options the delivery service reads its query and delivery limits and timeouts from. It does not read their
    /// <see cref="OutboxDeliveryServiceOptions.QueryDelay" />: the delay between polls comes from its notification, see <see cref="QueryDelayOf" />.
    /// </summary>
    static OutboxDeliveryServiceOptions DeliveryOptionsOf<TDbContext>(BusOutboxDeliveryService<TDbContext> service)
        where TDbContext : DbContext
    {
        var field = typeof(BusOutboxDeliveryService<TDbContext>).GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.That(field, Is.Not.Null, "BusOutboxDeliveryService<TDbContext> no longer keeps its options in _options, update this test");

        return (OutboxDeliveryServiceOptions)field.GetValue(service);
    }

    /// <summary>
    /// How long a delivery service waiting on <paramref name="notification" /> waits before it polls again when nothing is saved
    /// </summary>
    static TimeSpan QueryDelayOf(IBusOutboxNotification notification)
    {
        Assert.That(notification, Is.InstanceOf<BusOutboxNotification>());

        var field = typeof(BusOutboxNotification).GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.That(field, Is.Not.Null, "BusOutboxNotification no longer keeps its options in _options, update this test");

        return ((IOptions<OutboxDeliveryServiceOptions>)field.GetValue(notification)).Value.QueryDelay;
    }

    /// <summary>
    /// The descriptors <paramref name="after" /> has beyond <paramref name="before" />, and the descriptors of <paramref name="before" /> it no longer has
    /// </summary>
    static (List<ServiceDescriptor> Added, List<ServiceDescriptor> Removed) Difference(IServiceCollection before, IServiceCollection after)
    {
        List<ServiceDescriptor> removed = before.ToList();
        List<ServiceDescriptor> added = [];

        foreach (var descriptor in after)
        {
            var description = Describe(descriptor);
            var index = removed.FindIndex(x => Describe(x) == description);
            if (index >= 0)
                removed.RemoveAt(index);
            else
                added.Add(descriptor);
        }

        return (added, removed);
    }

    static string Describe(IEnumerable<ServiceDescriptor> descriptors)
    {
        return string.Join("; ", descriptors.Select(Describe));
    }

    static string Describe(ServiceDescriptor descriptor)
    {
        if (descriptor.IsKeyedService)
        {
            var keyedImplementation = descriptor.KeyedImplementationType != null ? TypeName(descriptor.KeyedImplementationType) : "keyed instance or factory";
            return $"{descriptor.Lifetime} {TypeName(descriptor.ServiceType)} [{descriptor.ServiceKey}] -> {keyedImplementation}";
        }

        string implementation;
        if (descriptor.ImplementationType != null)
            implementation = TypeName(descriptor.ImplementationType);
        else if (descriptor.ImplementationInstance != null)
        {
            var instanceType = descriptor.ImplementationInstance.GetType();
            var name = instanceType.IsGenericType && instanceType.GetGenericTypeDefinition() == typeof(ConfigureNamedOptions<>)
                ? $"(\"{instanceType.GetProperty("Name")?.GetValue(descriptor.ImplementationInstance)}\")"
                : "";

            implementation = $"instance {TypeName(instanceType)}{name}";
        }
        else
            implementation = "factory";

        return $"{descriptor.Lifetime} {TypeName(descriptor.ServiceType)} -> {implementation}";
    }

    static string TypeName(Type type)
    {
        if (!type.IsGenericType)
            return type.Name;

        return $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
    }
}


/// <summary>
/// Capture and delivery through the bus outbox of typed buses, against SQL Server. Each DbContext has its own database.
/// </summary>
public class Delivering_the_bus_outbox_of_a_typed_bus
{
    [OneTimeSetUp]
    public async Task Create_the_databases()
    {
        await TypedOutbox.RecreateDatabase<FirstOutboxDbContext>(TypedOutbox.UseSqlServer<FirstOutboxDbContext>);
        await TypedOutbox.RecreateDatabase<SecondOutboxDbContext>(TypedOutbox.UseSqlServer<SecondOutboxDbContext>);
        await TypedOutbox.RecreateDatabase<DefaultOutboxDbContext>(TypedOutbox.UseSqlServer<DefaultOutboxDbContext>);
    }

    [SetUp]
    public async Task Clear_the_outboxes()
    {
        await TypedOutbox.ClearOutbox<FirstOutboxDbContext>(TypedOutbox.UseSqlServer<FirstOutboxDbContext>);
        await TypedOutbox.ClearOutbox<SecondOutboxDbContext>(TypedOutbox.UseSqlServer<SecondOutboxDbContext>);
        await TypedOutbox.ClearOutbox<DefaultOutboxDbContext>(TypedOutbox.UseSqlServer<DefaultOutboxDbContext>);
    }

    [Test]
    public async Task Should_deliver_a_publish_and_a_send_through_the_typed_bus_after_saving()
    {
        await using var host = await TypedOutboxHost.Start(FirstBusOnlyServices(TypedOutbox.QueryDelay));

        Guid publishedId;
        Guid sentId;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);
            sentId = await TypedOutbox.SendThrough<IFirstBus>(scope.ServiceProvider, TypedOutbox.FirstHost);

            TypedOutbox.AssertCaptured(dbContext, TypedOutbox.FirstHost, publishedId, sentId);

            await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.NegativeWindow);
            Assert.That(host.Deliveries.All, Is.Empty, "nothing is consumed before SaveChanges");

            await dbContext.SaveChangesAsync();
        }

        await host.Deliveries.AssertDeliveredBy(publishedId, nameof(IFirstBus), TypedOutbox.FirstHost);
        await host.Deliveries.AssertDeliveredBy(sentId, nameof(IFirstBus), TypedOutbox.FirstHost);

        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);

        Assert.That(host.Deliveries.All, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Should_deliver_through_a_typed_bus_registered_with_its_own_bus_instance()
    {
        var services = TypedOutbox.CreateServices().AddSqlServerStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus, FirstBusInstance>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
            {
                o.QueryDelay = TypedOutbox.QueryDelay;
                o.UseBusOutbox();
            });
        });

        await using var host = await TypedOutboxHost.Start(services);

        Assert.That(host.Provider.GetRequiredService<IFirstBus>(), Is.TypeOf<FirstBusInstance>());

        Guid publishedId;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);

            TypedOutbox.AssertCaptured(dbContext, TypedOutbox.FirstHost, publishedId);

            await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.NegativeWindow);

            await dbContext.SaveChangesAsync();
        }

        await host.Deliveries.AssertDeliveredBy(publishedId, nameof(IFirstBus), TypedOutbox.FirstHost);

        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);
    }

    [Test]
    public async Task Should_not_deliver_when_the_changes_are_not_saved()
    {
        await using var host = await TypedOutboxHost.Start(FirstBusOnlyServices(TypedOutbox.QueryDelay));

        Guid publishedId;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);
            var sentId = await TypedOutbox.SendThrough<IFirstBus>(scope.ServiceProvider, TypedOutbox.FirstHost);

            TypedOutbox.AssertCaptured(dbContext, TypedOutbox.FirstHost, publishedId, sentId);
        }

        await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.QueryDelay + TypedOutbox.NegativeWindow);

        Assert.That(host.Deliveries.All, Is.Empty, "nothing is delivered without SaveChanges");
        Assert.That(await TypedOutbox.CountOutboxRows<FirstOutboxDbContext>(host.Provider), Is.Zero, "nothing is saved without SaveChanges");
    }

    [Test]
    public async Task Should_not_deliver_when_the_transaction_is_rolled_back()
    {
        await using var host = await TypedOutboxHost.Start(FirstBusOnlyServices(TypedOutbox.QueryDelay));

        Guid publishedId;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            await using var transaction = await dbContext.Database.BeginTransactionAsync();

            publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);
            await TypedOutbox.SendThrough<IFirstBus>(scope.ServiceProvider, TypedOutbox.FirstHost);

            await dbContext.SaveChangesAsync();

            Assert.That(await dbContext.Set<OutboxMessage>().CountAsync(), Is.EqualTo(2), "the transaction holds both messages before the rollback");

            await transaction.RollbackAsync();
        }

        await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.QueryDelay + TypedOutbox.NegativeWindow);

        Assert.That(host.Deliveries.All, Is.Empty, "nothing is delivered after a rollback");
        Assert.That(await TypedOutbox.CountOutboxRows<FirstOutboxDbContext>(host.Provider), Is.Zero, "nothing remains after a rollback");
    }

    [Test]
    public async Task Should_wake_the_typed_delivery_service_when_the_changes_are_saved()
    {
        var services = FirstBusOnlyServices(TypedOutbox.WakeQueryDelay);

        await using var host = await TypedOutboxHost.Start(services);

        var notification = TypedOutbox.TypedNotification<IFirstBus, FirstOutboxDbContext>(services, host.Provider);
        var worker = host.Provider.GetServices<IHostedService>().OfType<BusOutboxDeliveryService<IFirstBus, FirstOutboxDbContext>>().Single();

        Assert.That(TypedOutbox.NotificationOf(worker), Is.SameAs(notification), "the typed delivery service waits on the typed notification");

        Guid publishedId;
        Task wait;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);

            wait = notification.WaitForDelivery(CancellationToken.None);

            await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.NegativeWindow);

            Assert.That(wait.IsCompleted, Is.False, "the typed notification was signalled before the changes were saved");

            await dbContext.SaveChangesAsync();
        }

        Assert.That(await Task.WhenAny(wait, Task.Delay(TypedOutbox.WakeTimeout)), Is.SameAs(wait),
            "saving the changes of the typed bus scope did not signal the typed notification");

        await host.Deliveries.AssertDeliveredBy(publishedId, nameof(IFirstBus), TypedOutbox.FirstHost,
            TypedOutbox.WakeQueryDelay + TypedOutbox.WakeTimeout);
    }

    [Test]
    public async Task Should_poll_the_typed_outbox_with_the_query_delay_of_the_typed_bus()
    {
        var unnamedQueryDelay = TimeSpan.FromMinutes(5);

        var services = FirstBusOnlyServices(TypedOutbox.QueryDelay);

        // the unnamed options belong to the default bus, so a typed delivery service polling with them would not poll again during this test
        services.AddOptions<OutboxDeliveryServiceOptions>().Configure(options => options.QueryDelay = unnamedQueryDelay);

        await using var host = await TypedOutboxHost.Start(services);

        var monitor = host.Provider.GetRequiredService<IOptionsMonitor<OutboxDeliveryServiceOptions>>();

        Assert.Multiple(() =>
        {
            Assert.That(monitor.Get(Options.DefaultName).QueryDelay, Is.EqualTo(unnamedQueryDelay));
            Assert.That(monitor.Get(TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>()).QueryDelay, Is.EqualTo(TypedOutbox.QueryDelay));
        });

        // the scope stays open until the message is delivered: the scoped context signals the notification when the scope is disposed,
        // or when it captures a message after SaveChanges, but SaveChanges itself does not signal it
        await using var scope = host.Provider.CreateAsyncScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

        var publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);

        // also lets the delivery service finish its first sweep and wait on its notification
        await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.NegativeWindow);

        await dbContext.SaveChangesAsync();

        // only the next poll, after the named QueryDelay, can find the saved message
        await host.Deliveries.AssertDeliveredBy(publishedId, nameof(IFirstBus), TypedOutbox.FirstHost, TypedOutbox.QueryDelay + TypedOutbox.WakeTimeout);
    }

    [Test]
    public async Task Should_capture_and_deliver_each_typed_bus_through_its_own_store()
    {
        var services = TypedOutbox.CreateServices()
            .AddSqlServerStore<FirstOutboxDbContext>()
            .AddSqlServerStore<SecondOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
            {
                o.QueryDelay = TypedOutbox.QueryDelay;
                o.UseBusOutbox(bo => bo.MessageDeliveryLimit = 7);
            });
        });

        services.AddMessageTransit<ISecondBus>(x =>
        {
            x.UseTestTransport<SecondBusConsumer>(TypedOutbox.SecondHost);
            x.AddEntityFrameworkOutbox<SecondOutboxDbContext>(o =>
            {
                o.QueryDelay = TypedOutbox.QueryDelay * 2;
                o.UseBusOutbox(bo => bo.MessageDeliveryLimit = 3);
            });
        });

        await using var host = await TypedOutboxHost.Start(services);

        Guid firstPublished;
        Guid firstSent;
        Guid secondPublished;
        Guid secondSent;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var firstDbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();
            var secondDbContext = scope.ServiceProvider.GetRequiredService<SecondOutboxDbContext>();

            firstPublished = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);
            secondPublished = await TypedOutbox.PublishThrough<ISecondBus>(scope.ServiceProvider);
            firstSent = await TypedOutbox.SendThrough<IFirstBus>(scope.ServiceProvider, TypedOutbox.FirstHost);
            secondSent = await TypedOutbox.SendThrough<ISecondBus>(scope.ServiceProvider, TypedOutbox.SecondHost);

            TypedOutbox.AssertCaptured(firstDbContext, TypedOutbox.FirstHost, firstPublished, firstSent);
            TypedOutbox.AssertCaptured(secondDbContext, TypedOutbox.SecondHost, secondPublished, secondSent);

            await host.Deliveries.AssertNotDelivered(firstPublished, TypedOutbox.NegativeWindow);
            Assert.That(host.Deliveries.All, Is.Empty, "nothing is consumed before SaveChanges");

            await firstDbContext.SaveChangesAsync();
            await secondDbContext.SaveChangesAsync();
        }

        await host.Deliveries.AssertDeliveredBy(firstPublished, nameof(IFirstBus), TypedOutbox.FirstHost);
        await host.Deliveries.AssertDeliveredBy(firstSent, nameof(IFirstBus), TypedOutbox.FirstHost);
        await host.Deliveries.AssertDeliveredBy(secondPublished, nameof(ISecondBus), TypedOutbox.SecondHost);
        await host.Deliveries.AssertDeliveredBy(secondSent, nameof(ISecondBus), TypedOutbox.SecondHost);

        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);
        await TypedOutbox.AssertDrained<SecondOutboxDbContext>(host.Provider);

        // a delivery service reading the other bus's store would deliver a second copy through the wrong bus
        await Task.Delay(TypedOutbox.NegativeWindow);

        Assert.That(host.Deliveries.All, Has.Count.EqualTo(4), "each message is delivered once, by its own bus");

        var monitor = host.Provider.GetRequiredService<IOptionsMonitor<OutboxDeliveryServiceOptions>>();

        Assert.Multiple(() =>
        {
            Assert.That(monitor.Get(TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>()).MessageDeliveryLimit, Is.EqualTo(7));
            Assert.That(monitor.Get(TypedOutbox.OptionsName<IFirstBus, FirstOutboxDbContext>()).QueryDelay, Is.EqualTo(TypedOutbox.QueryDelay));
            Assert.That(monitor.Get(TypedOutbox.OptionsName<ISecondBus, SecondOutboxDbContext>()).MessageDeliveryLimit, Is.EqualTo(3));
            Assert.That(monitor.Get(TypedOutbox.OptionsName<ISecondBus, SecondOutboxDbContext>()).QueryDelay, Is.EqualTo(TypedOutbox.QueryDelay * 2));
        });
    }

    [TestCase(RegistrationOrder.DefaultBusFirst)]
    [TestCase(RegistrationOrder.TypedBusFirst)]
    public async Task Should_not_capture_default_bus_messages_when_only_the_typed_bus_uses_the_outbox(RegistrationOrder order)
    {
        var services = TypedOutbox.CreateServices().AddSqlServerStore<FirstOutboxDbContext>();

        TypedOutbox.AddBuses(services, order,
            x => x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost),
            x =>
            {
                x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
                x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
                {
                    o.QueryDelay = TypedOutbox.QueryDelay;
                    o.UseBusOutbox();
                });
            });

        await using var host = await TypedOutboxHost.Start(services);

        Guid defaultPublished;
        Guid typedPublished;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            defaultPublished = await TypedOutbox.PublishThroughDefaultBus(scope.ServiceProvider);

            await host.Deliveries.AssertDeliveredBy(defaultPublished, nameof(IBus), TypedOutbox.DefaultHost);
            TypedOutbox.AssertNothingCaptured(dbContext);

            typedPublished = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);

            TypedOutbox.AssertCaptured(dbContext, TypedOutbox.FirstHost, typedPublished);
            await host.Deliveries.AssertNotDelivered(typedPublished, TypedOutbox.NegativeWindow);

            await dbContext.SaveChangesAsync();
        }

        await host.Deliveries.AssertDeliveredBy(typedPublished, nameof(IFirstBus), TypedOutbox.FirstHost);
        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);

        Assert.That(host.Deliveries.All.Select(x => x.MessageId), Is.EquivalentTo(new[] { defaultPublished, typedPublished }));
    }

    [TestCase(RegistrationOrder.DefaultBusFirst)]
    [TestCase(RegistrationOrder.TypedBusFirst)]
    public async Task Should_capture_and_deliver_the_default_and_the_typed_bus_through_their_own_store(RegistrationOrder order)
    {
        await using var host = await TypedOutboxHost.Start(DefaultAndFirstBusServices(order, TypedOutbox.QueryDelay));

        Guid defaultPublished;
        Guid typedPublished;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var defaultDbContext = scope.ServiceProvider.GetRequiredService<DefaultOutboxDbContext>();
            var firstDbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            defaultPublished = await TypedOutbox.PublishThroughDefaultBus(scope.ServiceProvider);
            typedPublished = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);

            TypedOutbox.AssertCaptured(defaultDbContext, TypedOutbox.DefaultHost, defaultPublished);
            TypedOutbox.AssertCaptured(firstDbContext, TypedOutbox.FirstHost, typedPublished);

            await host.Deliveries.AssertNotDelivered(defaultPublished, TypedOutbox.NegativeWindow);
            Assert.That(host.Deliveries.All, Is.Empty, "nothing is consumed before SaveChanges");

            await defaultDbContext.SaveChangesAsync();
            await firstDbContext.SaveChangesAsync();
        }

        await host.Deliveries.AssertDeliveredBy(defaultPublished, nameof(IBus), TypedOutbox.DefaultHost);
        await host.Deliveries.AssertDeliveredBy(typedPublished, nameof(IFirstBus), TypedOutbox.FirstHost);

        await TypedOutbox.AssertDrained<DefaultOutboxDbContext>(host.Provider);
        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);

        await Task.Delay(TypedOutbox.NegativeWindow);

        Assert.That(host.Deliveries.All, Has.Count.EqualTo(2), "each message is delivered once, by its own bus");
    }

    [TestCase(RegistrationOrder.DefaultBusFirst)]
    [TestCase(RegistrationOrder.TypedBusFirst)]
    public async Task Should_wake_the_delivery_service_of_each_bus_through_its_own_notification(RegistrationOrder order)
    {
        var services = DefaultAndFirstBusServices(order, TypedOutbox.WakeQueryDelay);

        await using var host = await TypedOutboxHost.Start(services);

        var typedNotification = TypedOutbox.TypedNotification<IFirstBus, FirstOutboxDbContext>(services, host.Provider);
        var defaultNotification = host.Provider.GetRequiredService<IBusOutboxNotification>();

        Assert.That(typedNotification, Is.Not.SameAs(defaultNotification));

        Guid typedPublished;
        Task typedWait = typedNotification.WaitForDelivery(CancellationToken.None);
        Task defaultWait = defaultNotification.WaitForDelivery(CancellationToken.None);

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var firstDbContext = scope.ServiceProvider.GetRequiredService<FirstOutboxDbContext>();

            typedPublished = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);

            await host.Deliveries.AssertNotDelivered(typedPublished, TypedOutbox.NegativeWindow);

            await firstDbContext.SaveChangesAsync();
        }

        Assert.That(await Task.WhenAny(typedWait, Task.Delay(TypedOutbox.WakeTimeout)), Is.SameAs(typedWait),
            "saving the typed bus changes did not signal the typed notification");
        Assert.That(defaultWait.IsCompleted, Is.False, "saving the typed bus changes signalled the default bus notification");

        await host.Deliveries.AssertDeliveredBy(typedPublished, nameof(IFirstBus), TypedOutbox.FirstHost,
            TypedOutbox.WakeQueryDelay + TypedOutbox.WakeTimeout);

        Guid defaultPublished;
        typedWait = typedNotification.WaitForDelivery(CancellationToken.None);
        defaultWait = defaultNotification.WaitForDelivery(CancellationToken.None);

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var defaultDbContext = scope.ServiceProvider.GetRequiredService<DefaultOutboxDbContext>();

            defaultPublished = await TypedOutbox.PublishThroughDefaultBus(scope.ServiceProvider);

            await host.Deliveries.AssertNotDelivered(defaultPublished, TypedOutbox.NegativeWindow);

            await defaultDbContext.SaveChangesAsync();
        }

        Assert.That(await Task.WhenAny(defaultWait, Task.Delay(TypedOutbox.WakeTimeout)), Is.SameAs(defaultWait),
            "saving the default bus changes did not signal the default bus notification");
        Assert.That(typedWait.IsCompleted, Is.False, "saving the default bus changes signalled the typed notification");

        await host.Deliveries.AssertDeliveredBy(defaultPublished, nameof(IBus), TypedOutbox.DefaultHost, TypedOutbox.WakeQueryDelay + TypedOutbox.WakeTimeout);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Should_publish_through_the_consume_context_in_a_consumer_of_the_typed_bus(bool endpointOutbox)
    {
        var services = TypedOutbox.CreateServices().AddSqlServerStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.AddConsumer<FirstBusConsumer>();
            x.AddConsumer<RelayThroughFirstBusConsumer>();
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
            {
                o.QueryDelay = TypedOutbox.QueryDelay;
                o.UseBusOutbox();
            });

            x.UsingInMemory((context, cfg) =>
            {
                cfg.Host(new Uri($"loopback://{TypedOutbox.FirstHost}/"));

                cfg.ReceiveEndpoint(TypedOutbox.QueueName(TypedOutbox.FirstHost), e => e.ConfigureConsumer<FirstBusConsumer>(context));
                cfg.ReceiveEndpoint(TypedOutbox.RelayQueueName, e =>
                {
                    if (endpointOutbox)
                        e.UseEntityFrameworkOutbox<FirstOutboxDbContext>(context);

                    e.ConfigureConsumer<RelayThroughFirstBusConsumer>(context);
                });
            });
        });

        await using var host = await TypedOutboxHost.Start(services);

        var id = NewId.NextGuid();

        await host.Provider.GetRequiredService<IFirstBus>().Publish(new TypedOutboxTrigger { Id = id });

        var relay = await host.Provider.GetRequiredService<TypedOutboxRelays>().Relayed(id, TypedOutbox.DeliveryTimeout);

        Assert.Multiple(() =>
        {
            Assert.That(relay.ScopedContextType, Is.EqualTo(typeof(ConsumeContextScopedBusContext)),
                "a consumer of the typed bus publishes through its consume context, not through the bus outbox");
            Assert.That(relay.TrackedOutboxMessages, Is.EqualTo(endpointOutbox ? 1 : 0),
                "only the outbox of the receive endpoint stores the message with the DbContext");
            Assert.That(relay.DeliveredBeforeCompletion, Is.EqualTo(!endpointOutbox),
                "the outbox of the receive endpoint holds the message until the consumer completes; without it the message is sent at once");
        });

        await host.Deliveries.AssertDeliveredBy(id, nameof(IFirstBus), TypedOutbox.FirstHost);
        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);

        await Task.Delay(TypedOutbox.NegativeWindow);

        Assert.That(host.Deliveries.All, Has.Count.EqualTo(1), "the message is delivered once");
    }

    [Test]
    public async Task Should_capture_a_publish_through_the_typed_bus_in_a_consumer_of_another_bus()
    {
        var services = TypedOutbox.CreateServices().AddSqlServerStore<FirstOutboxDbContext>();

        services.AddMessageTransit(x =>
        {
            x.AddConsumer<RelayThroughFirstBusConsumer>();

            x.UsingInMemory((context, cfg) =>
            {
                cfg.Host(new Uri($"loopback://{TypedOutbox.DefaultHost}/"));

                cfg.ReceiveEndpoint(TypedOutbox.RelayQueueName, e => e.ConfigureConsumer<RelayThroughFirstBusConsumer>(context));
            });
        });

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
            {
                o.QueryDelay = TypedOutbox.QueryDelay;
                o.UseBusOutbox();
            });
        });

        await using var host = await TypedOutboxHost.Start(services);

        var id = NewId.NextGuid();

        await host.Provider.GetRequiredService<IBus>().Publish(new TypedOutboxTrigger
        {
            Id = id,
            SaveChanges = true
        });

        var relay = await host.Provider.GetRequiredService<TypedOutboxRelays>().Relayed(id, TypedOutbox.DeliveryTimeout);

        Assert.Multiple(() =>
        {
            Assert.That(relay.ScopedContextType, Is.EqualTo(typeof(EntityFrameworkConsumeContextScopedBusContext<IFirstBus, FirstOutboxDbContext>)),
                "a consumer of another bus publishes through the bus outbox of the typed bus");
            Assert.That(relay.TrackedOutboxMessages, Is.EqualTo(1), "the message is stored with the DbContext of the typed bus");
            Assert.That(relay.DeliveredBeforeCompletion, Is.False, "the message is not sent before the consumer saves the changes");
        });

        await host.Deliveries.AssertDeliveredBy(id, nameof(IFirstBus), TypedOutbox.FirstHost);

        Assert.That(host.Deliveries.All.Single(x => x.MessageId == id).ConversationId, Is.EqualTo(relay.ConversationId),
            "the message continues the conversation of the consumed message");

        await TypedOutbox.AssertDrained<FirstOutboxDbContext>(host.Provider);
    }

    static IServiceCollection FirstBusOnlyServices(TimeSpan queryDelay)
    {
        var services = TypedOutbox.CreateServices().AddSqlServerStore<FirstOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
            {
                o.QueryDelay = queryDelay;
                o.UseBusOutbox();
            });
        });

        return services;
    }

    static IServiceCollection DefaultAndFirstBusServices(RegistrationOrder order, TimeSpan queryDelay)
    {
        var services = TypedOutbox.CreateServices()
            .AddSqlServerStore<DefaultOutboxDbContext>()
            .AddSqlServerStore<FirstOutboxDbContext>();

        TypedOutbox.AddBuses(services, order,
            x =>
            {
                x.UseTestTransport<DefaultBusConsumer>(TypedOutbox.DefaultHost);
                x.AddEntityFrameworkOutbox<DefaultOutboxDbContext>(o =>
                {
                    o.QueryDelay = queryDelay;
                    o.UseBusOutbox();
                });
            },
            x =>
            {
                x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
                x.AddEntityFrameworkOutbox<FirstOutboxDbContext>(o =>
                {
                    o.QueryDelay = queryDelay;
                    o.UseBusOutbox();
                });
            });

        return services;
    }
}


/// <summary>
/// Capture and delivery through the bus outbox of a typed bus, against PostgreSQL
/// </summary>
public class Delivering_the_bus_outbox_of_a_typed_bus_on_PostgreSQL
{
    [OneTimeSetUp]
    public Task Create_the_database()
    {
        return TypedOutbox.RecreateDatabase<PostgresOutboxDbContext>(TypedOutbox.UsePostgres<PostgresOutboxDbContext>);
    }

    [SetUp]
    public Task Clear_the_outbox()
    {
        return TypedOutbox.ClearOutbox<PostgresOutboxDbContext>(TypedOutbox.UsePostgres<PostgresOutboxDbContext>);
    }

    [Test]
    public async Task Should_deliver_a_publish_and_a_send_through_the_typed_bus_after_saving()
    {
        var services = TypedOutbox.CreateServices().AddPostgresStore<PostgresOutboxDbContext>();

        services.AddMessageTransit<IFirstBus>(x =>
        {
            x.UseTestTransport<FirstBusConsumer>(TypedOutbox.FirstHost);
            x.AddEntityFrameworkOutbox<PostgresOutboxDbContext>(o =>
            {
                o.QueryDelay = TypedOutbox.QueryDelay;
                o.UsePostgres();
                o.UseBusOutbox();
            });
        });

        await using var host = await TypedOutboxHost.Start(services);

        Guid publishedId;
        Guid sentId;

        await using (var scope = host.Provider.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<PostgresOutboxDbContext>();

            Assert.That(dbContext.Database.ProviderName, Is.EqualTo("Npgsql.EntityFrameworkCore.PostgreSQL"));

            publishedId = await TypedOutbox.PublishThrough<IFirstBus>(scope.ServiceProvider);
            sentId = await TypedOutbox.SendThrough<IFirstBus>(scope.ServiceProvider, TypedOutbox.FirstHost);

            TypedOutbox.AssertCaptured(dbContext, TypedOutbox.FirstHost, publishedId, sentId);

            await host.Deliveries.AssertNotDelivered(publishedId, TypedOutbox.NegativeWindow);
            Assert.That(host.Deliveries.All, Is.Empty, "nothing is consumed before SaveChanges");

            await dbContext.SaveChangesAsync();
        }

        await host.Deliveries.AssertDeliveredBy(publishedId, nameof(IFirstBus), TypedOutbox.FirstHost);
        await host.Deliveries.AssertDeliveredBy(sentId, nameof(IFirstBus), TypedOutbox.FirstHost);

        await TypedOutbox.AssertDrained<PostgresOutboxDbContext>(host.Provider);

        Assert.That(host.Deliveries.All, Has.Count.EqualTo(2));
    }
}
