namespace MessageTransit.RabbitMqTransport;

using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Internals;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;


static class ConnectionLostExtensions
{
    /// <summary>
    /// Calls the handler as soon as the connection is lost, or immediately if it is lost already. A handler may run code of a consumer, so every
    /// handler runs on its own and cannot delay the others.
    /// </summary>
    public static CancellationTokenRegistration OnConnectionLost(this ConnectionContext context, Func<object, ShutdownEventArgs, Task> handler)
    {
        var connectionLost = context is RabbitMqConnectionContext connectionContext ? connectionContext.ConnectionLost : CancellationToken.None;

        return connectionLost.Register(() => Task.Run(() => handler(context.Connection, context.Connection.CloseReason)).IgnoreUnobservedExceptions());
    }

    /// <summary>
    /// Ends an operation when its channel or connection is closed. The client closes the channels of a lost connection one after another, and until then
    /// the operation would wait for the running consumers of the other channels, or for a timeout that is reported as a cancellation.
    /// </summary>
    public static async Task OrClosed(this Task operation, Func<ShutdownEventArgs> closeReason, CancellationToken closed, CancellationToken cancellationToken)
    {
        try
        {
            await operation.WaitAsync(closed).ConfigureAwait(false);
        }
        catch (ChannelClosedException exception)
        {
            // Only exceptions from the client belong to the transport retry policy.
            throw new RabbitMqConnectionException("The client channel closed during the operation", exception);
        }
        catch (OperationCanceledException exception) when (closed.IsCancellationRequested)
        {
            operation.IgnoreUnobservedExceptions();

            cancellationToken.ThrowIfCancellationRequested();

            throw exception.ToConnectionException("The operation did not complete", closeReason());
        }
    }

    public static async Task<T> OrClosed<T>(this Task<T> operation, Func<ShutdownEventArgs> closeReason, CancellationToken closed,
        CancellationToken cancellationToken)
    {
        await ((Task)operation).OrClosed(closeReason, closed, cancellationToken).ConfigureAwait(false);

        return await operation.ConfigureAwait(false);
    }

    /// <summary>
    /// A cancellation does not tell why the channel or the connection was closed, so the exception includes the reason when it is known
    /// </summary>
    public static RabbitMqConnectionException ToConnectionException(this OperationCanceledException exception, string message, ShutdownEventArgs closeReason)
    {
        return closeReason == null
            ? new RabbitMqConnectionException(message, exception)
            : new RabbitMqConnectionException($"{message}: {closeReason.ReplyCode} {closeReason.ReplyText}", new OperationInterruptedException(closeReason));
    }
}
