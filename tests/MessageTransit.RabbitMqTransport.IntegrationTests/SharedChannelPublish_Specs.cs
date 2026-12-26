namespace MessageTransit.RabbitMqTransport.Tests;

using System;
using System.Threading;
using System.Threading.Tasks;
using Agents;
using MessageTransit.Middleware;
using MessageTransit.RabbitMqTransport.Configuration;
using MessageTransit.RabbitMqTransport.Topology;
using NUnit.Framework;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Serialization;
using TestFramework.Messages;
using Stub = Losing_a_connection_or_channel.Stub;


[TestFixture]
public class Publishing_on_a_shared_channel
{
    static readonly Uri Address = new("rabbitmq://localhost/test/shared");
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    IRabbitMqHostConfiguration _hostConfiguration;
    RabbitMqConnectionContext _connection;

    [SetUp]
    public void Configure_the_host()
    {
        LogContext.ConfigureCurrentLogContext();
        var configuration = new RabbitMqBusConfiguration(new RabbitMqTopologyConfiguration(RabbitMqBusFactory.CreateMessageTopology()));
        _hostConfiguration = configuration.HostConfiguration;
        _hostConfiguration.LogContext = LogContext.Current;

        var connection = Stub.Of<IConnection>(new()
        {
            ["get_IsOpen"] = _ => true,
            ["get_CloseReason"] = _ => null
        });
        _connection = new RabbitMqConnectionContext(connection, _hostConfiguration, "shared", CancellationToken.None);
    }

    [TearDown]
    public async Task Stop_the_host()
    {
        await _hostConfiguration.ConnectionContextSupervisor.Stop("The test completed");
    }

    [Test]
    public async Task Should_release_a_channel_that_closes_during_shutdown_registration()
    {
        var supervisor = new Supervisor();
        try
        {
            var closed = false;
            var channel = Stub.Of<IChannel>(new()
            {
                ["add_ChannelShutdownAsync"] = _ => closed = true,
                ["remove_ChannelShutdownAsync"] = _ => null,
                ["get_IsClosed"] = _ => closed,
                ["get_CloseReason"] = _ => new ShutdownEventArgs(ShutdownInitiator.Peer, 404, "Channel closed")
            });
            var agent = new SharedChannelContextFactory(CreateSupervisor(channel)).CreateContext(supervisor);

            await agent.Completed.WaitAsync(Timeout);

            Assert.That(agent.IsDisposed, Is.True);
        }
        finally
        {
            await supervisor.Stop("The test completed");
        }
    }

    [Test]
    public void Should_preserve_the_callers_cancellation([Values] bool awaitAck, [Values] bool closeChannel)
    {
        using var caller = new CancellationTokenSource();
        var attempts = 0;

        ValueTask Cancel(CancellationToken token)
        {
            attempts++;
            caller.Cancel();
            return ValueTask.FromCanceled(token);
        }

        Assert.That(async () => await Send(Cancel, awaitAck, caller.Token, () => closeChannel && caller.IsCancellationRequested).WaitAsync(Timeout),
            Throws.InstanceOf<OperationCanceledException>().With.Property(nameof(OperationCanceledException.CancellationToken)).EqualTo(caller.Token));
        Assert.That(attempts, Is.EqualTo(1));
    }

    [Test]
    public void Should_preserve_the_callers_cancellation_while_declaring_the_exchange()
    {
        using var caller = new CancellationTokenSource();

        Task Cancel(CancellationToken token)
        {
            caller.Cancel();
            return Task.FromCanceled(token);
        }

        Assert.That(async () => await Send(_ => throw new InvalidOperationException(), true, caller.Token, declare: Cancel).WaitAsync(Timeout),
            Throws.InstanceOf<OperationCanceledException>().With.Property(nameof(OperationCanceledException.CancellationToken)).EqualTo(caller.Token));
    }

    [Test]
    public void Should_report_an_immediate_publish_failure_without_waiting_for_confirmation()
    {
        var error = new InvalidOperationException("The client rejected the message");

        Assert.That(async () => await Send(_ => ValueTask.FromException(error), false, CancellationToken.None).WaitAsync(Timeout),
            Throws.Exception.SameAs(error));
    }

