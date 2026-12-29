namespace MessageTransit.RabbitMqTransport.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Agents;
using MessageTransit.Middleware;
using MessageTransit.RabbitMqTransport.Configuration;
using MessageTransit.RabbitMqTransport.Topology;
using MessageTransit.Testing.Containers;
using NUnit.Framework;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;


[TestFixture]
public class Losing_a_connection_or_channel
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    IRabbitMqHostConfiguration _hostConfiguration;
    Supervisor _supervisor;

    [Test]
    public async Task Should_stop_a_connection_that_closed_before_the_shutdown_handler_was_attached()
    {
        var factory = new ConnectionContextFactory(_hostConfiguration);

        IPipeContextAgent<ConnectionContext> agent = await CreateContext(factory, context => context.Connection.CloseAsync());

        Assert.That(async () => await agent.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_stop_a_channel_that_closed_before_the_shutdown_handler_was_attached()
    {
        var factory = new ChannelContextFactory(_hostConfiguration.ConnectionContextSupervisor, null);

        IPipeContextAgent<ChannelContext> agent = await CreateContext(factory, context => context.Channel.CloseAsync());

        Assert.That(async () => await agent.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_stop_a_channel_that_closed_while_the_shutdown_handler_was_being_attached()
    {
        // the client reads the state and then adds the handler, so it reports nothing when the channel closes between the two
        var channel = Stub.Of<IChannel>(new()
        {
            ["add_ChannelShutdownAsync"] = _ => null,
            ["get_IsClosed"] = _ => true,
            ["get_CloseReason"] = _ => new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "CONNECTION_FORCED"),
            ["DisposeAsync"] = _ => ValueTask.CompletedTask
        });

        var connectionContext = Stub.Of<ConnectionContext>(new()
        {
            ["get_Connection"] = _ => Stub.Of<IConnection>(new() { ["add_ConnectionShutdownAsync"] = _ => null }),
            ["get_CancellationToken"] = _ => CancellationToken.None
        });

        var creatingConnectionContext = Stub.Of<ConnectionContext>(new()
        {
            [nameof(ConnectionContext.CreateChannelContext)] = args =>
                Task.FromResult<ChannelContext>(new RabbitMqChannelContext(connectionContext, channel, (IAgent)args[0], CancellationToken.None))
        });

        var connectionSupervisor = Stub.Of<IConnectionContextSupervisor>(new()
        {
            ["Send"] = args => ((IPipe<ConnectionContext>)args[0]).Send(creatingConnectionContext)
        });

        IPipeContextAgent<ChannelContext> agent = new ChannelContextFactory(connectionSupervisor, null).CreateContext(_supervisor);
        await agent.Context;

        Assert.That(async () => await agent.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public void Should_stop_a_consumer_when_the_channel_closes_during_shutdown_registration()
    {
        var closed = false;
        var reason = new ShutdownEventArgs(ShutdownInitiator.Peer, 404, "Channel closed");
        var channel = Stub.Of<IChannel>(new()
        {
            ["add_ChannelShutdownAsync"] = _ => closed = true,
            ["remove_ChannelShutdownAsync"] = _ => null,
            ["get_IsClosed"] = _ => closed,
            ["get_CloseReason"] = _ => closed ? reason : null
        });
        var connection = new RabbitMqConnectionContext(Stub.Of<IConnection>(new()), _hostConfiguration, "consumer", CancellationToken.None);
        var consumer = CreateConsumer(new RabbitMqChannelContext(connection, channel, new Agent(), CancellationToken.None));

        Assert.That(async () => await consumer.Ready.WaitAsync(Timeout), Throws.TypeOf<OperationInterruptedException>()
            .With.Property(nameof(OperationInterruptedException.ShutdownReason)).SameAs(reason));
        Assert.That(async () => await consumer.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_not_keep_a_consumer_waiting_when_the_channel_closes_before_the_consumer_is_ready()
    {
        var consumer = await CloseChannelBeforeConsumerIsReady();

        Assert.That(async () => await consumer.Ready.WaitAsync(Timeout), Throws.TypeOf<OperationInterruptedException>());
        Assert.That(async () => await consumer.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_not_keep_a_consumer_waiting_when_the_channel_is_already_closed()
    {
        var channelContext = await CreateChannelContext();

        await channelContext.Channel.CloseAsync();

        var consumer = CreateConsumer(channelContext);

        Assert.That(async () => await consumer.Ready.WaitAsync(Timeout), Throws.TypeOf<OperationInterruptedException>());
        Assert.That(async () => await consumer.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_not_leave_an_unobserved_exception_when_nothing_waits_for_the_consumer()
    {
        const string closeText = "Nothing waits for this consumer";

        var unobserved = new ConcurrentQueue<AggregateException>();

        void OnUnobserved(object sender, UnobservedTaskExceptionEventArgs args)
        {
            unobserved.Enqueue(args.Exception);
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await CloseChannelBeforeConsumerIsReady(closeText);

            for (var i = 0; i < 5; i++)
            {
                await Task.Delay(100);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        Assert.That(unobserved.SelectMany(x => x.InnerExceptions).OfType<OperationInterruptedException>()
            .Where(x => x.ShutdownReason?.ReplyText == closeText), Is.Empty);
    }

    [Test]
    public async Task Should_report_a_publish_on_a_disposed_channel_as_a_connection_failure()
    {
        var context = await CreateChannelContext();

        await context.Channel.DisposeAsync();

        Assert.That(async () => await Publish(context, CancellationToken.None), Throws.TypeOf<RabbitMqConnectionException>());
    }

    [Test]
    public async Task Should_report_a_publish_canceled_on_a_closed_channel_as_a_connection_failure()
    {
        var context = await CreateChannelContext();

        await context.Channel.CloseAsync();

        Assert.That(async () => await Publish(context, new CancellationToken(true)), Throws.TypeOf<RabbitMqConnectionException>());
    }

    [Test]
    public async Task Should_report_a_publish_canceled_by_the_client_as_a_connection_failure()
    {
        var channelContext = await CreateChannelContext();
        var channel = Stub.Of<IChannel>(new()
        {
            ["get_IsClosed"] = _ => false,
            ["get_CloseReason"] = _ => null,
            [nameof(IChannel.BasicPublishAsync)] = _ => ValueTask.FromException(new OperationCanceledException())
        });
        var context = new RabbitMqChannelContext(channelContext.ConnectionContext, channel, new Agent(), CancellationToken.None);

        Assert.That(async () => await Publish(context, CancellationToken.None), Throws.TypeOf<RabbitMqConnectionException>());
    }

    [Test]
    public async Task Should_keep_a_cancellation_requested_by_the_caller()
    {
        var context = await CreateChannelContext();

        Assert.That(async () => await Publish(context, new CancellationToken(true)), Throws.InstanceOf<OperationCanceledException>());
    }

    [SetUp]
    public void Configure_the_host()
    {
        var busConfiguration = new RabbitMqBusConfiguration(new RabbitMqTopologyConfiguration(RabbitMqBusFactory.CreateMessageTopology()));

        LogContext.ConfigureCurrentLogContext();

        _hostConfiguration = busConfiguration.HostConfiguration;
        _hostConfiguration.LogContext = LogContext.Current;
        _supervisor = new Supervisor();
    }

    [TearDown]
    public async Task Close_the_connection()
    {
        await _supervisor.Stop("The test completed");
        await _hostConfiguration.ConnectionContextSupervisor.Stop("The test completed");
    }

    /// <summary>
    /// Creates a context and closes it before the factory attaches its handlers. The factory attaches them in a continuation on the scheduler
    /// that called it, and an exclusive scheduler starts that continuation only after the current task ends.
    /// </summary>
    Task<IPipeContextAgent<TContext>> CreateContext<TContext>(IPipeContextFactory<TContext> factory, Func<TContext, Task> close)
        where TContext : class, PipeContext
    {
        return Task.Factory.StartNew(() =>
        {
            IPipeContextAgent<TContext> agent = factory.CreateContext(_supervisor);

            close(agent.Context.GetAwaiter().GetResult()).GetAwaiter().GetResult();

            return agent;
        }, CancellationToken.None, TaskCreationOptions.None, new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);
    }

    /// <summary>
    /// Creates a channel that nothing disposes when it closes
    /// </summary>
    async Task<ChannelContext> CreateChannelContext()
    {
        var connectionContext = await new ConnectionContextFactory(_hostConfiguration).CreateContext(_supervisor).Context;

        return await connectionContext.CreateChannelContext(new Agent(), null, CancellationToken.None);
    }

    RabbitMqBasicConsumer CreateConsumer(ChannelContext channelContext)
    {
        var endpointConfiguration = _hostConfiguration.CreateReceiveEndpointConfiguration("lost-channel");
        channelContext.GetOrAddPayload(() => endpointConfiguration.Settings);

        return new RabbitMqBasicConsumer(channelContext, (RabbitMqReceiveEndpointContext)endpointConfiguration.CreateReceiveEndpointContext());
    }

    async Task<RabbitMqBasicConsumer> CloseChannelBeforeConsumerIsReady(string closeText = "Closed by the test")
    {
        var channelContext = await CreateChannelContext();
        var consumer = CreateConsumer(channelContext);

        await channelContext.Channel.CloseAsync(200, closeText);

        return consumer;
    }

    static Task Publish(ChannelContext context, CancellationToken cancellationToken)
    {
        return context.BasicPublishAsync("amq.fanout", "", false, new BasicProperties(), [], true, cancellationToken);
    }


    public class Stub : DispatchProxy
    {
        Dictionary<string, Func<object[], object>> _members;

        public static T Of<T>(Dictionary<string, Func<object[], object>> members)
            where T : class
        {
            var stub = Create<T, Stub>();
            ((Stub)(object)stub)._members = members;

            return stub;
        }

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            return _members.TryGetValue(targetMethod.Name, out Func<object[], object> member)
                ? member(args)
                : throw new NotSupportedException(targetMethod.Name);
        }
    }
}


[TestFixture]
public class Losing_every_connection : RabbitMqTestFixture
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    readonly ConcurrentDictionary<int, TaskCompletionSource> _received = new();

    public Losing_every_connection()
        : base(inputQueueName: "losing_every_connection")
    {
    }

    [Test]
    public async Task Should_resume_publishing_and_consuming()
    {
        var observer = new ResumedObserver(InputQueueAddress);
        using var handle = Bus.ConnectReceiveEndpointObserver(observer);

        await SendAndReceive(0);

        for (var i = 1; i <= 3; i++)
        {
            await CloseConnections();

            Assert.That(await observer.Resumed.WaitAsync(Timeout), Is.True, "The consumer did not lose its connection and come back");

            await SendAndReceive(i);
        }
    }

    protected override void ConfigureRabbitMqReceiveEndpoint(IRabbitMqReceiveEndpointConfigurator configurator)
    {
        configurator.Handler<Numbered>(context =>
        {
            GetReceived(context.Message.Number).TrySetResult();

            return Task.CompletedTask;
        });
    }

    async Task SendAndReceive(int number)
    {
        using var timeout = new CancellationTokenSource(Timeout);

        await InputQueueSendEndpoint.Send(new Numbered { Number = number }, timeout.Token);

        await GetReceived(number).Task.WaitAsync(Timeout);
    }

    TaskCompletionSource GetReceived(int number)
    {
        return _received.GetOrAdd(number, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    static async Task CloseConnections()
    {
        var result = await TestRabbitMq.Server.Instance.ExecAsync(["rabbitmqctl", "close_all_connections", "--vhost", "test", "Closed by the test"]);

        Assert.That(result.ExitCode, Is.Zero, result.Stderr);
    }


    public class Numbered
    {
        public int Number { get; set; }
    }


    /// <summary>
    /// Reports each time the receive endpoint is ready again after it lost its connection
    /// </summary>
    class ResumedObserver(Uri inputAddress) : IReceiveEndpointObserver
    {
        volatile bool _completed;

        public SemaphoreSlim Resumed { get; } = new(0);

        public Task Ready(ReceiveEndpointReady ready)
        {
            if (ready.InputAddress == inputAddress && _completed)
            {
                _completed = false;
                Resumed.Release();
            }

            return Task.CompletedTask;
        }

        public Task Stopping(ReceiveEndpointStopping stopping)
        {
            return Task.CompletedTask;
        }

        public Task Completed(ReceiveEndpointCompleted completed)
        {
            if (completed.InputAddress == inputAddress)
                _completed = true;

            return Task.CompletedTask;
        }

        public Task Faulted(ReceiveEndpointFaulted faulted)
        {
            return Task.CompletedTask;
        }
    }
}
