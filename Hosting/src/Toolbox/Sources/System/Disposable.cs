using System;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Toolbox.System;

public static class Disposable
{
    public static IDisposable Create(Action action) 
        => new ActionDisposable(action);

    public static IAsyncDisposable Create(Func<ValueTask> asyncAction) 
        => new AsyncActionDisposable(asyncAction);

    public static IAsyncDisposable Create(Func<Task> taskAction)
    {
        ArgumentNullException.ThrowIfNull(taskAction);
        return new AsyncActionDisposable(async () => await taskAction().ConfigureAwait(false));
    }

    public static IDisposable AsDisposable(this Action action) 
        => new ActionDisposable(action);

    public static IAsyncDisposable AsAsyncDisposable(this Func<ValueTask> asyncAction) 
        => new AsyncActionDisposable(asyncAction);

    public static IAsyncDisposable AsAsyncDisposable(this Func<Task> taskAction) 
        => Create(taskAction);


    private sealed class ActionDisposable : IDisposable
    {
        private Action? action;

        public ActionDisposable(Action action) 
            => this.action = action ?? throw new ArgumentNullException(nameof(action));

        public void Dispose() 
            => Interlocked.Exchange(ref action, null)?.Invoke();
    }

    private sealed class AsyncActionDisposable : IAsyncDisposable
    {
        private Func<ValueTask>? action;

        public AsyncActionDisposable(Func<ValueTask> action) 
            => this.action = action ?? throw new ArgumentNullException(nameof(action));

        public async ValueTask DisposeAsync()
        {
            var action = Interlocked.Exchange(ref this.action, null);
            if (action != null)
            {
                await action().ConfigureAwait(false);
            }
        }
    }
}