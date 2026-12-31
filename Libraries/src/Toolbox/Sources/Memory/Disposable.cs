using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Memory;

public static class Disposable
{
    private static readonly EmptyDisposableImplementation EmptyInstance = new();

    public static IDisposable Empty => EmptyInstance;
    public static IAsyncDisposable EmptyAsync => EmptyInstance;

    public static IDisposable Create(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return new ActionDisposable(action);
    }

    public static IAsyncDisposable Create(Func<ValueTask> asyncAction)
    {
        ArgumentNullException.ThrowIfNull(asyncAction);
        return new AsyncActionDisposable(asyncAction);
    }

    public static IAsyncDisposable Create(Func<Task> taskAction)
    {
        ArgumentNullException.ThrowIfNull(taskAction);
        return new TaskAsyncDisposable(taskAction);
    }

    public static IDisposable AsDisposable(this Action action)
        => Create(action);

    public static IAsyncDisposable AsAsyncDisposable(this Func<ValueTask> asyncAction)
        => Create(asyncAction);

    public static IAsyncDisposable AsAsyncDisposable(this Func<Task> taskAction)
        => Create(taskAction);

    private sealed class ActionDisposable(Action action) : IDisposable
    {
        private Action? action = action;

        public void Dispose()
            => Interlocked.Exchange(ref action, null)?.Invoke();
    }

    private abstract class AsyncDisposableBase<TCallback>(TCallback callback) : IAsyncDisposable
        where TCallback : class
    {
        private TCallback? callback = callback;
        private TaskCompletionSource? completionGate;
        private ExceptionDispatchInfo? failure;
        private int state; // 0 = initial, 1 = running, 2 = completed

        protected abstract ValueTask InvokeAsync(TCallback callback);

        public ValueTask DisposeAsync()
        {
            if (Volatile.Read(ref state) == 2)
            {
                return failure is null
                    ? ValueTask.CompletedTask
                    : ValueTask.FromException(failure.SourceException);
            }

            // Premier thread à prendre la main sur l'exécution.
            if (Interlocked.CompareExchange(ref state, 1, 0) == 0)
            {
                var cb = Interlocked.Exchange(ref callback, null);
                if (cb is null)
                {
                    Volatile.Write(ref state, 2);
                    return ValueTask.CompletedTask;
                }

                ValueTask vt;
                try
                {
                    vt = InvokeAsync(cb);
                }
                catch (Exception ex)
                {
                    CompleteWithFailure(ex);
                    return ValueTask.FromException(ex);
                }

                if (vt.IsCompletedSuccessfully)
                {
                    try
                    {
                        vt.GetAwaiter().GetResult();
                        CompleteWithSuccess();
                        return ValueTask.CompletedTask;
                    }
                    catch (Exception ex)
                    {
                        CompleteWithFailure(ex);
                        return ValueTask.FromException(ex);
                    }
                }

                return AwaitTaskAsync(vt.AsTask());
            }

            // Un autre thread exécute déjà le callback : on attend la fin de manière déterministe.
            return WaitForCompletionAsync();
        }

        private async ValueTask AwaitTaskAsync(Task task)
        {
            try
            {
                await task.ConfigureAwait(false);
                CompleteWithSuccess();
            }
            catch (Exception ex)
            {
                CompleteWithFailure(ex);
                throw;
            }
        }

        private async ValueTask WaitForCompletionAsync()
        {
            if (Volatile.Read(ref state) == 2)
            {
                failure?.Throw();
                return;
            }

            TaskCompletionSource gate = EnsureCompletionGate();
            if (Volatile.Read(ref state) == 2)
            {
                failure?.Throw();
                return;
            }

            await gate.Task.ConfigureAwait(false);
            failure?.Throw();
        }

        private TaskCompletionSource EnsureCompletionGate()
        {
            var existing = Volatile.Read(ref completionGate);
            if (existing is not null)
            {
                return existing;
            }

            var created = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return Interlocked.CompareExchange(ref completionGate, created, null) ?? created;
        }

        private void CompleteWithSuccess()
        {
            Volatile.Write(ref state, 2);
            Volatile.Read(ref completionGate)?.TrySetResult();
        }

        private void CompleteWithFailure(Exception ex)
        {
            var edi = ExceptionDispatchInfo.Capture(ex);
            Volatile.Write(ref failure, edi);
            Volatile.Write(ref state, 2);
            Volatile.Read(ref completionGate)?.TrySetResult();
        }
    }

    private sealed class AsyncActionDisposable(Func<ValueTask> action)
        : AsyncDisposableBase<Func<ValueTask>>(action)
    {
        protected override ValueTask InvokeAsync(Func<ValueTask> callback) => callback();
    }

    private sealed class TaskAsyncDisposable(Func<Task> action)
        : AsyncDisposableBase<Func<Task>>(action)
    {
        protected override ValueTask InvokeAsync(Func<Task> callback) => new(callback());
    }

    private sealed class EmptyDisposableImplementation : IDisposable, IAsyncDisposable
    {
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
