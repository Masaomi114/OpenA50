using System.Buffers.Binary;
using System.Text;

namespace OpenA50.Core;

/// <summary>A50 Gen4 基站的指令封装。同一时间只允许一个请求在路上。</summary>
public sealed class A50Device : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3); // 保存设置要 2 秒多
    private readonly IHidTransport _ch;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _timeout;

    internal A50Device(IHidTransport ch, TimeSpan? timeout = null)
    {
        _ch = ch;
        _timeout = timeout ?? DefaultTimeout;
    }

    public static A50Device? TryOpen()
    {
        var path = HidChannel.FindDevicePath(A50Protocol.VendorId, A50Protocol.ProductId, A50Protocol.UsagePage);
        return path is null ? null : new A50Device(HidChannel.Open(path));
    }

    public void Dispose() => _ch.Dispose();

    // ---------- 状态 ----------

    public async Task<BatteryStatus> GetBatteryAsync()
    {
        var d = await RequestAsync(Cmd.GetBattery);
        return new BatteryStatus((d[0] & 0x80) != 0, d[0] & 0x7F);
    }

    public async Task<HeadsetStatus> GetHeadsetStatusAsync()
    {
        var d = await RequestAsync(Cmd.GetHeadsetStatus);
        return new HeadsetStatus(IsOn: (d[0] & 0x02) != 0, IsDocked: (d[0] & 0x01) != 0);
    }

    public async Task<string> GetBaseFirmwareAsync()
    {
        var info = await RequestAsync(Cmd.GetDeviceInfo);
        var minor = await RequestAsync(Cmd.GetBaseFirmwareMinor);
        return $"{BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(21))}.{minor[0]}";
    }

    public async Task<string> GetHeadsetFirmwareAsync()
    {
        var major = await RequestAsync(Cmd.GetHeadsetFirmwareMajor, [0x0A]);
        var minor = await RequestAsync(Cmd.GetHeadsetFirmwareMinor, [0x0A]);
        return $"{BinaryPrimitives.ReadUInt32LittleEndian(major)}.{minor[0]}";
    }

    // ---------- 读内存（只读，诊断用；见 docs/protocol.md） ----------

    /// <summary>读基站 RAM（0x0A，走 USB）。一次最多 48 字节，只允许 0x20000000–0x2001FFFF。</summary>
    public Task<byte[]> ReadBaseMemoryAsync(uint addr, int count)
    {
        if (count is < 1 or > 48) throw new ArgumentOutOfRangeException(nameof(count));
        if (addr < 0x20000000 || addr + (uint)count > 0x20020000) throw new ArgumentOutOfRangeException(nameof(addr));
        var payload = new byte[5];
        payload[0] = (byte)count;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(1), addr);
        return TakeAsync(RequestAsync(Cmd.ReadBaseMemory, payload, minLength: count), count);
    }

    /// <summary>
    /// 读耳机 RAM（0x8A，经基站转发）。一次最多 15 字节（无线回应更长会断链），只允许 0x20000000–0x20001FFF。
    /// 必须带超时字节：不带会让基站 HID 线程卡死约 72 分钟。
    /// </summary>
    public Task<byte[]> ReadHeadsetMemoryAsync(uint addr, int count)
    {
        if (count is < 1 or > 15) throw new ArgumentOutOfRangeException(nameof(count));
        if (addr < 0x20000000 || addr + (uint)count > 0x20002000) throw new ArgumentOutOfRangeException(nameof(addr));
        var payload = new byte[6];
        payload[0] = 0x0A; // 超时 1 秒
        payload[1] = (byte)count;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(2), addr);
        return TakeAsync(RequestAsync(Cmd.ReadHeadsetMemory, payload, minLength: count), count);
    }

    private static async Task<byte[]> TakeAsync(Task<byte[]> t, int count) => (await t.ConfigureAwait(false))[..count];

    // ---------- EQ ----------

    public async Task<int> GetActiveEqAsync() => (await RequestAsync(Cmd.GetActiveEq))[0];

    public Task SetActiveEqAsync(int preset)
    {
        CheckPreset(preset);
        return RequestAsync(Cmd.SetActiveEq, [(byte)preset], index: preset);
    }

    public async Task<string> GetEqNameAsync(int preset)
    {
        CheckPreset(preset);
        var d = await RequestAsync(Cmd.GetEqName, [(byte)preset, 0], index: preset);
        return A50Protocol.ReadCString(d.AsSpan(2));
    }

    public Task SetEqNameAsync(int preset, string name)
    {
        CheckPreset(preset);
        var bytes = Encoding.UTF8.GetBytes(name.Trim());
        if (bytes.Length == 0 || bytes.Length > A50Protocol.MaxNameBytes)
            throw new ArgumentException(L.T($"名称需为 1–{A50Protocol.MaxNameBytes} 个字节", $"The name must be 1–{A50Protocol.MaxNameBytes} bytes"));
        var payload = new byte[2 + bytes.Length + 1];
        payload[0] = (byte)preset;
        payload[1] = (byte)(bytes.Length + 1);
        bytes.CopyTo(payload, 2);
        return RequestAsync(Cmd.SetEqName, payload, index: preset);
    }

    public async Task<EqGains> GetEqGainsAsync(int preset)
    {
        CheckPreset(preset);
        var d = await RequestAsync(Cmd.GetEqGain, [(byte)preset], index: preset);
        var active = new int[5];
        var saved = new int[5];
        for (int i = 0; i < 5; i++)
        {
            active[i] = d[2 + i] - A50Protocol.EqDbOffset;
            saved[i] = d[7 + i] - A50Protocol.EqDbOffset;
        }
        return new EqGains(active, saved);
    }

    public Task SetEqGainsAsync(int preset, IReadOnlyList<int> gainsDb)
    {
        CheckPreset(preset);
        if (gainsDb.Count != 5) throw new ArgumentException(L.T("需要 5 个频段", "5 bands are required"));
        var payload = new byte[6];
        payload[0] = (byte)preset;
        for (int i = 0; i < 5; i++)
            payload[1 + i] = (byte)(Math.Clamp(gainsDb[i], A50Protocol.EqMinDb, A50Protocol.EqMaxDb) + A50Protocol.EqDbOffset);
        return RequestAsync(Cmd.SetEqGain, payload, index: preset);
    }

    public async Task<EqBand> GetEqBandAsync(int preset, int band)
    {
        CheckPreset(preset);
        var d = await RequestAsync(Cmd.GetEqFreqBw, [(byte)preset, (byte)band], index: preset);
        return new EqBand(
            CenterHz: BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(7)),
            Bandwidth: BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(3)));
    }

    /// <summary>
    /// 改某一段的中心频率和带宽（0x6F，eh-fifty 的 SET_EQ_PRESET_FREQ_AND_BW）。
    /// 第 1、5 段是搁架滤波，带宽必须为 0；2–4 段带宽 409–12288（中心频率的 0.1–3 倍 × 4096）。
    /// </summary>
    public async Task SetEqBandAsync(int preset, int band, int centerHz, int bandwidth)
    {
        CheckPreset(preset);
        if (band is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(band));
        centerHz = Math.Clamp(centerHz, A50Protocol.EqMinHz, A50Protocol.EqMaxHz);
        bandwidth = band is 1 or 5 ? 0 : Math.Clamp(bandwidth, A50Protocol.EqMinBw, A50Protocol.EqMaxBw);
        var payload = new byte[6];
        payload[0] = (byte)preset;
        payload[1] = (byte)band;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), (ushort)bandwidth);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4), (ushort)centerHz);
        // 频率越界时固件回状态 01（HID_ERROR_FC_NOT_VALID），会抛异常；回应怎么认见 A50Protocol.Specs
        await RequestAsync(Cmd.SetEqFreqBw, payload);
    }

    // ---------- 麦克风 / 混音 ----------

    public async Task<NoiseGateMode> GetNoiseGateAsync()
        => (NoiseGateMode)(await RequestAsync(Cmd.GetNoiseGate))[1];

    public Task SetNoiseGateAsync(NoiseGateMode mode)
        // 这条指令的回应回显的是模式值而不是命令号
        => RequestAsync(Cmd.SetNoiseGate, [(byte)mode]);

    public async Task<int> GetSliderAsync(Slider s)
        => (await RequestAsync(Cmd.GetSlider, [(byte)s], index: (int)s))[2];

    public Task SetSliderAsync(Slider s, int percent)
        => RequestAsync(Cmd.SetSlider, [(byte)s, (byte)Math.Clamp(percent, 0, 100)], index: (int)s);

    /// <summary>0 = 全部语音，255 = 全部游戏。</summary>
    public async Task<int> GetDefaultBalanceAsync() => (await RequestAsync(Cmd.GetDefaultBalance, [0]))[0];

    public Task SetDefaultBalanceAsync(int value)
        => RequestAsync(Cmd.SetDefaultBalance, [(byte)Math.Clamp(value, 0, 255)]);

    public async Task<int> GetAlertVolumeAsync() => (await RequestAsync(Cmd.GetAlertVolume, [0]))[0];

    public Task SetAlertVolumeAsync(int percent)
        => RequestAsync(Cmd.SetAlertVolume, [(byte)Math.Clamp(percent, 0, 100)]);

    /// <summary>把当前生效的设置写进设备闪存（断电后保留）。</summary>
    public Task SaveAsync() => RequestAsync(Cmd.SaveValues);

    // ---------- 底层 ----------

    private static void CheckPreset(int preset)
    {
        if (preset is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(preset), L.T("EQ 预设只有 1–3", "EQ presets are 1–3"));
    }

    private Task<byte[]> RequestAsync(Cmd cmd, int index = -1) => RequestAsync(cmd, [], index);

    /// <summary>
    /// 发一条命令并等它的回应。回应怎么认由 <see cref="A50Protocol.Specs"/> 决定；
    /// 混进来的别的报文（例如上一条命令迟到的回应）丢弃后继续读，超时抛 TimeoutException。
    /// 返回数据部分：长度字段可信时按它截断，否则给整段（61 字节）。
    /// </summary>
    private async Task<byte[]> RequestAsync(Cmd cmd, byte[] payload, int index = -1, int minLength = -1)
    {
        var spec = A50Protocol.Specs[cmd];
        var request = A50Protocol.BuildRequest(cmd, payload);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var cts = new CancellationTokenSource(_timeout);
            _ch.Flush();
            try { await _ch.WriteAsync(request, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw new TimeoutException(L.T($"基站不接收指令（命令 0x{(byte)cmd:X2}）", $"The base station is not accepting commands (command 0x{(byte)cmd:X2})")); }
            while (true)
            {
                byte[] raw;
                try { raw = await _ch.ReadAsync(cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw new TimeoutException(L.T($"设备没有回应（命令 0x{(byte)cmd:X2}）", $"No response from the device (command 0x{(byte)cmd:X2})")); }

                if (A50Protocol.Parse(raw) is not { } r || !spec.Matches(cmd, r, index, minLength)) continue;
                if (r.Accepted) return [];
                int need = Math.Max(spec.Min, minLength);
                return r.DeclaredLength >= need ? r.Declared : r.Data;
            }
        }
        finally { _gate.Release(); }
    }
}
