namespace MessageTransit.RabbitMqTransport.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Agents;
using MessageTransit.Internals;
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
            ["get_Connection"] = _ => Stub.Of<IConnection>(new() { ["add_ConnectionShutdownAsync"] = _ => null, ["get_IsOpen"] = _ => true }),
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
    public async Task Should_retry_a_publish_on_a_disposed_channel()
    {
        var context = await CreateChannelContext();

        await context.Channel.DisposeAsync();

        Assert.That(async () => await Publish(context, CancellationToken.None),
            Throws.Exception.Matches<Exception>(_hostConfiguration.SendTransportRetryPolicy.IsHandled));
    }

    [Test]
    public async Task Should_retry_a_publish_when_the_client_can_no_longer_write_to_the_connection()
    {
        // the client reports a broken socket this way until it has closed the connection
        var context = await CreateChannelContext(ValueTask.FromException(new ChannelClosedException()));

        Assert.That(async () => await Publish(context, CancellationToken.None),
            Throws.Exception.Matches<Exception>(_hostConfiguration.SendTransportRetryPolicy.IsHandled));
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
        var context = await CreateChannelContext(ValueTask.FromException(new OperationCanceledException()));

        Assert.That(async () => await Publish(context, CancellationToken.None), Throws.TypeOf<RabbitMqConnectionException>());
    }

    [Test]
    public async Task Should_keep_a_cancellation_requested_by_the_caller()
    {
        var context = await CreateChannelContext();

        Assert.That(async () => await Publish(context, new CancellationToken(true)), Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    [Repeat(3)]
    public async Task Should_end_every_declaration_that_waits_for_the_channel()
    {
        Task[] tasks = await LoseConnectionDuring(20, context => context.ExchangeDeclarePassive("amq.fanout", CancellationToken.None));

        Assert.That(tasks.Count(x => !x.IsCompleted), Is.Zero, "Tasks that neither completed nor failed");
        Assert.That(tasks.Count(x => x.IsFaulted), Is.Positive, "Declarations that lost their channel");
    }

    [Test]
    [Repeat(3)]
    public async Task Should_end_every_publish_that_waits_for_the_channel()
    {
        Task[] tasks = await LoseConnectionDuring(3000, context => Publish(context, CancellationToken.None));

        AssertEveryPublishCompletedOrIsRetried(tasks);
    }

    [Test]
    public async Task Should_end_every_publish_that_waits_for_a_confirmation_when_the_channel_is_disposed_first()
    {
        var channelContext = await CreateChannelContext();

        // the client fails the pending publishes after it has called the shutdown handlers, unless the channel is disposed by then
        channelContext.Channel.ChannelShutdownAsync += async (_, _) => await ((IAsyncDisposable)channelContext).DisposeAsync();

        Task[] tasks = await LoseConnectionDuring(3000, channelContext, context => Publish(context, CancellationToken.None));

        AssertEveryPublishCompletedOrIsRetried(tasks);
    }

    [Test]
    public async Task Should_let_the_client_finish_closing_the_connection_while_a_consumer_is_running()
    {
        var configurator = new RabbitMqHostConfigurator(new Uri("rabbitmq://localhost/"));
        configurator.ContinuationTimeout(TimeSpan.FromSeconds(1));
        _hostConfiguration.Settings = configurator.Settings;

        IPipeContextAgent<ConnectionContext> agent = new ConnectionContextFactory(_hostConfiguration).CreateContext(_supervisor);
        var connectionContext = await agent.Context;

        await using var consumer = await BusyConsumer.Start(await connectionContext.CreateChannelContext(new Agent(), null, CancellationToken.None));

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nextChannel = await connectionContext.CreateChannel(null, CancellationToken.None);
        nextChannel.ChannelShutdownAsync += (_, _) =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        await Broker.CloseConnections("/");

        Assert.That(async () => await agent.Completed.WaitAsync(Timeout), Throws.Nothing, "The connection waited for the consumer");

        // longer than the client needs to dispose the connection
        await Task.Delay(TimeSpan.FromSeconds(3));
        consumer.Release();

        Assert.That(async () => await closed.Task.WaitAsync(Timeout), Throws.Nothing, "The client did not close the next channel");
    }

    [Test]
    public async Task Should_stop_a_shared_channel_while_a_consumer_is_running()
    {
        var connectionSupervisor = _hostConfiguration.ConnectionContextSupervisor;
        var consumerChannel = await new ChannelContextFactory(connectionSupervisor, null).CreateContext(_supervisor).Context;

        await using var consumer = await BusyConsumer.Start(consumerChannel);

        var factory = new SharedChannelContextFactory(new ChannelContextSupervisor(connectionSupervisor, null));
        IPipeContextAgent<ChannelContext> agent = factory.CreateContext(_supervisor);
        await agent.Context;

        await Broker.CloseConnections("/");

        Assert.That(async () => await agent.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_stop_a_shared_channel_when_the_application_closes_the_connection()
    {
        var factory = new SharedChannelContextFactory(new ChannelContextSupervisor(_hostConfiguration.ConnectionContextSupervisor, null));
        IPipeContextAgent<ChannelContext> agent = factory.CreateContext(_supervisor);
        var context = await agent.Context;

        await context.ConnectionContext.Connection.CloseAsync();

        Assert.That(async () => await agent.Completed.WaitAsync(Timeout), Throws.Nothing);
    }

    [Test]
    public async Task Should_end_every_operation_on_a_channel_that_the_client_has_not_closed_yet()
    {
        var connectedContext = await CreateChannelContext();

        static object NeverCompletes<T>(object[] _) => new TaskCompletionSource<T>().Task;

        var channel = Stub.Of<IChannel>(new()
        {
            ["get_CloseReason"] = _ => null,
            ["get_IsClosed"] = _ => false,
            [nameof(IChannel.BasicPublishAsync)] = _ => new ValueTask(new TaskCompletionSource().Task),
            [nameof(IChannel.ExchangeBindAsync)] = NeverCompletes<bool>,
            [nameof(IChannel.ExchangeDeclareAsync)] = NeverCompletes<bool>,
            [nameof(IChannel.ExchangeDeclarePassiveAsync)] = NeverCompletes<bool>,
            [nameof(IChannel.QueueBindAsync)] = NeverCompletes<bool>,
            [nameof(IChannel.QueueDeclareAsync)] = NeverCompletes<QueueDeclareOk>,
            [nameof(IChannel.QueueDeclarePassiveAsync)] = NeverCompletes<QueueDeclareOk>,
            [nameof(IChannel.QueuePurgeAsync)] = NeverCompletes<uint>,
            [nameof(IChannel.BasicQosAsync)] = NeverCompletes<bool>,
            [nameof(IChannel.BasicConsumeAsync)] = NeverCompletes<string>,
            [nameof(IChannel.BasicCancelAsync)] = NeverCompletes<bool>
        });

        var context = new RabbitMqChannelContext(connectedContext.ConnectionContext, channel, new Agent(), CancellationToken.None);
        Task[] operations =
        [
            context.ExchangeBind("", "", "", null, CancellationToken.None),
            context.ExchangeDeclare("", "", false, false, null, CancellationToken.None),
            context.ExchangeDeclarePassive("", CancellationToken.None),
            context.QueueBind("", "", "", null, CancellationToken.None),
            context.QueueDeclare("", false, false, false, null, CancellationToken.None),
            context.QueueDeclarePassive("", CancellationToken.None),
            context.QueuePurge("", CancellationToken.None),
            context.BasicQos(0, 1, false, CancellationToken.None),
            context.BasicConsume("", false, false, null, null, "", CancellationToken.None),
            context.BasicCancel("", CancellationToken.None),
            Publish(context, CancellationToken.None)
        ];

        await Broker.CloseConnections("/");
        await Task.WhenAny(Task.WhenAll(operations), Task.Delay(Timeout));

        Assert.That(operations.Count(x => !x.IsCompleted), Is.Zero, "Operations that neither completed nor failed");

        Exception[] failures = operations.Select(x => x.Exception?.InnerException).ToArray();
        Assert.That(failures, Has.All.Matches<Exception>(_hostConfiguration.SendTransportRetryPolicy.IsHandled));
        Assert.That(failures, Has.All.Message.Contains("Closed by the test"));
    }

    [Test]
    public async Task Should_end_the_creation_of_a_channel_when_the_connection_is_lost()
    {
        var connection = (await CreateChannelContext()).ConnectionContext.Connection;

        // the client answers the second request only after it has closed the first channel
        var channels = new Queue<Task<IChannel>>([connection.CreateChannelAsync(), new TaskCompletionSource<IChannel>().Task]);
        var context = new RabbitMqConnectionContext(Stub.Of<IConnection>(new()
        {
            ["get_CloseReason"] = _ => connection.CloseReason,
            ["get_IsOpen"] = _ => connection.IsOpen,
            [nameof(IConnection.CreateChannelAsync)] = _ => channels.Dequeue()
        }), _hostConfiguration, "", CancellationToken.None);

        await context.CreateChannel(null, CancellationToken.None);
        Task<IChannel> creating = context.CreateChannel(null, CancellationToken.None);

        await Broker.CloseConnections("/");

        Assert.That(async () => await creating.WaitAsync(Timeout), Throws.TypeOf<RabbitMqConnectionException>().With.Message.Contains("Closed by the test"));
    }

    [Test]
    public async Task Should_stop_a_channel_that_the_broker_closed_while_a_consumer_is_running()
    {
        IPipeContextAgent<ChannelContext> agent = new ChannelContextFactory(_hostConfiguration.ConnectionContextSupervisor, null).CreateContext(_supervisor);
        var context = await agent.Context;

        await using var consumer = await BusyConsumer.Start(context);

        // the broker closes a channel that acknowledges a message it did not receive
        await context.BasicAck(1000, false, CancellationToken.None);

        // the client waits for the consumer for five seconds
        Assert.That(async () => await agent.Completed.WaitAsync(3 * Timeout), Throws.Nothing);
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
        await _supervisor.Stop("The test completed").WaitAsync(Timeout);
        await _hostConfiguration.ConnectionContextSupervisor.Stop("The test completed").WaitAsync(Timeout);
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

    /// <summary>
    /// Creates an open channel on which every publish has the same result
    /// </summary>
    async Task<ChannelContext> CreateChannelContext(ValueTask publishResult)
    {
        var channelContext = await CreateChannelContext();
        var channel = Stub.Of<IChannel>(new()
        {
            ["get_CloseReason"] = _ => null,
            ["get_IsClosed"] = _ => false,
            [nameof(IChannel.BasicPublishAsync)] = _ => publishResult
        });

        return new RabbitMqChannelContext(channelContext.ConnectionContext, channel, new Agent(), CancellationToken.None);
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

    /// <summary>
    /// Closes the connection while operations wait for their turn on one channel, and returns the operations and the close
    /// </summary>
    async Task<Task[]> LoseConnectionDuring(int count, Func<ChannelContext, Task> operation)
    {
        var context = await new ChannelContextFactory(_hostConfiguration.ConnectionContextSupervisor, null).CreateContext(_supervisor).Context;

        return await LoseConnectionDuring(count, context, operation);
    }

    static async Task<Task[]> LoseConnectionDuring(int count, ChannelContext context, Func<ChannelContext, Task> operation)
    {
        Task[] operations = Enumerable.Range(0, count).Select(_ => Task.Run(() => operation(context))).ToArray();

        await await Task.WhenAny(operations);

        Task[] tasks = [.. operations, context.ConnectionContext.Connection.CloseAsync()];

        await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(Timeout));

        return tasks;
    }

    void AssertEveryPublishCompletedOrIsRetried(Task[] tasks)
    {
        Exception[] failures = tasks.Where(x => x.IsFaulted).Select(x => x.Exception.InnerException).ToArray();

        Assert.That(tasks.Count(x => !x.IsCompleted), Is.Zero, "Tasks that neither completed nor failed");
        Assert.That(failures, Is.Not.Empty, "Publishes that lost their channel");
        Assert.That(failures, Has.All.Matches<Exception>(_hostConfiguration.SendTransportRetryPolicy.IsHandled));
    }

    static Task Publish(ChannelContext context, CancellationToken cancellationToken)
    {
        return context.BasicPublishAsync("amq.fanout", "", false, new BasicProperties(), [], true, cancellationToken);
    }


    /// <summary>
    /// A consumer that has received a message and does not complete until it is released
    /// </summary>
    sealed class BusyConsumer : IAsyncDisposable
    {
        readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask DisposeAsync()
        {
            Release();

            return ValueTask.CompletedTask;
        }

        public static async Task<BusyConsumer> Start(ChannelContext context)
        {
            var busyConsumer = new BusyConsumer();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var consumer = new AsyncEventingBasicConsumer(context.Channel);
            consumer.ReceivedAsync += async (_, _) =>
            {
                started.TrySetResult();
                await busyConsumer._release.Task;
            };

            var queue = await context.Channel.QueueDeclareAsync();
            await context.Channel.BasicConsumeAsync(queue.QueueName, false, consumer);
            await context.BasicPublishAsync("", queue.QueueName, false, new BasicProperties(), [], true, CancellationToken.None);
            await started.Task.WaitAsync(Timeout);

            return busyConsumer;
        }

        public void Release()
        {
            _release.TrySetResult();
        }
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
    public async Task Should_not_repeat_a_confirmed_publish_if_a_send_observer_reports_a_closed_channel()
    {
        var observer = new FailingSendObserver();
        using var handle = InputQueueSendEndpoint.ConnectSendObserver(observer);
        using var timeout = new CancellationTokenSource(Timeout);

        Assert.That(async () => await InputQueueSendEndpoint.Send(new Numbered { Number = 42 }, timeout.Token).WaitAsync(timeout.Token),
            Throws.TypeOf<ChannelClosedException>());

        await GetReceived(42).Task.WaitAsync(timeout.Token);
        Assert.That(observer.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task Should_resume_publishing_and_consuming()
    {
        var observer = new ResumedObserver(InputQueueAddress);
        using var handle = Bus.ConnectReceiveEndpointObserver(observer);

        await SendAndReceive(0);

        for (var i = 1; i <= 3; i++)
        {
            await Broker.CloseConnections();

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


    public class Numbered
    {
        public int Number { get; set; }
    }


    sealed class FailingSendObserver : ISendObserver
    {
        int _calls;

        public int Calls => _calls;

        public Task PreSend<T>(SendContext<T> context)
            where T : class => Task.CompletedTask;

        public Task PostSend<T>(SendContext<T> context)
            where T : class
        {
            return Interlocked.Increment(ref _calls) == 1 ? Task.FromException(new ChannelClosedException()) : Task.CompletedTask;
        }

        public Task SendFault<T>(SendContext<T> context, Exception exception)
            where T : class => Task.CompletedTask;
    }


    /// <summary>
    /// Reports each time the receive endpoint is ready again after it lost its connection
    /// </summary>
    internal class ResumedObserver(Uri inputAddress) : IReceiveEndpointObserver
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


/// <summary>
/// Has a consumer that is still running when the connection is lost. The client closes the channels in the order they were created and waits for the
/// consumers of each, so the consumer only matters to channels that are newer than its own. The endpoints that a test connects have such channels as long
/// as the bus has not reconnected, therefore each fixture has a single test. The channel of the bus itself can be older or newer.
/// </summary>
public abstract class BusyConsumerTestFixture(string inputQueueName) : RabbitMqTestFixture(inputQueueName: inputQueueName)
{
    protected static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly SemaphoreSlim _working = new(0);

    protected Task Released => _release.Task;

    protected override void ConfigureRabbitMqReceiveEndpoint(IRabbitMqReceiveEndpointConfigurator configurator)
    {
        // the message of the interrupted consumer has to stay in the queue
        configurator.PurgeOnStartup = false;

        configurator.Handler<Work>(async _ =>
        {
            _working.Release();

            await Released;
        });
    }

    protected void Release()
    {
        _release.TrySetResult();
    }

    protected async Task StartWork()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        try
        {
            await InputQueueSendEndpoint.Send(new Work(), timeout.Token).WaitAsync(timeout.Token);
            await WaitForWork("The message was not delivered");
        }
        catch
        {
            Release();
            throw;
        }
    }

    protected async Task WaitForWork(string message)
    {
        Assert.That(await _working.WaitAsync(Timeout), Is.True, message);
    }

    /// <summary>
    /// Connects an endpoint that receives and sends on channels that are newer than the channel of the consumer
    /// </summary>
    protected async Task<IReceiveEndpoint> ConnectEndpoint(string queueName, Action<IReceiveEndpointConfigurator> configure = null)
    {
        var handle = Bus.ConnectReceiveEndpoint(queueName, x => configure?.Invoke(x));

        await handle.Ready.WaitAsync(Timeout);

        return handle.ReceiveEndpoint;
    }

    protected async Task AssertOtherEndpointsReconnect(string queueName, Func<IReceiveEndpoint, Task> beforeConnectionIsLost = null)
    {
        var received = Channel.CreateUnbounded<int>();

        var endpoint = await ConnectEndpoint(queueName, x => x.Handler<Numbered>(async context => await received.Writer.WriteAsync(context.Message.Number)));
        var sendEndpoint = await endpoint.GetSendEndpoint(new Uri($"queue:{queueName}")).WaitAsync(Timeout);

        await SendAndReceive(1);

        if (beforeConnectionIsLost != null)
            await beforeConnectionIsLost(endpoint);

        await Broker.CloseConnections();

        await SendAndReceive(2);

        async Task SendAndReceive(int number)
        {
            using var timeout = new CancellationTokenSource(Timeout);

            Assert.That(async () => await sendEndpoint.Send(new Numbered { Number = number }, timeout.Token).WaitAsync(timeout.Token), Throws.Nothing);

            // a message can be delivered again after the connection is lost
            while (await received.Reader.ReadAsync(timeout.Token) != number)
            {
            }
        }
    }

    protected static Task EvalOnQueue(string function, string queueName)
    {
        return EvalWithQueueProcess(queueName, $"ok = sys:{function}(Pid).");
    }

    protected static Task<string> EvalWithQueueProcess(string queueName, string expression)
    {
        return Broker.Execute("eval", $"{{ok, Q}} = rabbit_amqqueue:lookup(rabbit_misc:r(<<\"test\">>, queue, <<\"{queueName}\">>)), "
            + $"Pid = amqqueue:get_pid(Q), {expression}");
    }


    public class Work;


    public class Numbered
    {
        public int Number { get; set; }
    }
}


[TestFixture]
public class Losing_every_connection_while_a_consumer_is_busy() : BusyConsumerTestFixture("losing_connection_busy")
{
    [Test]
    public async Task Should_reconnect_the_other_endpoints()
    {
        await StartWork();

        try
        {
            await AssertOtherEndpointsReconnect("losing_connection_busy_other");
        }
        finally
        {
            Release();
        }

        await WaitForWork("The message was not delivered again");
    }
}


[TestFixture]
public class Losing_every_connection_while_a_consumer_waits_for_a_confirmation() : BusyConsumerTestFixture("losing_connection_confirmation")
{
    const string UnconfirmedQueue = "losing_connection_unconfirmed";

    readonly TaskCompletionSource _confirmed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    IReceiveEndpoint _otherEndpoint;

    [Test]
    public async Task Should_reconnect_the_other_endpoints()
    {
        // creates the queue, which then does not confirm any message while its process is suspended
        var sendEndpoint = await Bus.GetSendEndpoint(new Uri($"queue:{UnconfirmedQueue}")).WaitAsync(Timeout);
        await sendEndpoint.Send(new Numbered());

        try
        {
            await AssertOtherEndpointsReconnect("losing_connection_unconfirmed_other", StartUnconfirmedSend);
        }
        finally
        {
            await EvalOnQueue("resume", UnconfirmedQueue);
        }

        Assert.That(async () => await _confirmed.Task.WaitAsync(Timeout), Throws.Nothing);

        async Task StartUnconfirmedSend(IReceiveEndpoint otherEndpoint)
        {
            _otherEndpoint = otherEndpoint;

            await EvalOnQueue("suspend", UnconfirmedQueue);
            await InputQueueSendEndpoint.Send(new Forward());
            await WaitForUnconfirmedMessage();
        }
    }

    protected override void ConfigureRabbitMqReceiveEndpoint(IRabbitMqReceiveEndpointConfigurator configurator)
    {
        base.ConfigureRabbitMqReceiveEndpoint(configurator);

        configurator.Handler<Forward>(async _ =>
        {
            // the exchange address does not declare the queue, which the broker cannot do while the queue is suspended
            var sendEndpoint = await _otherEndpoint.GetSendEndpoint(new Uri($"exchange:{UnconfirmedQueue}")).WaitAsync(Timeout);
            await sendEndpoint.Send(new Numbered());

            _confirmed.TrySetResult();
        });
    }

    static async Task WaitForUnconfirmedMessage()
    {
        using var timeout = new CancellationTokenSource(Timeout);

        while (!(await Broker.Execute("list_channels", "--vhost", "test", "--silent", "messages_unconfirmed")).Split('\n').Any(x => x.Trim() == "1"))
            await Task.Delay(100, timeout.Token);
    }


    public class Forward;
}


[TestFixture]
public class Losing_every_connection_while_a_canceled_consumer_blocks_its_thread() : BusyConsumerTestFixture("losing_connection_blocked")
{
    [Test]
    public async Task Should_reconnect_the_other_endpoints()
    {
        using var unblock = new ManualResetEventSlim();

        await StartWork();

        try
        {
            await AssertOtherEndpointsReconnect("losing_connection_blocked_other", StartBlockingConsumer);
        }
        finally
        {
            unblock.Set();
            Release();
        }

        await WaitForWork("The message was not delivered again");

        async Task StartBlockingConsumer(IReceiveEndpoint otherEndpoint)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            await ConnectEndpoint("losing_connection_blocking", x => x.Handler<Block>(async context =>
            {
                started.TrySetResult();
                try
                {
                    // continues on the thread that cancels the token
                    await Released.WaitAsync(context.CancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    unblock.Wait(Timeout + Timeout);
                }
            }));

            var sendEndpoint = await Bus.GetSendEndpoint(new Uri("queue:losing_connection_blocking")).WaitAsync(Timeout);
            await sendEndpoint.Send(new Block());
            await started.Task.WaitAsync(Timeout);
        }
    }


    public class Block;
}


[TestFixture]
public class Losing_every_connection_while_sending_without_waiting_for_a_confirmation() : BusyConsumerTestFixture("losing_connection_sending")
{
    [Test]
    public async Task Should_deliver_the_messages_on_a_new_channel()
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await StartWork();

        try
        {
            var endpoint = await ConnectEndpoint("losing_connection_unawaited", x => x.Handler<Numbered>(context =>
            {
                if (context.Message.Number == 2)
                    received.TrySetResult();

                return Task.CompletedTask;
            }));

            var sendEndpoint = await endpoint.GetSendEndpoint(new Uri("queue:losing_connection_unawaited")).WaitAsync(Timeout);
            var observer = new Losing_every_connection.ResumedObserver(endpoint.InputAddress);
            using var handle = Bus.ConnectReceiveEndpointObserver(observer);
            using var timeout = new CancellationTokenSource(Timeout);

            await sendEndpoint.Send(new Numbered { Number = 1 }, timeout.Token).WaitAsync(timeout.Token);
            await Broker.CloseConnections().WaitAsync(timeout.Token);
            await observer.Resumed.WaitAsync(timeout.Token);

            await sendEndpoint.Send(new Numbered { Number = 2 }, x => x.SetAwaitAck(false), timeout.Token).WaitAsync(timeout.Token);
            await received.Task.WaitAsync(timeout.Token);
        }
        finally
        {
            Release();
        }

        await WaitForWork("The message was not delivered again");
    }
}


[TestFixture]
public class Losing_every_connection_while_a_send_is_declaring_its_queue() : BusyConsumerTestFixture("losing_connection_declared")
{
    [Test]
    public async Task Should_retry_the_send()
    {
        const string queueName = "losing_connection_declaring";

        await StartWork();

        try
        {
            var endpoint = await ConnectEndpoint("losing_connection_declaring_sender");
            var sendEndpoint = await endpoint.GetSendEndpoint(new Uri($"queue:{queueName}")).WaitAsync(Timeout);
            await sendEndpoint.Send(new Numbered());

            Task send;
            await EvalOnQueue("suspend", queueName);
            try
            {
                // the queue is declared once for each address
                var declaringEndpoint = await endpoint.GetSendEndpoint(new Uri($"exchange:{queueName}?bind=true&queue={queueName}")).WaitAsync(Timeout);
                send = declaringEndpoint.Send(new Numbered());
                await WaitForDeclaration(queueName);

                await Broker.CloseConnections();
            }
            finally
            {
                await EvalOnQueue("resume", queueName);
            }

            Assert.That(async () => await send.WaitAsync(Timeout), Throws.Nothing);
        }
        finally
        {
            Release();
        }

        await WaitForWork("The message was not delivered again");
    }

    static async Task WaitForDeclaration(string queueName)
    {
        using var timeout = new CancellationTokenSource(Timeout);

        // the declaration waits in the mailbox of the suspended queue
        while ((await EvalWithQueueProcess(queueName, "element(2, erlang:process_info(Pid, message_queue_len)) > 0.")).Trim() != "true")
            await Task.Delay(100, timeout.Token);
    }
}


static class Broker
{
    public static Task CloseConnections(string virtualHost = "test")
    {
        return Execute("close_all_connections", "--vhost", virtualHost, "Closed by the test");
    }

    public static async Task<string> Execute(params string[] arguments)
    {
        var result = await TestRabbitMq.Server.Instance.ExecAsync(["rabbitmqctl", .. arguments]);

        Assert.That(result.ExitCode, Is.Zero, result.Stderr);

        return result.Stdout;
    }
}
