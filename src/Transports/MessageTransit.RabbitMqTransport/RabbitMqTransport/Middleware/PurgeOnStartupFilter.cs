namespace MessageTransit.RabbitMqTransport.Middleware;

using System.Threading.Tasks;


/// <summary>
/// Checks for queued messages once, when the receive endpoint starts.
/// </summary>
public class PurgeOnStartupFilter : IFilter<ChannelContext>
{
    readonly string _queueName;
    bool _startupChecked;

    public PurgeOnStartupFilter(string queueName)
    {
        _queueName = queueName;
    }

    public void Probe(ProbeContext context)
    {
        context.CreateFilterScope("purgeOnStartup");
    }

    public async Task Send(ChannelContext context, IPipe<ChannelContext> next)
    {
        if (!_startupChecked)
        {
            var queue = await context.QueueDeclarePassive(_queueName, context.CancellationToken).ConfigureAwait(false);

            // An empty or shared queue also completes startup. Never replay a purge after losing its reply.
            _startupChecked = true;
            if (queue.ConsumerCount == 0 && queue.MessageCount > 0)
            {
                var count = await context.QueuePurge(_queueName, context.CancellationToken).ConfigureAwait(false);

                LogContext.Debug?.Log("Purged {MessageCount} messages from queue {QueueName}", count, _queueName);
            }
        }

        await next.Send(context).ConfigureAwait(false);
    }
}
