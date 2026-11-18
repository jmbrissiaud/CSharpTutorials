using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Toolbox.System;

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


    private sealed class ActionDisposable : IDisposable
    {
        private Action? action;

        public ActionDisposable(Action action) 
            => this.action = action;

        public void Dispose() 
            => Interlocked.Exchange(ref action, null)?.Invoke();
    }

    private sealed class AsyncActionDisposable : IAsyncDisposable
    {
        private Func<ValueTask>? action;

        public AsyncActionDisposable(Func<ValueTask> action) 
            => this.action = action;

        public async ValueTask DisposeAsync()
        {
            var action = Interlocked.Exchange(ref this.action, null);
            if (action != null)
            {
                await action().ConfigureAwait(false);
            }
        }
    }

    private sealed class TaskAsyncDisposable : IAsyncDisposable
    {
        private Func<Task>? action;

        public TaskAsyncDisposable(Func<Task> action) 
            => this.action = action;

        public async ValueTask DisposeAsync()
        {
            var action = Interlocked.Exchange(ref this.action, null);
            if (action != null)
            {
                await action().ConfigureAwait(false);
            }
        }
    }

    private sealed class EmptyDisposableImplementation : IDisposable, IAsyncDisposable
    {
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}