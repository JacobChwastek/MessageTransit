namespace MessageTransit;

using System;
using System.Threading.Tasks;


sealed class OneTimeSetupMethod<TPayload>(OneTimeSetupCallback callback)
    where TPayload : class
{
    readonly TaskCompletionSource<OneTimeContext<TPayload>> _value = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public OneTimeSetupCallback Callback { get; } = callback;

    public Task<OneTimeContext<TPayload>> Value => _value.Task;

    public void SetResult(OneTimeContext<TPayload> handle) => _value.SetResult(handle);

    public void SetException(Exception exception) => _value.SetException(exception);
}


public interface OneTimeContext
{
    void Evict();
}
