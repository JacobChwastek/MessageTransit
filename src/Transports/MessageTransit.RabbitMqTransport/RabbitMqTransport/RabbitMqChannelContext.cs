namespace MessageTransit.RabbitMqTransport;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Internals;
using MessageTransit.Middleware;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Transports;


public class RabbitMqChannelContext : ScopePipeContext, ChannelContext, IAsyncDisposable
{
    readonly IAgent _agent;
    readonly CancellationToken _cancellationToken;
    readonly IChannel _channel;
    readonly CancellationTokenSource _closed;
    readonly CancellationTokenRegistration _connectionLost;
    CancellationTokenSource _tokenSource;

    public RabbitMqChannelContext(ConnectionContext connectionContext, IChannel channel, IAgent agent, CancellationToken cancellationToken)
        : base(connectionContext)
    {
        ConnectionContext = connectionContext;

        _channel = channel;
        _agent = agent;
        _closed = new CancellationTokenSource();
        _connectionLost = connectionContext.OnConnectionLost((_, _) => _closed.CancelAsync());

        _cancellationToken = cancellationToken;
        _tokenSource = CancellationTokenSource.CreateLinkedTokenSource(connectionContext.CancellationToken, cancellationToken);
    }

    public override CancellationToken CancellationToken => _tokenSource?.Token ?? _cancellationToken;

    public IChannel Channel => _channel;

    public ConnectionContext ConnectionContext { get; }

    public async Task BasicPublishAsync(string exchange, string routingKey, bool mandatory, BasicProperties basicProperties, byte[] body, bool awaitAck,
        CancellationToken cancellationToken)
    {
        Task publish = null;
        try
        {
            // The client can still accept writes while a channel or its connection is closing.
            if (GetCloseReason() is { } reason)
                throw new RabbitMqConnectionException("BasicPublishAsync failed", new AlreadyClosedException(reason));

            publish = _channel.BasicPublishAsync(exchange, routingKey, mandatory, basicProperties, new ReadOnlyMemory<byte>(body), cancellationToken).AsTask();

            // Skipping confirmations must not hide a publish the client has already rejected.
            if (!awaitAck && !publish.IsCompleted)
            {
                publish.IgnoreUnobservedExceptions();
                return;
            }

            // The client may never settle an outstanding confirmation once the channel has been disposed.
            await publish.WaitAsync(_closed.Token).ConfigureAwait(false);
        }
        catch (PublishException exception) when (exception.IsReturn)
        {
            throw new MessageReturnedException("The message was returned by RabbitMQ", exception);
        }
        catch (Exception exception) when (exception is PublishException or ObjectDisposedException or ChannelClosedException)
        {
            throw new RabbitMqConnectionException("BasicPublishAsync failed", exception);
        }
        catch (OperationCanceledException exception) when (_channel.IsClosed || !ConnectionContext.Connection.IsOpen
                                                           || !cancellationToken.IsCancellationRequested)
        {
            publish?.IgnoreUnobservedExceptions();

            throw exception.ToConnectionException("BasicPublishAsync failed", GetCloseReason());
        }
    }

    public Task ExchangeBind(string destination, string source, string routingKey, IDictionary<string, object> arguments,
        CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.ExchangeBindAsync(destination, source, routingKey, arguments, false, cancellationToken), cancellationToken);
    }

    public Task ExchangeDeclare(string exchange, string type, bool durable, bool autoDelete, IDictionary<string, object> arguments,
        CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.ExchangeDeclareAsync(exchange, type, durable, autoDelete, arguments, false, cancellationToken), cancellationToken);
    }

    public Task ExchangeDeclarePassive(string exchange, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.ExchangeDeclarePassiveAsync(exchange, cancellationToken), cancellationToken);
    }

    public Task QueueBind(string queue, string exchange, string routingKey, IDictionary<string, object> arguments, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.QueueBindAsync(queue, exchange, routingKey, arguments, false, cancellationToken), cancellationToken);
    }

    public Task<QueueDeclareOk> QueueDeclare(string queue, bool durable, bool exclusive, bool autoDelete, IDictionary<string, object> arguments,
        CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.QueueDeclareAsync(queue, durable, exclusive, autoDelete, arguments, false, cancellationToken), cancellationToken);
    }

    public Task<QueueDeclareOk> QueueDeclarePassive(string queue, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.QueueDeclarePassiveAsync(queue, cancellationToken), cancellationToken);
    }

    public Task<uint> QueuePurge(string queue, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.QueuePurgeAsync(queue, cancellationToken), cancellationToken);
    }

    public Task BasicQos(uint prefetchSize, ushort prefetchCount, bool global, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.BasicQosAsync(prefetchSize, prefetchCount, global, cancellationToken), cancellationToken);
    }

    public ValueTask BasicAck(ulong deliveryTag, bool multiple, CancellationToken cancellationToken)
    {
        if (_channel.IsClosed)
        {
            throw new OperationInterruptedException(
                new ShutdownEventArgs(ShutdownInitiator.Peer, 491, $"Channel is already closed: {_channel.CloseReason}"));
        }

        return _channel.BasicAckAsync(deliveryTag, multiple, cancellationToken);
    }

    public async Task BasicNack(ulong deliveryTag, bool multiple, bool requeue, CancellationToken cancellationToken)
    {
        if (_channel.IsClosed)
            return;

        try
        {
            await _channel.BasicNackAsync(deliveryTag, multiple, requeue, cancellationToken).ConfigureAwait(false);
        }
        catch (AlreadyClosedException) // if we are shutting down, the broker would already nack prefetched messages anyway
        {
        }
    }

    public Task<string> BasicConsume(string queue, bool noAck, bool exclusive, IDictionary<string, object> arguments, IAsyncBasicConsumer consumer,
        string consumerTag, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.BasicConsumeAsync(queue, noAck, consumerTag, false, exclusive, arguments, consumer, cancellationToken), cancellationToken);
    }

    public Task BasicCancel(string consumerTag, CancellationToken cancellationToken)
    {
        return UntilClosed(_channel.BasicCancelAsync(consumerTag, false, cancellationToken), cancellationToken);
    }

    public void NotifyFaulted(Exception exception, Uri inputAddress)
    {
        Task.Run(() => _agent.Stop($"Unrecoverable exception on {inputAddress.GetEndpointName()}", CancellationToken.None), CancellationToken.None)
            .IgnoreUnobservedExceptions();
    }

    public async ValueTask DisposeAsync()
    {
        const string message = "ChannelContext Disposed";

        try
        {
            // the client waits for the running consumers of a lost connection, which must not delay the next channel
            if (ConnectionContext.Connection.IsOpen)
                await _channel.Cleanup(200, message, CancellationToken).ConfigureAwait(false);
            else
                _channel.Cleanup(200, message, CancellationToken.None).IgnoreUnobservedExceptions();
        }
        finally
        {
            _connectionLost.Unregister();
            _ = _closed.CancelAsync();
        }

        _tokenSource?.Dispose();
        _tokenSource = null;
    }

    Task UntilClosed(Task operation, CancellationToken cancellationToken)
    {
        return operation.OrClosed(GetCloseReason, _closed.Token, cancellationToken);
    }

    Task<T> UntilClosed<T>(Task<T> operation, CancellationToken cancellationToken)
    {
        return operation.OrClosed(GetCloseReason, _closed.Token, cancellationToken);
    }

    ShutdownEventArgs GetCloseReason()
    {
        return _channel.CloseReason ?? ConnectionContext.Connection.CloseReason;
    }
}
