namespace MessageTransit.RabbitMqTransport;

using System;
using System.Threading;
using System.Threading.Tasks;
using Configuration;
using MessageTransit.Middleware;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Transports;


public class RabbitMqConnectionContext : BasePipeContext, ConnectionContext, IAsyncDisposable
{
    readonly CancellationTokenSource _connectionLost = new();

    public RabbitMqConnectionContext(IConnection connection, IRabbitMqHostConfiguration hostConfiguration, string description,
        CancellationToken cancellationToken)
        : base(cancellationToken)
    {
        Connection = connection;

        Description = description;
        HostAddress = hostConfiguration.HostAddress;

        PublisherConfirmation = hostConfiguration.PublisherConfirmation;
        BatchSettings = hostConfiguration.BatchSettings;
        ContinuationTimeout = hostConfiguration.Settings.ContinuationTimeout;

        Topology = hostConfiguration.Topology;

        StopTimeout = TimeSpan.FromSeconds(30);
    }

    public IConnection Connection { get; }

    public string Description { get; }
    public Uri HostAddress { get; }
    public bool PublisherConfirmation { get; }

    public BatchSettings BatchSettings { get; }
    public TimeSpan ContinuationTimeout { get; }

    public TimeSpan StopTimeout { get; }

    public IRabbitMqBusTopology Topology { get; }

    /// <summary>
    /// Canceled as soon as a channel reports that the connection is lost. The client closes the channels one after another, waits for the running
    /// consumers of each, and only then reports the loss on the connection. A consumer may be waiting for one of the channels that follow.
    /// </summary>
    internal CancellationToken ConnectionLost => _connectionLost.Token;

    public async Task<IChannel> CreateChannel(ushort? concurrentMessageLimit, CancellationToken cancellationToken)
    {
        var options = new CreateChannelOptions(PublisherConfirmation, PublisherConfirmation, consumerDispatchConcurrency: concurrentMessageLimit);

        var channel = await Connection.CreateChannelAsync(options, cancellationToken)
            .OrClosed(() => Connection.CloseReason, ConnectionLost, cancellationToken).ConfigureAwait(false);

        channel.ContinuationTimeout = ContinuationTimeout;
        channel.ChannelShutdownAsync += HandleChannelShutdown;

        // the client does not report a channel that closes while the handler is being added
        if (channel.IsClosed)
            _ = HandleChannelShutdown(channel, channel.CloseReason);

        return channel;
    }

    public async Task<ChannelContext> CreateChannelContext(IAgent agent, ushort? concurrentMessageLimit, CancellationToken cancellationToken)
    {
        var channel = await CreateChannel(concurrentMessageLimit, cancellationToken).ConfigureAwait(false);

        return new RabbitMqChannelContext(this, channel, agent, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        TransportLogMessages.DisconnectHost(Description);

        // the client releases a lost connection itself once the running consumers have completed, and cannot do that when the connection is disposed
        if (Connection.IsOpen)
            await Connection.Cleanup(200, "Connection Disposed").ConfigureAwait(false);

        TransportLogMessages.DisconnectedHost(Description);
    }

    Task HandleChannelShutdown(object channel, ShutdownEventArgs reason)
    {
        if (!Connection.IsOpen)
            _ = _connectionLost.CancelAsync();

        return Task.CompletedTask;
    }
}
