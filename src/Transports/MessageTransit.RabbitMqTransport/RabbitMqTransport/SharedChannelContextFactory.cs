namespace MessageTransit.RabbitMqTransport;

using System.Threading;
using System.Threading.Tasks;
using Agents;
using Internals;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;


public class SharedChannelContextFactory : IPipeContextFactory<ChannelContext>
{
    readonly IChannelContextSupervisor _supervisor;

    public SharedChannelContextFactory(IChannelContextSupervisor supervisor)
    {
        _supervisor = supervisor;
    }

    public IPipeContextAgent<ChannelContext> CreateContext(ISupervisor supervisor)
    {
        IAsyncPipeContextAgent<ChannelContext> asyncContext = supervisor.AddAsyncContext<ChannelContext>();

        Task<ChannelContext> context = CreateChannel(asyncContext, supervisor.Stopped);

        async Task HandleShutdown(object sender, ShutdownEventArgs args)
        {
            if (args.Initiator != ShutdownInitiator.Application)
                await asyncContext.Stop(args.ReplyText).ConfigureAwait(false);
        }

        context.ContinueWith(task =>
        {
            var channel = task.Result.Channel;
            channel.ChannelShutdownAsync += HandleShutdown;

            // The channel may close between the client's state check and handler registration.
            if (channel.IsClosed)
                asyncContext.Stop(channel.CloseReason?.ReplyText ?? "Channel closed").IgnoreUnobservedExceptions();

            // A lost connection invalidates every channel, regardless of who closed it.
            var connectionLost = task.Result.ConnectionContext.OnConnectionLost((_, args) => asyncContext.Stop(args?.ReplyText ?? "Connection closed"));

            asyncContext.Completed.ContinueWith(_ =>
            {
                connectionLost.Unregister();
                channel.ChannelShutdownAsync -= HandleShutdown;
            });
        }, TaskContinuationOptions.OnlyOnRanToCompletion);

        return asyncContext;
    }

    public IActivePipeContextAgent<ChannelContext> CreateActiveContext(ISupervisor supervisor,
        PipeContextHandle<ChannelContext> context, CancellationToken cancellationToken)
    {
        return supervisor.AddActiveContext(context, CreateSharedChannel(context.Context, cancellationToken));
    }

    static async Task<ChannelContext> CreateSharedChannel(Task<ChannelContext> context, CancellationToken cancellationToken)
    {
        return context.IsCompletedSuccessfully()
            ? new SharedChannelContext(context.Result, cancellationToken)
            : new SharedChannelContext(await context.OrCanceled(cancellationToken).ConfigureAwait(false), cancellationToken);
    }

    Task<ChannelContext> CreateChannel(IAsyncPipeContextAgent<ChannelContext> asyncContext, CancellationToken cancellationToken)
    {
        static Task<ChannelContext> CreateChannelContext(ChannelContext context, CancellationToken createCancellationToken)
        {
            return Task.FromResult<ChannelContext>(new SharedChannelContext(context, createCancellationToken));
        }

        return _supervisor.CreateAgent(asyncContext, CreateChannelContext, cancellationToken);
    }
}
