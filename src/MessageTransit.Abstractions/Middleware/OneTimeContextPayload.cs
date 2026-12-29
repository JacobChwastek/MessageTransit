namespace MessageTransit;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;


sealed class OneTimeContextPayload<TPayload>
    where TPayload : class
{
    Queue<OneTimeSetupMethod<TPayload>>? _pending;
    Task<OneTimeContext<TPayload>>? _setup;

    void Evict(SetupHandle handle)
    {
        lock (this)
        {
            // A late failure from a previous setup must not evict its replacement.
            if (_setup is { IsCompletedSuccessfully: true } && ReferenceEquals(_setup.Result, handle))
                _setup = null;
        }
    }

    public Task<OneTimeContext<TPayload>> RunOneTime(OneTimeSetupCallback callback)
    {
        OneTimeSetupMethod<TPayload> setup;
        lock (this)
        {
            if (_setup is { IsCompletedSuccessfully: true })
                return _setup;

            setup = new OneTimeSetupMethod<TPayload>(callback);

            if (_setup != null)
            {
                (_pending ??= new Queue<OneTimeSetupMethod<TPayload>>(1)).Enqueue(setup);

                return setup.Value;
            }

            _setup = setup.Value;
        }

        _ = RunOnce(setup);

        return setup.Value;
    }

    async Task RunOnce(OneTimeSetupMethod<TPayload> setup)
    {
        while (true)
        {
            try
            {
                await setup.Callback().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                lock (this)
                {
                    // Only the caller whose callback ran owns this failure. Let the next caller try its own setup.
                    setup.SetException(exception);

                    if (_pending is not { Count: > 0 })
                    {
                        _setup = null;
                        return;
                    }

                    setup = _pending.Dequeue();
                    _setup = setup.Value;
                }

                continue;
            }

            lock (this)
            {
                var handle = new SetupHandle(this);
                setup.SetResult(handle);

                while (_pending is { Count: > 0 })
                    _pending.Dequeue().SetResult(handle);

                _pending = null;
            }

            return;
        }
    }


    sealed class SetupHandle(OneTimeContextPayload<TPayload> owner) : OneTimeContext<TPayload>
    {
        public void Evict() => owner.Evict(this);
    }
}
