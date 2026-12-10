using OpenA50.Core;

namespace OpenA50.Model;

/// <summary>
/// 各个 Controller 共用的东西：设备服务、界面状态、拖动去抖、“正在从设备加载”标记和出错提示。
/// 只在 UI 线程上用。
/// </summary>
public sealed class DeviceSession(DeviceService svc, AppState state)
{
    private readonly Debouncer _debounce = new(TimeSpan.FromMilliseconds(180));

    public DeviceService Device { get; } = svc;
    public AppState State { get; } = state;

    /// <summary>正在从设备读值：这时改状态不能当成用户操作发回设备。</summary>
    public bool Loading { get; set; }

    /// <summary>界面状态变化后托盘要更新的摘要（连接、电量、当前 EQ）。</summary>
    public event Action? SummaryChanged;
    public void RaiseSummary() => SummaryChanged?.Invoke();

    public Task<T?> RunAsync<T>(Func<A50Device, Task<T>> op) => Device.RunAsync(op);
    public Task RunAsync(Func<A50Device, Task> op) => Device.RunAsync(op);

    /// <summary>
    /// 用户改了一个设置：标记“待保存”，去抖后发给设备（拖滑块时只发最后一个值）。
    /// key 相同的会互相覆盖；"eq" 以外的改动在试听期间记作“试听之外的改动”。
    /// </summary>
    public void Send(string key, Func<A50Device, Task> op)
    {
        if (!State.Connected) return;
        if (key != "eq" && State.Audition is { } a) a.OtherChanged = true;
        State.Dirty = true;
        _debounce.Run(key, async () =>
        {
            try { await Device.RunAsync(op); }
            catch (Exception ex) { ShowError(ex); }
        });
    }

    /// <summary>丢掉还没发出去的那次（马上要整体覆盖同一组值时）。</summary>
    public void CancelPending(string key) => _debounce.Cancel(key);

    /// <summary>在“加载中”状态下执行（期间状态变化不会发回设备）。</summary>
    public async Task LoadingAsync(Func<Task> body)
    {
        bool was = Loading;
        Loading = true;
        try { await body(); }
        finally { Loading = was; }
    }

    public void ShowError(Exception ex) => State.Message = ex switch
    {
        HeadsetOfflineException => L.T("耳机未开机：开机或放回底座后再试", "Headset is off: turn it on or dock it, then try again"),
        A50Exception or ArgumentException => ex.Message,
        _ => L.T("出错了：", "Error: ") + ex.Message,
    };
}

/// <summary>拖滑块时只发送最后一个值，避免一秒几十条指令把基站堵住。</summary>
public sealed class Debouncer(TimeSpan delay)
{
    private readonly Dictionary<string, CancellationTokenSource> _pending = [];

    public void Run(string key, Func<Task> action)
    {
        if (_pending.Remove(key, out var old)) old.Cancel();
        var cts = new CancellationTokenSource();
        _pending[key] = cts;
        _ = Fire(key, cts, action);
    }

    public void Cancel(string key)
    {
        if (_pending.Remove(key, out var old)) old.Cancel();
    }

    private async Task Fire(string key, CancellationTokenSource cts, Func<Task> action)
    {
        try { await Task.Delay(delay, cts.Token); }
        catch (OperationCanceledException) { return; }
        if (_pending.TryGetValue(key, out var cur) && cur == cts) _pending.Remove(key);
        await action();
    }
}
