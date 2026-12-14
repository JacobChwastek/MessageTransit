namespace MessageTransit.Tests.Middleware;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MessageTransit.Middleware.Outbox;
using Microsoft.Extensions.Options;
using NUnit.Framework;


[TestFixture]
public class BusOutboxNotification_Specs
{
    /// <summary>
    /// Long enough that a wait which ends within <see cref="WakeTimeout" /> can only have been ended by
    /// <see cref="BusOutboxNotification.Delivered" /> or by cancellation, never by the query delay.
    /// </summary>
    static readonly TimeSpan LongQueryDelay = TimeSpan.FromSeconds(30);

    static readonly TimeSpan ShortQueryDelay = TimeSpan.FromSeconds(1);
    static readonly TimeSpan WakeTimeout = TimeSpan.FromSeconds(5);
    static readonly TimeSpan NegativeWindow = TimeSpan.FromMilliseconds(200);
    static readonly TimeSpan TimerTolerance = TimeSpan.FromMilliseconds(50);

    CancellationTokenSource _stopping;

    [SetUp]
    public void Setup()
    {
        _stopping = new CancellationTokenSource();
    }

    [TearDown]
    public void Teardown()
    {
        // ends any wait a failed test left behind
        _stopping.Cancel();
        _stopping.Dispose();
    }

