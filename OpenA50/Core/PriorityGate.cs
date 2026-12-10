namespace OpenA50.Core;

/// <summary>和基站通信时的优先级：你点的操作最先，其次是状态采样，最后是读日志这类后台任务。</summary>
public enum Priority
{
    User = 0,
    Sample = 1,
    Background = 2,
}

/// <summary>
/// 按优先级排队的异步锁：同一时间只有一个操作在和基站通信；
/// 锁空出来时交给等待中优先级最高的那个（同级先来先得）。
/// </summary>
public sealed class PriorityGate
{
    private readonly object _lock = new();
    private readonly Queue<TaskCompletionSource<IDisposable>>[] _waiting =
        [new(), new(), new()];
    private bool _busy;

    /// <summary>有没有更高优先级（比 p 更急）的操作在排队。后台任务用它决定要不要让路。</summary>
    public bool HasWaitingAbove(Priority p)
    {
        lock (_lock)
            for (int i = 0; i < (int)p; i++)
                if (_waiting[i].Count > 0) return true;
        return false;
    }

    public Task<IDisposable> EnterAsync(Priority p)
    {
        lock (_lock)
        {
            if (!_busy)
            {
                _busy = true;
                return Task.FromResult<IDisposable>(new Releaser(this));
            }
            var tcs = new TaskCompletionSource<IDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting[(int)p].Enqueue(tcs);
            return tcs.Task;
        }
    }

    private void Release()
    {
        TaskCompletionSource<IDisposable>? next = null;
        lock (_lock)
        {
            foreach (var q in _waiting)
                if (q.Count > 0) { next = q.Dequeue(); break; }
            if (next is null) _busy = false;
        }
        next?.SetResult(new Releaser(this));
    }

    private sealed class Releaser(PriorityGate gate) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) gate.Release();
        }
    }
}
