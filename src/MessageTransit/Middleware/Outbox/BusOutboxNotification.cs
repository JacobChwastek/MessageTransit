namespace MessageTransit.Middleware.Outbox;

using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;


/// <summary>
/// Wakes the bus outbox delivery services waiting on this notification when new outbox messages are saved.
/// Any number of delivery services can wait at the same time, and <see cref="Delivered" /> wakes all of them.
/// When nothing is waiting, <see cref="Delivered" /> is kept and ends the next wait at once, so messages saved
/// while a delivery service is still querying are not left until its next poll.
/// </summary>
public class BusOutboxNotification : IBusOutboxNotification
{
    readonly object _lock = new object();
    readonly IOptions<OutboxDeliveryServiceOptions> _options;
    TaskCompletionSource<bool> _delivered;
    bool _pending;
    int _waiting;

    public BusOutboxNotification(IOptions<OutboxDeliveryServiceOptions> options)
    {
        _options = options;
        _delivered = CreateSignal();
    }

    public async Task WaitForDelivery(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Task delivered;
        lock (_lock)
        {
            if (_pending)
            {
                _pending = false;
                return;
            }

            delivered = _delivered.Task;
            _waiting++;
        }

        try
        {
            using var delaySource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            var delay = Task.Delay(_options.Value.QueryDelay, delaySource.Token);

            await Task.WhenAny(delay, delivered).ConfigureAwait(false);

            // stops the delay timer when the wait ended because messages were delivered
            delaySource.Cancel();
        }
        finally
        {
            lock (_lock)
                _waiting--;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    public void Delivered()
    {
        TaskCompletionSource<bool> delivered;
        lock (_lock)
        {
            if (_waiting == 0)
            {
                _pending = true;
                return;
            }

            delivered = _delivered;
            _delivered = CreateSignal();
        }

        delivered.TrySetResult(true);
    }

    static TaskCompletionSource<bool> CreateSignal()
    {
        return new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
