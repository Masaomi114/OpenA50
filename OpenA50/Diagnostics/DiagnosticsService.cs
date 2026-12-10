using OpenA50.Core;
using OpenA50.Diagnostics.Rules;
using Microsoft.Win32;

namespace OpenA50.Diagnostics;

/// <summary>
/// 后台记录：每 2 秒采一次设备和系统状态，状态变化（或每分钟一次心跳）写入数据库；
/// 同一轮里读基站和耳机自己的日志。判断“发生了什么”的规则在 <see cref="RuleEngine"/> 里。
/// 和基站通信都走 DeviceService 的队列：采样是 Sample 优先级，读日志是 Background，
/// 读日志还会在你操作时、耳机刚放上 / 拿起底座时、连续出错时主动让路。
/// </summary>
public sealed class DiagnosticsService : IDisposable
{
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(2);
    private const long Heartbeat = 60_000;
    /// <summary>耳机刚放上 / 拿离底座的这段时间里基站在通过触点和耳机配对，不去读耳机日志。</summary>
    private const long DockQuietMs = 30_000;
    /// <summary>你刚操作过（改设置、切 EQ）的这段时间里不读日志。</summary>
    private const long UserQuietMs = 1_500;

    private readonly DeviceService _svc;
    private readonly CancellationTokenSource _cts = new();
    private readonly EventSink _sink;
    private readonly RuleEngine _rules;
    private Task? _loop;

    public DiagStore Store { get; }
    public RingLog BaseLog { get; }
    public RingLog HeadsetLog { get; }

    /// <summary>每次采样后触发（后台线程）。界面用它刷新状态，不再单独轮询。</summary>
    public event Action<Sample>? SampleTaken;
    /// <summary>新事件（后台线程）。notify=true 表示应该弹系统通知。</summary>
    public event Action<DiagEvent, bool>? EventAdded;

