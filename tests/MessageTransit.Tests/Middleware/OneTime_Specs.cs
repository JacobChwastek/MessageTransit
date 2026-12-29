namespace MessageTransit.Tests.Middleware;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TestFramework;


[TestFixture]
public class OneTime_Specs
{
    [Test]
    public async Task Should_only_invoke_the_method_once()
    {
        var callCount = 0;
        var totalCount = 0;

        IPipe<IInputContext> pipe = Pipe.New<IInputContext>(cfg =>
        {
            cfg.UseExecuteAsync(async x =>
            {
                await x.OneTimeSetup<Secret<IInputContext>>(async () =>
                {
                    Interlocked.Increment(ref callCount);
                });

                Interlocked.Increment(ref totalCount);
            });
        });

        var context = new InputContext("Hello");

        Task[] tasks = Enumerable.Range(0, 50)
            .Select(index => Task.Run(async () => await pipe.Send(context)))
            .ToArray();

        await Task.WhenAll(tasks);

        Assert.Multiple(() =>
        {
            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(totalCount, Is.EqualTo(50));
        });
    }

    [Test]
    public void Should_invoke_the_method_again_after_it_failed()
    {
        var context = new InputContext("Hello");
        var callCount = 0;

        Task Setup() => context.OneTimeSetup<Secret<IInputContext>>(() =>
            ++callCount == 1 ? Task.FromException(new IntentionalTestException()) : Task.CompletedTask);

        Assert.That(async () => await Setup(), Throws.TypeOf<IntentionalTestException>());
        Assert.That(async () => await Setup().WaitAsync(TimeSpan.FromSeconds(5)), Throws.Nothing);
        Assert.That(callCount, Is.EqualTo(2));
    }


    [Test]
    public async Task Should_retry_a_failed_setup_with_the_next_caller_and_share_its_success()
    {
        var context = new InputContext("Hello");
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        Task<OneTimeContext<Secret<IInputContext>>> Setup(Task task) => context.OneTimeSetup<Secret<IInputContext>>(() =>
        {
            Interlocked.Increment(ref callCount);
            return task;
        });

        var failed = Setup(first.Task);
        var retried = Setup(second.Task);
        var waiting = Setup(Task.CompletedTask);
        Assert.That(callCount, Is.EqualTo(1));

        first.SetException(new IntentionalTestException());
        Assert.That(async () => await failed.WaitAsync(TimeSpan.FromSeconds(5)), Throws.TypeOf<IntentionalTestException>());
        Assert.That(waiting.IsCompleted, Is.False);

        second.SetResult();
        var values = await Task.WhenAll(retried, waiting).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.That(values[1], Is.SameAs(values[0]));
        Assert.That(callCount, Is.EqualTo(2));

        values[0].Evict();
        await Setup(Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(callCount, Is.EqualTo(3));
    }

    [Test]
    public async Task Should_not_let_an_old_handle_evict_a_replacement_setup()
    {
        var context = new InputContext("Hello");
        var callCount = 0;

        Task<OneTimeContext<Secret<IInputContext>>> Setup() => context.OneTimeSetup<Secret<IInputContext>>(() =>
        {
            callCount++;
            return Task.CompletedTask;
        });

        var original = await Setup();
        original.Evict();
        var replacement = await Setup();
        original.Evict();

        Assert.That(await Setup(), Is.SameAs(replacement));
        Assert.That(callCount, Is.EqualTo(2));
    }

    [Test]
    public void Should_retry_after_a_synchronous_failure_or_cancellation()
    {
        var context = new InputContext("Hello");

        Task Setup(OneTimeSetupCallback setup) => context.OneTimeSetup<Secret<IInputContext>>(setup).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.That(async () => await Setup(() => throw new IntentionalTestException()), Throws.TypeOf<IntentionalTestException>());
        Assert.That(async () => await Setup(() => Task.FromCanceled(new CancellationToken(true))), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(async () => await Setup(() => Task.CompletedTask), Throws.Nothing);
    }


    public interface Secret<T>
    {
    }


    public class MySecret<T> : Secret<T>
    {
    }
}
