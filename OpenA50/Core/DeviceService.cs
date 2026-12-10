namespace OpenA50.Core;

/// <summary>
/// 负责连接：后台每 1.5 秒检查一次基站在不在，插上就连，出错就断开重连。
/// 界面只管调用 RunAsync，不用关心设备是否刚被拔插。
/// </summary>
public sealed class DeviceService : IDisposable
{
    private readonly object _lock = new();
    // 断开和重连的"改状态 + 发通知"必须整体串行，否则监听者可能先收到"已连接"再收到"已断开"
    private readonly object _transition = new();
    private readonly CancellationTokenSource _cts = new();
    private A50Device? _device;
    private Task? _loop;
    private readonly PriorityGate _gate = new();
    private readonly Func<A50Device?> _open;

    public DeviceService() : this(A50Device.TryOpen) { }

    /// <summary>测试用：自己决定怎么“打开基站”。</summary>
    internal DeviceService(Func<A50Device?> open) => _open = open;
    private long _lastUserAt;

    /// <summary>最近一次用户操作访问基站的时刻（Unix 毫秒）。后台任务在它之后一小段时间里让路。</summary>
    public long LastUserActivity => Interlocked.Read(ref _lastUserAt);

    /// <summary>有比 p 更急的操作在排队（后台任务看到就先不发了）。</summary>
    public bool HasWaitingAbove(Priority p) => _gate.HasWaitingAbove(p);

    /// <summary>连接状态变化（true=已连接）。在后台线程触发。</summary>
    public event Action<bool>? ConnectionChanged;

    /// <summary>最近一次断开的原因：removed（基站从系统里消失）或 io（还在，但通信失败）。</summary>
    public string LastDropReason { get; private set; } = "";
    /// <summary>通信失败时的异常信息。</summary>
    public string LastDropDetail { get; private set; } = "";

    public bool IsConnected
    {
        get { lock (_lock) return _device is not null; }
    }

    public void Start() => _loop ??= Task.Run(() => WatchLoopAsync(_cts.Token));

    /// <summary>立即尝试连接一次（启动时用，不用等第一轮轮询）。</summary>
    public bool TryConnectNow()
    {
        lock (_transition)
        {
            lock (_lock)
            {
                if (_device is not null) return true;
                try { _device = _open(); }
                catch { _device = null; }
                if (_device is null) return false;
            }
            ConnectionChanged?.Invoke(true);
            return true;
        }
    }

    /// <summary>
    /// 在设备上执行操作。所有和基站的通信都从这里排队（见 <see cref="Priority"/>），
    /// 同一时间只有一个操作在路上。未连接抛 A50Exception；通信出错会断开并交给后台重连。
    /// </summary>
    public async Task<T?> RunAsync<T>(Func<A50Device, Task<T>> op, Priority priority = Priority.User)
    {
        if (priority == Priority.User) Interlocked.Exchange(ref _lastUserAt, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        using var _ = await _gate.EnterAsync(priority).ConfigureAwait(false);
        A50Device? dev;
        lock (_lock) dev = _device;
        if (dev is null) throw new A50Exception(L.T("基站未连接", "Base station not connected"));
        try
        {
            return await op(dev).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException
                                       or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            // 通信出错时先看基站还在不在：被拔掉时，采样往往比 1.5 秒一次的检查更早撞上错误
            bool gone = HidChannel.FindDevicePath(A50Protocol.VendorId, A50Protocol.ProductId, A50Protocol.UsagePage) is null;
            Drop(dev, gone ? "removed" : "io", $"{ex.GetType().Name}: {ex.Message}");
            throw new A50Exception(L.T("与基站通信失败，正在重连…", "Lost contact with the base station, reconnecting…"));
        }
    }

    public Task RunAsync(Func<A50Device, Task> op, Priority priority = Priority.User)
        => RunAsync<bool>(async d => { await op(d).ConfigureAwait(false); return true; }, priority);

    private void Drop(A50Device dev, string reason, string detail = "")
    {
        lock (_transition)
        {
            lock (_lock)
            {
                if (!ReferenceEquals(_device, dev)) return;
                _device = null;
                LastDropReason = reason;
                LastDropDetail = detail;
            }
            dev.Dispose();
            ConnectionChanged?.Invoke(false);
        }
    }

    private async Task WatchLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            A50Device? dev;
            lock (_lock) dev = _device;

            if (dev is null)
            {
                TryConnectNow();
            }
            else
            {
                // 已连接时确认它还在（拔掉后路径会消失）
                var path = HidChannel.FindDevicePath(A50Protocol.VendorId, A50Protocol.ProductId, A50Protocol.UsagePage);
                if (path is null) Drop(dev, "removed");
            }

            try { await Task.Delay(1500, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        A50Device? dev;
        lock (_lock) { dev = _device; _device = null; }
        dev?.Dispose();
    }
}
