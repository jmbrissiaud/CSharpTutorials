using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Mis.Memory.Tests;

[TestFixture]
public class DisposableTests
{
    #region Singletons
    [Test]
    public void Empty_ReturnsSameInstance()
    {
        var first = Disposable.Empty;
        var second = Disposable.Empty;

        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.Not.Null);
        Assert.That(first, Is.SameAs(second), "Empty should return the exact same singleton instance.");
    }

    [Test]
    public void EmptyAsync_ReturnsSameInstance()
    {
        var first = Disposable.EmptyAsync;
        var second = Disposable.EmptyAsync;

        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.Not.Null);
        Assert.That(first, Is.SameAs(second), "EmptyAsync should return the exact same singleton instance.");
    }

    [Test]
    public void Empty_Dispose_DoesNotThrow()
    {
        var disposable = Disposable.Empty;

        Assert.That(() => disposable.Dispose(), Throws.Nothing);
    }

    [Test]
    public async Task EmptyAsync_DisposeAsync_DoesNotThrow()
    {
        var asyncDisposable = Disposable.EmptyAsync;

        // ValueTask peut être attendu directement
        await asyncDisposable.DisposeAsync();
    }

    #endregion

    #region Create(Action) & AsDisposable(Action)

    [Test]
    public void Create_Action_NullAction_ThrowsArgumentNullException()
    {
        Action? action = null;

        Assert.That(() => Disposable.Create(action!), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("action"));
    }

    [Test]
    public void AsDisposable_NullAction_ThrowsArgumentNullException()
    {
        Action? action = null;

        Assert.That(() => action!.AsDisposable(), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("action"));
    }

    [Test]
    public void Create_Action_DoesNotInvokeActionBeforeDispose()
    {
        var invoked = false;

        using var disposable = Disposable.Create(() => invoked = true);

        Assert.That(invoked, Is.False);
    }

    [Test]
    public void Create_Action_InvokesActionOnDispose()
    {
        var invoked = false;
        var disposable = Disposable.Create(() => invoked = true);

        disposable.Dispose();

        Assert.That(invoked, Is.True);
    }

    [Test]
    public void AsDisposable_InvokesActionOnDispose()
    {
        var invoked = false;
        Action action = () => invoked = true;

        using (action.AsDisposable())
        {
            Assert.That(invoked, Is.False);
        }

        Assert.That(invoked, Is.True);
    }

    [Test]
    public void Dispose_CalledMultipleTimes_InvokesActionOnlyOnce()
    {
        var callCount = 0;
        var disposable = Disposable.Create(() => callCount++);

        disposable.Dispose();
        disposable.Dispose();
        disposable.Dispose();

        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public void Dispose_ConcurrentCalls_InvokesActionOnlyOnce()
    {
        var callCount = 0;
        var disposable = Disposable.Create(() => Interlocked.Increment(ref callCount));

        Parallel.For(0, 100, _ => disposable.Dispose());

        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public void Dispose_ActionThrowsException_PropagatesExceptionAndClearsReference()
    {
        var callCount = 0;
        var disposable = Disposable.Create((Action)(() =>
        {
            callCount++;
            throw new InvalidOperationException("Boom");
        }));

        Assert.That(() => disposable.Dispose(), Throws.InvalidOperationException.With.Message.EqualTo("Boom"));
        // Un second appel ne doit pas réexécuter l'action
        Assert.That(() => disposable.Dispose(), Throws.Nothing);
        Assert.That(callCount, Is.EqualTo(1));
    }

    #endregion

    #region Create(Func<ValueTask>) & AsAsyncDisposable(Func<ValueTask>)

    [Test]
    public void Create_ValueTaskAction_NullAction_ThrowsArgumentNullException()
    {
        Func<ValueTask>? action = null;

        Assert.That(() => Disposable.Create(action!), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("asyncAction"));
    }

    [Test]
    public void AsAsyncDisposable_ValueTaskAction_NullAction_ThrowsArgumentNullException()
    {
        Func<ValueTask>? action = null;

        Assert.That(() => action!.AsAsyncDisposable(), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("asyncAction"));
    }

    [Test]
    public async Task Create_ValueTaskAction_InvokesActionOnDisposeAsync()
    {
        var invoked = false;
        var disposable = Disposable.Create(() =>
        {
            invoked = true;
            return ValueTask.CompletedTask;
        });

        Assert.That(invoked, Is.False);

        await disposable.DisposeAsync();

        Assert.That(invoked, Is.True);
    }

    [Test]
    public async Task AsAsyncDisposable_ValueTaskAction_InvokesActionOnDisposeAsync()
    {
        var invoked = false;
        Func<ValueTask> action = async () =>
        {
            await Task.Yield();
            invoked = true;
        };

        await using (action.AsAsyncDisposable())
        {
            Assert.That(invoked, Is.False);
        }

        Assert.That(invoked, Is.True);
    }

    [Test]
    public async Task DisposeAsync_ValueTaskAction_CalledMultipleTimes_InvokesActionOnlyOnce()
    {
        var callCount = 0;
        var disposable = Disposable.Create(() =>
        {
            callCount++;
            return ValueTask.CompletedTask;
        });

        await disposable.DisposeAsync();
        await disposable.DisposeAsync();
        await disposable.DisposeAsync();

        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DisposeAsync_ValueTaskAction_ConcurrentCalls_InvokesActionOnlyOnce()
    {
        var callCount = 0;
        var disposable = Disposable.Create((Func<ValueTask>)(async () =>
        {
            await Task.Delay(10);
            Interlocked.Increment(ref callCount);
        }));

        var tasks = new Task[50];
        for (var i = 0; i < tasks.Length; i++)
        {
            tasks[i] = disposable.DisposeAsync().AsTask();
        }

        await Task.WhenAll(tasks);

        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DisposeAsync_ValueTaskAction_ConcurrentCalls_AllWaitForCompletion()
    {
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupComplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposable = Disposable.Create((Func<ValueTask>)(async () =>
        {
            cleanupStarted.TrySetResult();
            await cleanupComplete.Task;
        }));

        var first = disposable.DisposeAsync().AsTask();
        await cleanupStarted.Task;

        var waiterCount = 50;
        var waiters = Enumerable.Range(0, waiterCount)
            .Select(_ => disposable.DisposeAsync().AsTask())
            .ToArray();

        Assert.That(waiters.All(task => !task.IsCompleted), Is.True);

        cleanupComplete.TrySetResult();
        await Task.WhenAll(waiters.Prepend(first));
    }

    #endregion

    #region Create(Func<Task>) & AsAsyncDisposable(Func<Task>)

    [Test]
    public void Create_TaskAction_NullAction_ThrowsArgumentNullException()
    {
        Func<Task>? action = null;

        Assert.That(() => Disposable.Create(action!), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("taskAction"));
    }

    [Test]
    public void AsAsyncDisposable_TaskAction_NullAction_ThrowsArgumentNullException()
    {
        Func<Task>? action = null;

        Assert.That(() => action!.AsAsyncDisposable(), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("taskAction"));
    }

    [Test]
    public async Task Create_TaskAction_InvokesActionOnDisposeAsync()
    {
        var invoked = false;
        var disposable = Disposable.Create((Func<Task>)(async () =>
        {
            await Task.Yield();
            invoked = true;
        }));

        Assert.That(invoked, Is.False);

        await disposable.DisposeAsync();

        Assert.That(invoked, Is.True);
    }

    [Test]
    public async Task AsAsyncDisposable_TaskAction_InvokesActionOnDisposeAsync()
    {
        var invoked = false;
        Func<Task> action = () =>
        {
            invoked = true;
            return Task.CompletedTask;
        };

        await using (action.AsAsyncDisposable())
        {
            Assert.That(invoked, Is.False);
        }

        Assert.That(invoked, Is.True);
    }

    [Test]
    public async Task DisposeAsync_TaskAction_CalledMultipleTimes_InvokesActionOnlyOnce()
    {
        var callCount = 0;
        var disposable = Disposable.Create(() =>
        {
            callCount++;
            return Task.CompletedTask;
        });

        await disposable.DisposeAsync();
        await disposable.DisposeAsync();

        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DisposeAsync_TaskAction_PropagatesExceptionAndClearsReference()
    {
        var callCount = 0;
        var disposable = Disposable.Create(() =>
        {
            callCount++;
            return Task.FromException(new InvalidOperationException("Async boom"));
        });

        Assert.That(async () => await disposable.DisposeAsync(), Throws.InvalidOperationException.With.Message.EqualTo("Async boom"));
        Assert.That(async () => await disposable.DisposeAsync(), Throws.InvalidOperationException.With.Message.EqualTo("Async boom"));
        Assert.That(callCount, Is.EqualTo(1));
    }

    [Test]
    public async Task DisposeAsync_TaskAction_ConcurrentCalls_AllWaitForCompletion()
    {
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupComplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposable = Disposable.Create((Func<Task>)(async () =>
        {
            cleanupStarted.TrySetResult();
            await cleanupComplete.Task;
        }));

        var first = disposable.DisposeAsync().AsTask();
        await cleanupStarted.Task;

        var waiters = Enumerable.Range(0, 50)
            .Select(_ => disposable.DisposeAsync().AsTask())
            .ToArray();

        Assert.That(waiters.All(task => !task.IsCompleted), Is.True);

        cleanupComplete.TrySetResult();
        await Task.WhenAll(waiters.Prepend(first));
    }

    #endregion
}