    public DiagnosticsService(DeviceService svc, DiagStore store)
    {
        _svc = svc;
        Store = store;
        BaseLog = RingLog.ForBase(svc, store);
        HeadsetLog = RingLog.ForHeadset(svc, store);
        _sink = new EventSink(store, Now, () => NotifyEnabled);
        _sink.Added += (ev, notify) => EventAdded?.Invoke(ev, notify);
        _rules = new RuleEngine(new DiagContext(_sink)
        {
            HeadsetLogEnabled = () => HeadsetLogEnabled,
            BaseLogSupported = () => BaseLog.Supported,
            ResetHeadsetLog = HeadsetLog.Reset,
        });
        _svc.ConnectionChanged += OnConnectionChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    // ---------------- 设置（存在数据库 meta 表） ----------------

    /// <summary>外观：auto（跟随系统）/ light / dark。</summary>
    public string ThemeMode
    {
        get => Store.GetMeta("theme") is "light" or "dark" ? Store.GetMeta("theme")! : "auto";
        set => Store.SetMeta("theme", value is "light" or "dark" ? value : "auto");
    }

    /// <summary>界面语言：auto（跟随 Windows）/ zh / en。</summary>
    public string Language
    {
        get => Store.GetMeta("lang") is "zh" or "en" ? Store.GetMeta("lang")! : "auto";
        set => Store.SetMeta("lang", value is "zh" or "en" ? value : "auto");
    }

    public bool NotifyEnabled
    {
        get => Store.GetMeta("notify") != "0";
        set => Store.SetMeta("notify", value ? "1" : "0");
    }

    /// <summary>持续读取耳机日志（耳机开机时每 2 秒 1 次无线读写指针，有新内容才多读）。默认开。</summary>
    public bool HeadsetLogEnabled
    {
        get => Store.GetMeta("hslog") != "0";
        set => Store.SetMeta("hslog", value ? "1" : "0");
    }

    public Sample? Last => _last;

    public void Start()
    {
        _sink.Emit("app_start", "info", L.T("OpenA50 启动", "OpenA50 started"), L.T("程序开始记录。", "Recording started."), "", "", new { db = Store.Path }, notify: false);
        _loop ??= Task.Run(() => LoopAsync(_cts.Token));
    }

    // ---------------- 采样 ----------------

    private Sample? _last;        // 上一次采样
    private Sample? _lastWritten; // 上一次写入数据库的采样

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // 先读基站日志，这样同一轮里判断掉线时，掉线前后的日志已经在库里了
            await PollBaseLogAsync().ConfigureAwait(false);
            await PollHeadsetLogAsync().ConfigureAwait(false);
            try
            {
                var s = await TakeAsync().ConfigureAwait(false);
                Record(s);
                _rules.Evaluate(_last, s, _svc.IsConnected);
                _last = s;
                SampleTaken?.Invoke(s);
            }
            catch (Exception ex)
            {
                // 记录器本身绝不能崩；把异常也记下来方便排查
                _sink.Emit("diag_error", "info", L.T("记录器内部错误", "Recorder internal error"), ex.Message, "", "", new { ex = ex.ToString() }, notify: false, dedupeMs: 600_000);
            }
            try { await Task.Delay(Period, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<Sample> TakeAsync()
    {
        long now = Now();
        AudioState? audio = null;
        try { audio = AudioEndpoints.Query(); } catch { /* 音频服务不可用时跳过 */ }
        bool? audioOk = audio?.GameActive, audioDef = audio is null ? null : audio.GameIsDefault;
        _rules.Context.LastAudio = audio;

        if (!_svc.IsConnected)
            return new Sample(now, false, null, null, null, null, null, audioOk, audioDef, null);

        bool? on = null, docked = null, charging = null;
        int? battery = null, eq = null;
        string? error = null;
        try
        {
            var hs = await _svc.RunAsync(d => d.GetHeadsetStatusAsync(), Priority.Sample).ConfigureAwait(false);
            on = hs!.IsOn;
            docked = hs.IsDocked;
        }
        catch (A50Exception e) { error = e.Code ?? "COMM"; }

        if (on == true || docked == true)
        {
            try
            {
                var b = await _svc.RunAsync(d => d.GetBatteryAsync(), Priority.Sample).ConfigureAwait(false);
                // 127（低 7 位全 1）= 基站还不知道电量；刚连上的几秒里还会读到 0。都当作“没读到”
                var c = _rules.Context;
                bool settling = now - c.BaseUpAt < 10_000 || (c.OnlineAt > 0 && now - c.OnlineAt < 10_000);
                if (b!.Percent <= 100 && !(b.Percent == 0 && settling))
                {
                    battery = b.Percent;
                    charging = b.IsCharging;
                }
            }
            catch (A50Exception e) { error ??= e.Code ?? "COMM"; }
            try { eq = await _svc.RunAsync(d => d.GetActiveEqAsync(), Priority.Sample).ConfigureAwait(false); }
            catch (A50Exception e) { error ??= e.Code ?? "COMM"; }
        }
        return new Sample(now, _svc.IsConnected, on, docked, battery, charging, eq, audioOk, audioDef, error);
    }

    private void Record(Sample s)
    {
        var w = _lastWritten;
        bool changed = w is null || s with { Ts = 0 } != w with { Ts = 0 };
        if (!changed && s.Ts - w!.Ts < Heartbeat) return;
        Store.AddSample(s);
        _lastWritten = s;
    }

    // ---------------- 读设备日志（后台，会让路） ----------------

    private bool _logUnsupportedReported;
    private readonly Backoff _baseBackoff = new(), _headsetBackoff = new();

    /// <summary>现在该不该先让路：你刚操作过，或者有更急的请求在排队。</summary>
    private bool Yield(long now)
        => now - _svc.LastUserActivity < UserQuietMs || _svc.HasWaitingAbove(Priority.Background);

    private async Task PollBaseLogAsync(bool force = false)
    {
        long now = Now();
        if (!force && (Yield(now) || !_baseBackoff.Ready(now))) return;
        try
        {
            var lines = await BaseLog.PollAsync().ConfigureAwait(false);
            _baseBackoff.Succeeded();
            _rules.Logs.OnBaseLines(lines);
        }
        catch (A50Exception) { _baseBackoff.Failed(Now()); /* 通信失败由 DeviceService 处理，下一轮再读 */ }
        catch (Exception ex)
        {
            _sink.Emit("diag_error", "info", L.T("读取基站日志出错", "Error reading the base station log"), ex.Message, "", "", new { ex = ex.ToString() }, notify: false, dedupeMs: 600_000, dedupeKey: "baselog_error");
        }
        if (BaseLog.Supported == false && !_logUnsupportedReported)
        {
            _logUnsupportedReported = true;
            _sink.Emit("baselog_off", "info", L.T("基站日志不可用", "Base station log unavailable"),
                L.T("基站内存里的日志结构和已知的不一样，已停止读取基站日志。其他记录不受影响。", "The log structure in the base station's memory is not the known one, so reading the base log has stopped. Everything else is still recorded."),
                L.T("基站固件不是 40372.43（可能升级过），日志的位置变了。", "The base firmware is not 40372.43 (maybe updated), so the log is somewhere else."), "", null, notify: false);
        }
    }

    private async Task PollHeadsetLogAsync()
    {
        if (!HeadsetLogEnabled || _last is not { On: true } || HeadsetLog.Supported == false) return;
        long now = Now();
        // 刚放上 / 拿离底座：基站在通过触点和耳机配对，这时再经基站读耳机内存容易互相干扰
        if (now - _rules.Context.DockChangedAt < DockQuietMs) return;
        if (Yield(now) || !_headsetBackoff.Ready(now)) return;
        try
        {
            var lines = await HeadsetLog.PollAsync().ConfigureAwait(false);
            _headsetBackoff.Succeeded();
            _rules.Logs.OnHeadsetLines(lines);
        }
        catch (A50Exception) { _headsetBackoff.Failed(Now()); /* 无线偶尔失败 / 耳机刚离线，下一轮再读 */ }
        catch (Exception ex)
        {
            _sink.Emit("diag_error", "info", L.T("读取耳机日志出错", "Error reading the headset log"), ex.Message, "", "", new { ex = ex.ToString() }, notify: false, dedupeMs: 600_000, dedupeKey: "hslog_error");
        }
    }

    /// <summary>连续失败时拉长间隔：2、4、8… 秒，最多 60 秒；成功一次就恢复。</summary>
    private sealed class Backoff
    {
        private int _fails;
        private long _until;
        public bool Ready(long now) => now >= _until;
        public void Succeeded() { _fails = 0; _until = 0; }
        public void Failed(long now)
        {
            _fails = Math.Min(_fails + 1, 6);
            _until = now + Math.Min(60_000, 1_000L << _fails);
        }
    }

    // ---------------- "我刚拨了关机" ----------------

    private readonly SemaphoreSlim _reportGate = new(1, 1);

    /// <summary>
    /// 用户刚拨了关机但耳机没关：记录这一刻的状态，并带上最近 60 秒的耳机日志和 30 秒的基站日志。
    /// 耳机日志平时就在持续抓取；这里再读一次，把最新的内容补上。返回生成的事件。
    /// </summary>
    public async Task<DiagEvent?> ReportSwitchFailureAsync()
    {
        if (!await _reportGate.WaitAsync(0).ConfigureAwait(false)) throw new A50Exception(L.T("正在记录，请稍候", "Already recording, please wait"));
        try
        {
            long now = Now();
            if (!_svc.IsConnected) throw new A50Exception(L.T("基站未连接，没法记录", "The base station is not connected, nothing to record"));
            await PollBaseLogAsync(force: true).ConfigureAwait(false);

            HeadsetStatus? hs = null;
            try { hs = await _svc.RunAsync(d => d.GetHeadsetStatusAsync()).ConfigureAwait(false); }
            catch (A50Exception) { }

            string hsLogNote = "";
            if (hs?.IsOn == true)
            {
                try
                {
                    var got = await HeadsetLog.PollAsync().ConfigureAwait(false);
                    _rules.Logs.OnHeadsetLines(got);
                    if (HeadsetLog.Supported == false) hsLogNote = L.T("耳机内存里的日志结构和已知的不一样（耳机固件可能不是 39964.43），读不到耳机日志。", "The log structure in the headset's memory is not the known one (headset firmware may not be 39964.43), so the headset log cannot be read.");
                }
                catch (Exception ex) { hsLogNote = L.T("读耳机日志失败：", "Reading the headset log failed: ") + ex.Message; }
            }
            else hsLogNote = L.T("耳机已经离线，读不到最新的耳机日志。", "The headset is already offline; its latest log cannot be read.");
            if (!HeadsetLogEnabled) hsLogNote += L.T(" （设置里关掉了“持续读取耳机日志”，拨开关那一刻的日志可能已经被覆盖。）", " (\"Read headset log continuously\" is off in Settings, so the log from the moment you flipped the switch may already be overwritten.)");

            List<DevLogLine> hsRows;
            try { hsRows = Store.DevLog(now - 60_000, Now() + 1_000, "headset", 80); } catch { hsRows = []; }
            var verdict = SwitchFailure.Judge(hs, hsRows, _rules.Context.LastBattery);
            var ev = Store.AddEvent(now, "switch_fail", "warn", L.T("你报告：拨了关机，耳机没关", "You reported: switched off, but the headset stayed on"),
                verdict.What + (hsLogNote.Length > 0 ? " " + hsLogNote.Trim() : ""), verdict.Cause,
                L.T("来回拨一次开关试试；如果经常发生，记下每次发生前在做什么。这条记录里附了耳机和基站的日志，几次之后可以对比共同点。", "Try flipping the switch back and forth once. If it keeps happening, note what you were doing each time. This record includes the headset and base logs, so after a few of them you can compare what they have in common."),
                new
                {
                    headset = hs, battery = _rules.Context.LastBattery,
                    headsetLog = hsRows.Select(LogRules.Format).ToArray(),
                    baseLog = _rules.Logs.LinkLog(now - 30_000, now).Lines, last = _last,
                });
            EventAdded?.Invoke(ev, false);
            return ev;
        }
        finally { _reportGate.Release(); }
    }

    // ---------------- 基站连接 / 睡眠 ----------------

    private void OnConnectionChanged(bool connected)
    {
        if (connected)
        {
            BaseLog.Reset();
            HeadsetLog.Reset();
            _baseBackoff.Succeeded();
            _headsetBackoff.Succeeded();
            _rules.Connection.OnConnected();
        }
        else _rules.Connection.OnDisconnected(_svc.LastDropReason, _svc.LastDropDetail, _last);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) _rules.Connection.OnSuspend();
        else if (e.Mode == PowerModes.Resume) _rules.Connection.OnResume();
    }

    // ---------------- 工具 ----------------

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string Dur(long ms) => DiagContext.Dur(ms);

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _svc.ConnectionChanged -= OnConnectionChanged;
        _cts.Cancel();
        try { _loop?.Wait(1000); } catch { }
        _sink.Emit("app_exit", "info", L.T("OpenA50 退出", "OpenA50 exited"), L.T("程序停止记录（这之后到下次启动之间没有数据）。", "Recording stopped (there is no data until the next start)."), "", "", null, notify: false);
        Store.Dispose();
    }
}