    [Test]
    public async Task Should_return_after_the_query_delay_when_nothing_is_delivered()
    {
        var notification = CreateNotification(ShortQueryDelay);

        var stopwatch = Stopwatch.StartNew();
        var wait = notification.WaitForDelivery(CancellationToken.None);

        Assert.That(await CompletesWithin(wait, ShortQueryDelay + WakeTimeout), Is.True, "The wait did not return after the query delay");
        stopwatch.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(wait.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(wait));
            Assert.That(stopwatch.Elapsed, Is.GreaterThanOrEqualTo(ShortQueryDelay - TimerTolerance), "The wait returned before the query delay");
        });
    }

    [Test]
    public async Task Should_wake_a_waiter_before_the_query_delay_when_delivered()
    {
        var notification = CreateNotification(LongQueryDelay);

        var stopwatch = Stopwatch.StartNew();
        var wait = notification.WaitForDelivery(_stopping.Token);

        Assert.That(wait.IsCompleted, Is.False, () => $"The wait completed before anything was delivered: {Describe(wait)}");

        notification.Delivered();

        Assert.That(await CompletesWithin(wait, WakeTimeout), Is.True, "Delivered() did not wake the waiter");
        stopwatch.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(wait.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(wait));
            Assert.That(stopwatch.Elapsed, Is.LessThan(WakeTimeout));
        });
    }

    [Test]
    public async Task Should_wake_every_concurrent_waiter_with_one_delivery([Values(2, 16)] int waiterCount)
    {
        const int iterations = 500;

        var notification = CreateNotification(LongQueryDelay);

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var waiters = new Task[waiterCount];

            // WaitForDelivery returns once the waiter is registered, so every waiter is waiting when Parallel.For returns
            Parallel.For(0, waiterCount, index =>
                waiters[index] = notification.WaitForDelivery(index % 2 == 0 ? _stopping.Token : CancellationToken.None));

            if (waiters.Any(x => x.IsCompleted))
                Assert.Fail($"Iteration {iteration}: a waiter completed before anything was delivered: {Describe(waiters)}");

            notification.Delivered();

            await CompletesWithin(Task.WhenAll(waiters), WakeTimeout);

            if (!waiters.All(x => x.Status == TaskStatus.RanToCompletion))
                Assert.Fail($"Iteration {iteration}: one Delivered() did not wake all {waiterCount} waiters: {Describe(waiters)}");
        }
    }

    [Test]
    public async Task Should_return_every_concurrent_waiter_after_the_query_delay()
    {
        const int waiterCount = 16;

        var notification = CreateNotification(ShortQueryDelay);

        var stopwatch = Stopwatch.StartNew();
        var waiters = Enumerable.Range(0, waiterCount)
            .Select(index => notification.WaitForDelivery(index % 2 == 0 ? _stopping.Token : CancellationToken.None))
            .ToArray();

        await CompletesWithin(Task.WhenAll(waiters), ShortQueryDelay + WakeTimeout);
        stopwatch.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(waiters.All(x => x.Status == TaskStatus.RanToCompletion), Is.True, () => Describe(waiters));
            Assert.That(stopwatch.Elapsed, Is.GreaterThanOrEqualTo(ShortQueryDelay - TimerTolerance), "The waiters returned before the query delay");
        });
    }

    [Test]
    public async Task Should_end_the_next_wait_at_once_when_delivered_while_nothing_was_waiting()
    {
        var notification = CreateNotification(LongQueryDelay);

        Assert.DoesNotThrow(() =>
        {
            notification.Delivered();
            notification.Delivered();
            notification.Delivered();
        });

        var first = notification.WaitForDelivery(_stopping.Token);

        Assert.That(await CompletesWithin(first, WakeTimeout), Is.True, "A delivery made while nothing was waiting did not end the next wait");
        Assert.That(first.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(first));

        var second = notification.WaitForDelivery(_stopping.Token);

        Assert.That(await CompletesWithin(second, NegativeWindow), Is.False,
            () => $"The deliveries made while nothing was waiting ended more than one wait: {Describe(second)}");

        notification.Delivered();

        Assert.That(await CompletesWithin(second, WakeTimeout), Is.True, "Delivered() did not wake the second waiter");
        Assert.That(second.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(second));
    }

    [Test]
    public async Task Should_keep_a_delivery_made_while_nothing_was_waiting_when_the_next_wait_is_canceled()
    {
        var notification = CreateNotification(LongQueryDelay);

        notification.Delivered();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var canceled = notification.WaitForDelivery(cancellation.Token);

        Assert.That(await CompletesWithin(canceled, WakeTimeout), Is.True, "A wait with a canceled token did not end promptly");
        await Assert.CatchAsync<OperationCanceledException>(async () => await canceled);

        var next = notification.WaitForDelivery(_stopping.Token);

        Assert.That(await CompletesWithin(next, WakeTimeout), Is.True, "The canceled wait used up the delivery made while nothing was waiting");
        Assert.That(next.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(next));
    }

    [Test]
    public async Task Should_not_carry_a_delivery_over_to_a_wait_that_starts_after_it()
    {
        var notification = CreateNotification(LongQueryDelay);

        var first = notification.WaitForDelivery(_stopping.Token);
        notification.Delivered();

        Assert.That(await CompletesWithin(first, WakeTimeout), Is.True, "Delivered() did not wake the first waiter");
        Assert.That(first.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(first));

        var second = notification.WaitForDelivery(_stopping.Token);

        Assert.That(await CompletesWithin(second, NegativeWindow), Is.False,
            () => $"A wait that started after the delivery returned without a new delivery: {Describe(second)}");

        notification.Delivered();

        Assert.That(await CompletesWithin(second, WakeTimeout), Is.True, "The second Delivered() did not wake the second waiter");
        Assert.That(second.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(second));
    }

    [Test]
    public async Task Should_throw_when_the_wait_is_canceled()
    {
        var notification = CreateNotification(LongQueryDelay);

        using var cancellation = new CancellationTokenSource();

        var wait = notification.WaitForDelivery(cancellation.Token);

        Assert.That(wait.IsCompleted, Is.False, () => $"The wait completed before it was canceled: {Describe(wait)}");

        cancellation.Cancel();

        Assert.That(await CompletesWithin(wait, WakeTimeout), Is.True, "Canceling the token did not end the wait");

        var exception = await Assert.CatchAsync<OperationCanceledException>(async () => await wait);

        Assert.That(exception.CancellationToken, Is.EqualTo(cancellation.Token));
    }

    [Test]
    public async Task Should_throw_promptly_when_the_token_is_already_canceled()
    {
        var notification = CreateNotification(LongQueryDelay);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var wait = notification.WaitForDelivery(cancellation.Token);

        Assert.That(await CompletesWithin(wait, WakeTimeout), Is.True, "A wait with a canceled token did not end promptly");

        var exception = await Assert.CatchAsync<OperationCanceledException>(async () => await wait);

        Assert.That(exception.CancellationToken, Is.EqualTo(cancellation.Token));
    }

    [Test]
    public async Task Should_not_affect_other_waiters_when_one_wait_is_canceled([Values] bool cancelFirstWaiter)
    {
        var notification = CreateNotification(LongQueryDelay);

        using var firstCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        using var secondCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);

        var first = notification.WaitForDelivery(firstCancellation.Token);
        var second = notification.WaitForDelivery(secondCancellation.Token);

        var (canceled, canceledSource, remaining) = cancelFirstWaiter
            ? (first, firstCancellation, second)
            : (second, secondCancellation, first);

        canceledSource.Cancel();

        Assert.That(await CompletesWithin(canceled, WakeTimeout), Is.True, "Canceling the token did not end the wait");
        await Assert.CatchAsync<OperationCanceledException>(async () => await canceled);

        Assert.That(await CompletesWithin(remaining, NegativeWindow), Is.False,
            () => $"Canceling one waiter ended the other waiter: {Describe(remaining)}");

        notification.Delivered();

        Assert.That(await CompletesWithin(remaining, WakeTimeout), Is.True, "Delivered() did not wake the remaining waiter");
        Assert.That(remaining.Status, Is.EqualTo(TaskStatus.RanToCompletion), () => Describe(remaining));
    }

    [Test]
    public async Task Should_never_throw_when_deliveries_race_with_waiters()
    {
        const int waits = 10000;

        var notification = CreateNotification(TimeSpan.FromMilliseconds(1));
        var unexpected = new ConcurrentQueue<Exception>();
        var returned = 0;
        var canceled = 0;

        using var deliveriesDone = new CancellationTokenSource();

        // bursts of deliveries with short pauses, so waits end by delivery, by query delay and by cancellation
        var deliverers = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            var deliveries = 0;
            while (!deliveriesDone.IsCancellationRequested)
            {
                try
                {
                    notification.Delivered();
                }
                catch (Exception exception)
                {
                    unexpected.Enqueue(exception);
                }

                if (++deliveries % 50 == 0)
                    await Task.Delay(2);
                else
                    await Task.Yield();
            }
        })).ToArray();

        var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 16 };

        var waiters = Parallel.ForAsync(0, waits, parallelOptions, async (index, _) =>
        {
            using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);

            switch (index % 4)
            {
                case 0:
                    waitCancellation.Cancel();
                    break;
                case 1:
                    waitCancellation.CancelAfter(1);
                    break;
            }

            try
            {
                var wait = notification.WaitForDelivery(waitCancellation.Token);

                if (index % 4 == 2)
                    waitCancellation.Cancel();

                if (index % 8 == 3)
                    notification.Delivered();

                await wait;

                Interlocked.Increment(ref returned);
            }
            catch (OperationCanceledException) when (waitCancellation.IsCancellationRequested)
            {
                Interlocked.Increment(ref canceled);
            }
            catch (Exception exception)
            {
                unexpected.Enqueue(exception);
            }
        });

        var finished = await CompletesWithin(waiters, TimeSpan.FromSeconds(30));

        deliveriesDone.Cancel();
        await Task.WhenAll(deliverers);

        Assert.Multiple(() =>
        {
            Assert.That(finished, Is.True, "The racing waiters did not finish");
            Assert.That(unexpected.Select(x => $"{x.GetType().Name}: {x.Message}").Distinct(), Is.Empty,
                () => $"{unexpected.Count} unexpected exceptions");
            Assert.That(returned, Is.GreaterThan(0), "No wait returned normally");
            Assert.That(canceled, Is.GreaterThan(0), "No wait was canceled");
        });
    }

    static BusOutboxNotification CreateNotification(TimeSpan queryDelay)
    {
        return new BusOutboxNotification(Options.Create(new OutboxDeliveryServiceOptions { QueryDelay = queryDelay }));
    }

    static async Task<bool> CompletesWithin(Task task, TimeSpan timeout)
    {
        using var timeoutSource = new CancellationTokenSource();

        var completed = await Task.WhenAny(task, Task.Delay(timeout, timeoutSource.Token));

        timeoutSource.Cancel();

        return completed == task;
    }

    static string Describe(params Task[] tasks)
    {
        return Describe((IEnumerable<Task>)tasks);
    }

    static string Describe(IEnumerable<Task> tasks)
    {
        return string.Join(", ", tasks
            .GroupBy(x => x.IsFaulted ? $"Faulted ({x.Exception?.GetBaseException().GetType().Name})" : x.Status.ToString())
            .Select(x => $"{x.Count()} {x.Key}"));
    }
}