    [Test]
    public async Task Should_not_wait_for_pending_confirmations_when_disabled()
    {
        var confirmation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Send(_ => new ValueTask(confirmation.Task), false, CancellationToken.None).WaitAsync(Timeout);

            Assert.That(confirmation.Task.IsCompleted, Is.False);
        }
        finally
        {
            confirmation.TrySetResult();
        }
    }

    [Test]
    public void Should_retry_before_writing_to_a_closing_channel_or_connection([Values] bool closeConnection, [Values] bool awaitAck)
    {
        var reason = new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "Closing");
        var connection = Stub.Of<IConnection>(new()
        {
            ["get_IsOpen"] = _ => !closeConnection,
            ["get_CloseReason"] = _ => closeConnection ? reason : null
        });
        var connectionContext = new RabbitMqConnectionContext(connection, _hostConfiguration, "shared", CancellationToken.None);
        var attempts = 0;
        var channel = Stub.Of<IChannel>(new()
        {
            ["get_IsClosed"] = _ => !closeConnection,
            ["get_CloseReason"] = _ => closeConnection ? null : reason,
            [nameof(IChannel.BasicPublishAsync)] = _ =>
            {
                attempts++;
                return ValueTask.CompletedTask;
            }
        });
        var context = new RabbitMqChannelContext(connectionContext, channel, new Agent(), CancellationToken.None);

        Assert.That(async () => await context.BasicPublishAsync("shared", "", false, new BasicProperties(), [], awaitAck, CancellationToken.None),
            Throws.TypeOf<RabbitMqConnectionException>().And.Matches<Exception>(_hostConfiguration.SendTransportRetryPolicy.IsHandled));
        Assert.That(attempts, Is.Zero);
    }

    [Test]
    public void Should_retry_a_publish_rejected_by_a_disposed_channel([Values] bool awaitAck, [Values] bool synchronous)
    {
        var error = new ObjectDisposedException("channel");
        var channel = Stub.Of<IChannel>(new()
        {
            ["get_CloseReason"] = _ => null,
            [nameof(IChannel.BasicPublishAsync)] = _ => synchronous ? throw error : ValueTask.FromException(error)
        });
        var context = new RabbitMqChannelContext(_connection, channel, new Agent(), CancellationToken.None);

        Assert.That(async () => await context.BasicPublishAsync("shared", "", false, new BasicProperties(), [], awaitAck, CancellationToken.None),
            Throws.TypeOf<RabbitMqConnectionException>());
    }

    async Task Send(Func<CancellationToken, ValueTask> publish, bool awaitAck, CancellationToken cancellationToken, Func<bool> isClosed = null,
        Func<CancellationToken, Task> declare = null)
    {
        var channel = Stub.Of<IChannel>(new()
        {
            ["add_ChannelShutdownAsync"] = _ => null,
            ["remove_ChannelShutdownAsync"] = _ => null,
            ["get_IsClosed"] = _ => isClosed?.Invoke() ?? false,
            ["get_CloseReason"] = _ => isClosed?.Invoke() == true ? new ShutdownEventArgs(ShutdownInitiator.Peer, 404, "Channel closed") : null,
            [nameof(IChannel.ExchangeDeclareAsync)] = args => declare?.Invoke((CancellationToken)args[^1]) ?? Task.CompletedTask,
            [nameof(IChannel.BasicPublishAsync)] = args => publish((CancellationToken)args[^1])
        });
        var configuration = _hostConfiguration.CreateReceiveEndpointConfiguration("shared");
        var endpoint = (RabbitMqReceiveEndpointContext)configuration.CreateReceiveEndpointContext();
        var transport = await _hostConfiguration.ConnectionContextSupervisor.CreateSendTransport(endpoint, CreateSupervisor(channel), Address);
        await using var disposable = (IAsyncDisposable)transport;
        var pipe = Pipe.Execute<SendContext<PingMessage>>(context =>
        {
            context.SetAwaitAck(awaitAck);
            context.DestinationAddress = Address;
            context.Serializer = SystemTextJsonMessageSerializer.Instance;
        });

        await transport.Send(new PingMessage(), pipe, cancellationToken);
    }

    IChannelContextSupervisor CreateSupervisor(IChannel channel)
    {
        var context = new RabbitMqChannelContext(_connection, channel, new Agent(), CancellationToken.None);
        return Stub.Of<IChannelContextSupervisor>(new()
        {
            ["Send"] = args => ((IPipe<ChannelContext>)args[0]).Send(context),
            ["AddSendAgent"] = _ => null
        });
    }
}
