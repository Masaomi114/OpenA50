namespace OpenA50.Model;

/// <summary>一段 EQ：增益（dB）、中心频率（Hz，0 = 还没读到）、带宽（中心频率的倍数 × 4096，首末段为 0）。</summary>
public sealed record BandState(int Gain, int Hz, int Bw);

/// <summary>试听中：套用前那个槽位的样子（撤销时写回）。</summary>
public sealed record AuditionState(int Slot, EqCurve Original, string OriginalName, bool WasDirty,
    string LibraryId, string LibraryName, bool UserPreset)
{
    /// <summary>试听期间动过曲线。</summary>
    public bool Changed { get; set; }
    /// <summary>试听期间改了 EQ 以外的设置（麦克风、改名等）：撤销后仍然需要保存。</summary>
    public bool OtherChanged { get; set; }
}

/// <summary>
/// 界面看到的全部状态（只在 UI 线程上改）。任何一项变了都触发 <see cref="Changed"/>，
/// 由网页桥合并推送、托盘刷新文字。设备通信不在这里，见各个 Controller。
/// </summary>
public sealed class AppState
{
    public event Action? Changed;

    private bool _connected, _headsetOnline, _dirty;
    private string _status = L.T("正在查找基站…", "Looking for the base station…"), _battery = "—", _headset = "—", _firmware = "", _message = "";
    private int _activePreset, _noiseGate, _micLevel, _sideTone, _balance, _alertVolume;
    private AuditionState? _audition;

    public string[] PresetNames { get; } = [L.T("预设 1", "Preset 1"), L.T("预设 2", "Preset 2"), L.T("预设 3", "Preset 3")];
    public BandState[] Bands { get; } = [.. Enumerable.Range(0, 5).Select(_ => new BandState(0, 0, 0))];

    public bool Connected { get => _connected; set => Set(ref _connected, value); }
    public bool HeadsetOnline { get => _headsetOnline; set => Set(ref _headsetOnline, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public string Battery { get => _battery; set => Set(ref _battery, value); }
    public string Headset { get => _headset; set => Set(ref _headset, value); }
    public string Firmware { get => _firmware; set => Set(ref _firmware, value); }
    public string Message { get => _message; set => Set(ref _message, value); }
    /// <summary>有改动还没“保存到耳机”。</summary>
    public bool Dirty { get => _dirty; set => Set(ref _dirty, value); }
    public int ActivePreset { get => _activePreset; set => Set(ref _activePreset, value); }
    public int NoiseGate { get => _noiseGate; set => Set(ref _noiseGate, value); }
    public int MicLevel { get => _micLevel; set => Set(ref _micLevel, value); }
    public int SideTone { get => _sideTone; set => Set(ref _sideTone, value); }
    /// <summary>0–255，0 = 全语音，255 = 全游戏。</summary>
    public int Balance { get => _balance; set => Set(ref _balance, value); }
    public int AlertVolume { get => _alertVolume; set => Set(ref _alertVolume, value); }
    public AuditionState? Audition { get => _audition; set { _audition = value; Touch(); } }

    public string ActivePresetName => ActivePreset is >= 1 and <= 3 ? PresetNames[ActivePreset - 1] : "—";

    public string TrayText => Connected
        ? L.T($"A50 · 电量 {Battery} · EQ {ActivePresetName}", $"A50 · Battery {Battery} · EQ {ActivePresetName}")
        : L.T("A50 · 未连接", "A50 · Not connected");

    public void SetPresetName(int preset, string name)
    {
        if (PresetNames[preset - 1] == name) return;
        PresetNames[preset - 1] = name;
        Touch();
    }

    public void SetBand(int index, BandState b)
    {
        if (Bands[index] == b) return;
        Bands[index] = b;
        Touch();
    }

    public int[] Gains() => [.. Bands.Select(b => b.Gain)];

    /// <summary>某处改了内部可变的内容（比如试听的 Changed 标记），通知界面重新取状态。</summary>
    public void Touch() => Changed?.Invoke();

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Touch();
    }
}
