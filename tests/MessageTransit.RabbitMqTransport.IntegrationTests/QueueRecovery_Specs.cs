namespace MessageTransit.RabbitMqTransport.Tests;

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MessageTransit.RabbitMqTransport.Middleware;
using NUnit.Framework;
using RabbitMQ.Client;
using Stub = Losing_a_connection_or_channel.Stub;


[TestFixture]
public class Reconnecting_a_queue : RabbitMqTestFixture
{
    [Test]
    public async Task Should_preserve_work_queued_after_startup([Values] bool purge, [Values] bool prefilled)
    {
        var queue = $"reconnect_purge_{purge}_{prefilled}";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var received = new ConcurrentQueue<int>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var sender = await Bus.GetSendEndpoint(new Uri($"queue:{queue}")).WaitAsync(token);

        Task Send(int number) => sender.Send(new Numbered { Number = number }, token).WaitAsync(token);

        if (prefilled)
            await Send(0);

        var handle = Bus.ConnectReceiveEndpoint(queue, endpoint =>
        {
            var configurator = (IRabbitMqReceiveEndpointConfigurator)endpoint;
            configurator.PurgeOnStartup = purge;
            configurator.PrefetchCount = 1;
            configurator.ConcurrentMessageLimit = 1;
            configurator.Handler<Numbered>(async context =>
            {
                var number = context.Message.Number;
                received.Enqueue(number);

                if (number == 1 && started.TrySetResult())
                    await release.Task.WaitAsync(token);

                if (number == 3)
                    resumed.TrySetResult();
            });
        });

        try
        {
            await handle.Ready.WaitAsync(token);
            var observer = new Losing_every_connection.ResumedObserver(handle.ReceiveEndpoint.InputAddress);
            using var subscription = Bus.ConnectReceiveEndpointObserver(observer);

            // The first delivery occupies the only prefetch slot, so the second stays on the broker.
            await Send(1);
            await started.Task.WaitAsync(token);
            await Send(2);

            await Broker.CloseConnections().WaitAsync(token);
            release.TrySetResult();
            await observer.Resumed.WaitAsync(token);

            await Send(3);
            await resumed.Task.WaitAsync(token);

            Assert.Multiple(() =>
            {
                Assert.That(received.ToArray(), Does.Contain(2), "The reconnect discarded a waiting message");
                Assert.That(received.Contains(0), Is.EqualTo(prefilled && !purge), "Wrong startup purge behavior");
            });
        }
        finally
        {
            release.TrySetResult();
            await handle.StopAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
    }


    public class Numbered
    {
        public int Number { get; set; }
    }
}


[TestFixture]
public class Checking_a_queue_on_startup
{
    [Test]
    public async Task Should_not_replay_a_purge_if_its_reply_was_lost()
    {
        var purges = 0u;
        var context = CreateContext(() => Task.FromResult(new QueueDeclareOk("input", 1, 0)),
            () => ++purges == 1 ? Task.FromException<uint>(new TimeoutException()) : Task.FromResult(1u));
        var filter = new PurgeOnStartupFilter("input");

        Assert.That(async () => await filter.Send(context, Pipe.Empty<ChannelContext>()), Throws.TypeOf<TimeoutException>());

        await filter.Send(context, Pipe.Empty<ChannelContext>());

        Assert.That(purges, Is.EqualTo(1));
    }

    [Test]
    public async Task Should_leave_a_shared_queue_alone_even_if_the_other_consumer_disconnects()
    {
        var inspections = 0;
        var purges = 0u;
        var context = CreateContext(() => Task.FromResult(new QueueDeclareOk("input", 1, ++inspections == 1 ? 1u : 0u)),
            () => Task.FromResult(++purges));
        var filter = new PurgeOnStartupFilter("input");

        await filter.Send(context, Pipe.Empty<ChannelContext>());
        await filter.Send(context, Pipe.Empty<ChannelContext>());

        Assert.That(purges, Is.Zero);
    }

    [Test]
    public async Task Should_retry_the_inspection_if_no_reply_was_received()
    {
        var inspections = 0;
        var purges = 0u;
        var context = CreateContext(() => ++inspections == 1
                ? Task.FromException<QueueDeclareOk>(new TimeoutException())
                : Task.FromResult(new QueueDeclareOk("input", 1, 0)),
            () => Task.FromResult(++purges));
        var filter = new PurgeOnStartupFilter("input");

        Assert.That(async () => await filter.Send(context, Pipe.Empty<ChannelContext>()), Throws.TypeOf<TimeoutException>());

        await filter.Send(context, Pipe.Empty<ChannelContext>());

        Assert.That(purges, Is.EqualTo(1));
    }

    static ChannelContext CreateContext(Func<Task<QueueDeclareOk>> inspect, Func<Task<uint>> purge)
    {
        return Stub.Of<ChannelContext>(new()
        {
            ["get_CancellationToken"] = _ => CancellationToken.None,
            [nameof(ChannelContext.QueueDeclarePassive)] = _ => inspect(),
            [nameof(ChannelContext.QueuePurge)] = _ => purge()
        });
    }
}
