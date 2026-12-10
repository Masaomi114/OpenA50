using System.Windows;
using System.Windows.Threading;
using OpenA50.Core;
using OpenA50.Diagnostics;
using OpenA50.UI;

namespace OpenA50.Model;

/// <summary>
/// 总控：连接状态、启动 / 重连时从设备读全部设置、跟着诊断采样更新电量和当前 EQ。
/// 具体操作分给 <see cref="Settings"/>（语音页、改名、保存）和 <see cref="Eq"/>（槽位、曲线、试听）。
/// 所有状态都在 UI 线程上改。
/// </summary>
public sealed class AppController
{
    private readonly DeviceService _svc;
    private readonly DiagnosticsService _diag;
    private readonly Dispatcher _ui;
    private readonly DeviceSession _s;

    public AppController(DeviceService svc, DiagnosticsService diag)
    {
        _svc = svc;
        _diag = diag;
        _ui = Application.Current.Dispatcher;
        State = new AppState();
        _s = new DeviceSession(svc, State);
        _s.SummaryChanged += () => SummaryChanged?.Invoke();
        Settings = new SettingsController(_s);
        Eq = new EqController(_s, new EqLibrary(Path.Combine(Path.GetDirectoryName(diag.Store.Path)!, "eq-library.json")));

        _svc.ConnectionChanged += c => _ui.BeginInvoke(() => OnConnectionChanged(c));
        // 状态刷新来自诊断记录器的 2 秒采样，不再单独轮询设备
        diag.SampleTaken += sample => _ui.BeginInvoke(() => OnSample(sample));
    }

    public AppState State { get; }
    public SettingsController Settings { get; }
    public EqController Eq { get; }
    public DiagnosticsService Diagnostics => _diag;

    /// <summary>托盘图标需要知道的摘要变化。</summary>
    public event Action? SummaryChanged;

    public bool AutoStartEnabled
    {
        get => AutoStart.Enabled;
        set { AutoStart.Enabled = value; State.Touch(); }
    }

    /// <summary>界面需要的全部状态，序列化成 JSON 推给网页。</summary>
    public object Snapshot()
    {
        var (light, dark) = Fluent.Accent();
        var a = State.Audition;
        return new
        {
            connected = State.Connected,
            headsetOnline = State.HeadsetOnline,
            status = State.Status,
            battery = State.Battery,
            headset = State.Headset,
            firmware = State.Firmware,
            message = State.Message,
            dirty = State.Dirty,
            activePreset = State.ActivePreset,
            presets = State.PresetNames.Select((n, i) => new { index = i + 1, name = n }).ToArray(),
            bands = State.Bands.Select((b, i) => new { band = i + 1, gain = b.Gain, hz = b.Hz, bw = b.Bw }).ToArray(),
            noiseGate = State.NoiseGate,
            micLevel = State.MicLevel,
            sideTone = State.SideTone,
            balance = State.Balance,
            alertVolume = State.AlertVolume,
            autoStart = AutoStartEnabled,
            notify = _diag.NotifyEnabled,
            headsetLog = _diag.HeadsetLogEnabled,
            accent = new { light, dark },
            theme = _diag.ThemeMode,
            lang = L.Code,
            langSetting = L.Setting,
            dataPath = _diag.Store.Path,
            audition = a is null ? null : new
            {
                slot = a.Slot, id = a.LibraryId, name = a.LibraryName, original = a.OriginalName,
                userPreset = a.UserPreset, changed = a.Changed,
            },
        };
    }

    // ---------------- 连接与加载 ----------------

    public void Start()
    {
        _svc.Start();
        if (!_svc.TryConnectNow()) OnConnectionChanged(false);
    }

    private void OnConnectionChanged(bool connected)
    {
        State.Connected = connected;
        if (connected)
        {
            State.Status = L.T("已连接", "Connected");
            State.Message = "";
            _ = LoadAllAsync();
        }
        else
        {
            State.Status = L.T("未找到基站 — 插上 USB 会自动连接", "Base station not found — it connects automatically when plugged in");
            State.Battery = State.Headset = "—";
            State.HeadsetOnline = false;
            State.Dirty = false;
            State.Audition = null;
        }
        SummaryChanged?.Invoke();
    }

    /// <summary>从设备读全部设置（连上、耳机上线、点“重新读取设备”时）。</summary>
    public async Task LoadAllAsync()
    {
        try
        {
            await _s.LoadingAsync(async () =>
            {
                await RefreshStatusAsync();
                if (!State.HeadsetOnline)
                {
                    State.Message = L.T("耳机未开机：开机或放回底座后自动读取设置", "Headset is off: settings are read automatically once it is on or docked");
                    return;
                }
                await Eq.LoadNamesAsync();
                await Eq.LoadActiveSlotAsync();
                await Settings.LoadAsync();

                var baseFw = await _s.RunAsync(d => d.GetBaseFirmwareAsync());
                string hsFw;
                try { hsFw = await _s.RunAsync(d => d.GetHeadsetFirmwareAsync()) ?? "?"; }
                catch (A50Exception) { hsFw = L.T("放回底座后可读取", "readable when docked"); }
                State.Firmware = L.T($"基站固件 {baseFw} · 耳机固件 {hsFw}", $"Base firmware {baseFw} · Headset firmware {hsFw}");
                State.Message = "";
            });
        }
        catch (Exception ex) { _s.ShowError(ex); }
        finally { SummaryChanged?.Invoke(); }
    }

    private async Task RefreshStatusAsync()
    {
        var hs = await _s.RunAsync(d => d.GetHeadsetStatusAsync());
        ApplyHeadset(hs!.IsOn, hs.IsDocked);
        if (!State.HeadsetOnline) return;
        var bat = await _s.RunAsync(d => d.GetBatteryAsync());
        State.Battery = BatteryText(bat!.Percent, bat.IsCharging);
        State.ActivePreset = await _s.RunAsync(d => d.GetActiveEqAsync());
    }

    private void ApplyHeadset(bool on, bool docked)
    {
        State.HeadsetOnline = on || docked;
        State.Headset = (on, docked) switch
        {
            (true, true) => L.T("开机 · 在底座", "On · Docked"),
            (true, false) => L.T("开机", "On"),
            (false, true) => L.T("关机 · 在底座", "Off · Docked"),
            _ => L.T("关机", "Off"),
        };
        if (!State.HeadsetOnline)
        {
            State.Battery = "—";
            State.Audition = null;
        }
    }

    private async void OnSample(Sample s)
    {
        if (!State.Connected || _s.Loading || !s.Base || s.On is null || s.Docked is null) return;
        try
        {
            bool wasOnline = State.HeadsetOnline;
            int oldPreset = State.ActivePreset;
            ApplyHeadset(s.On.Value, s.Docked.Value);
            if (s.Battery is int b) State.Battery = BatteryText(b, s.Charging == true);
            if (s.Eq is int eq and >= 1 and <= 3) State.ActivePreset = eq;
            if (State.HeadsetOnline && !wasOnline) { await LoadAllAsync(); return; }
            // 在耳机上按键切了 EQ，同步显示
            if (State.ActivePreset != oldPreset && State.HeadsetOnline)
                await _s.LoadingAsync(Eq.LoadActiveSlotAsync);
            SummaryChanged?.Invoke();
        }
        catch (Exception ex) { _s.ShowError(ex); }
    }

    private static string BatteryText(int percent, bool charging) => charging ? $"{percent}% ⚡" : $"{percent}%";
}
