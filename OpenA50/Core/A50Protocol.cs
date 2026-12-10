using System.Text;

namespace OpenA50.Core;

// 协议来源：eh-fifty（MIT，https://github.com/tdryer/eh-fifty）的逆向结果，
// 并已在 Windows 上用真机（基站 PID 002C）验证：0x02 即 HID 报文 ID。
//
// 请求：[0x02, 命令, (载荷长度, 载荷...)]，补零到 64 字节
// 回应：[0x02, 状态, 数据长度, 数据...]  状态：0=无回应 1=错误 2=成功

public enum NoiseGateMode : byte
{
    Streaming = 0, // 直播（门限最低）
    Night = 1,     // 夜间
    Home = 2,      // 居家
    Tournament = 3 // 比赛（门限最高）
}

public enum Slider : byte
{
    StreamMic = 0, StreamChat = 1, StreamGame = 2, StreamAux = 3,
    Mic = 4,       // 麦克风音量
    SideTone = 5   // 侧音（耳机里听到自己的声音）
}

public static class A50ProtocolLimits
{
    public const int MinDb = -7, MaxDb = 7;
}

public sealed record BatteryStatus(bool IsCharging, int Percent);
public sealed record HeadsetStatus(bool IsOn, bool IsDocked);
public sealed record EqGains(int[] Active, int[] Saved);
public sealed record EqBand(int CenterHz, int Bandwidth);

public class A50Exception(string message, string? code = null) : Exception(message)
{
    /// <summary>设备返回的原始错误码（如 HID_ERROR_SLAVE_TIMEOUT）；不是设备报错时为 null。</summary>
    public string? Code { get; } = code;
}
/// <summary>耳机关机且不在底座上，基站联系不到耳机。</summary>
public sealed class HeadsetOfflineException(string message) : A50Exception(message, "HID_ERROR_SLAVE_NO_SLAVE");

internal enum Cmd : byte
{
    GetDeviceInfo = 0x03,
    ReadBaseMemory = 0x0A,
    ReadHeadsetMemory = 0x8A,
    GetHeadsetStatus = 0x54,
    GetBaseFirmwareMinor = 0x55,
    SaveValues = 0x61,
    SetSlider = 0x62,
    SetEqGain = 0x63,
    SetNoiseGate = 0x64,
    SetActiveEq = 0x67,
    GetSlider = 0x68,
    GetEqGain = 0x69,
    GetNoiseGate = 0x6A,
    GetActiveEq = 0x6C,
    SetEqName = 0x6D,
    GetEqName = 0x6E,
    SetEqFreqBw = 0x6F,
    GetEqFreqBw = 0x70,
    GetBalance = 0x72,
    SetDefaultBalance = 0x73,
    SetAlertVolume = 0x76,
    GetDefaultBalance = 0x77,
    GetAlertVolume = 0x7A,
    GetBattery = 0x7C,
    GetHeadsetFirmwareMinor = 0xD6,
    GetHeadsetFirmwareMajor = 0xDA,
}

/// <summary>
/// 一条回应。Data 是报文第 3 字节之后的全部内容（61 字节），不按长度字段截断：
/// HeadsetControl 实测这个固件的长度字段偶尔不准，所以只有“不回显命令号”的读命令才用它判断够不够长。
/// </summary>
internal readonly record struct Reply(byte Status, int DeclaredLength, byte[] Data)
{
    public bool Accepted => Status == A50Protocol.StatusAccepted;
    public bool HasData => Status == A50Protocol.StatusOk;
    /// <summary>按长度字段截出来的数据（只在长度字段可信时用）。</summary>
    public byte[] Declared => Data[..Math.Min(DeclaredLength, Data.Length)];
}

/// <summary>怎么认出某条命令的回应（集中在 <see cref="A50Protocol.Specs"/> 一张表里）。</summary>
internal sealed record ReplySpec(bool Ack, int Min = 0, bool Echo = false, bool Indexed = false)
{
    /// <summary>读命令：必须带数据（状态 02）。</summary>
    public static ReplySpec Data(int min, bool echo = false, bool indexed = false) => new(false, min, echo, indexed);
    /// <summary>写命令：状态 00（已接受）或状态 02 都算成功；状态 02 时按需检查回显。</summary>
    public static ReplySpec Write(bool echo = false, bool indexed = false) => new(true, 0, echo, indexed);

    /// <summary>这份报文是不是这条命令的回应。index = 请求里的预设号 / 滑条号（不需要时为 -1）。</summary>
    public bool Matches(Cmd cmd, Reply r, int index, int minOverride = -1)
    {
        if (Ack && r.Accepted) return true;
        if (!r.HasData) return false;
        if (Echo && r.Data[0] != (byte)cmd) return false;
        if (Indexed && index >= 0 && r.Data[1] != index) return false;
        // 回显了命令号的回应已经能认出来，不再看长度字段；其他读命令还要长度够
        int min = minOverride >= 0 ? minOverride : Min;
        return Echo || r.DeclaredLength >= min;
    }
}

internal static class A50Protocol
{
    public const ushort VendorId = 0x9886;
    public const ushort ProductId = 0x002C;
    public const ushort UsagePage = 0xFF32;
    public const byte ReportId = 0x02;
    public const byte StatusAccepted = 0x00, StatusError = 0x01, StatusOk = 0x02;
    public const int EqDbOffset = 12;
    public const int EqMinDb = -7, EqMaxDb = 7;
    /// <summary>频点范围（Hz）和带宽范围（中心频率的倍数 × 4096，0.1–3.0 倍），来自 eh-fifty。</summary>
    public const int EqMinHz = 80, EqMaxHz = 15000, EqMinBw = 409, EqMaxBw = 12288;
    public const int MaxNameBytes = 20;

    /// <summary>
    /// 每条命令的回应怎么认。读命令要数据；写命令和 HeadsetControl 一样宽松：
    /// 状态 00 或者回显了命令号（带预设号 / 滑条号的再核对一下编号）都算成功。
    /// </summary>
    public static readonly IReadOnlyDictionary<Cmd, ReplySpec> Specs = new Dictionary<Cmd, ReplySpec>
    {
        [Cmd.GetDeviceInfo] = ReplySpec.Data(25),
        [Cmd.GetBaseFirmwareMinor] = ReplySpec.Data(1),
        [Cmd.GetHeadsetFirmwareMajor] = ReplySpec.Data(4),
        [Cmd.GetHeadsetFirmwareMinor] = ReplySpec.Data(1),
        [Cmd.ReadBaseMemory] = ReplySpec.Data(1),     // 长度按请求的字节数另算
        [Cmd.ReadHeadsetMemory] = ReplySpec.Data(1),
        [Cmd.GetHeadsetStatus] = ReplySpec.Data(1),
        [Cmd.GetBattery] = ReplySpec.Data(1),
        [Cmd.GetActiveEq] = ReplySpec.Data(1),
        [Cmd.SetActiveEq] = ReplySpec.Write(echo: true, indexed: true),
        [Cmd.GetEqName] = ReplySpec.Data(2, echo: true, indexed: true),
        [Cmd.SetEqName] = ReplySpec.Write(echo: true, indexed: true),
        [Cmd.GetEqGain] = ReplySpec.Data(12, echo: true, indexed: true),
        [Cmd.SetEqGain] = ReplySpec.Write(echo: true, indexed: true),
        [Cmd.GetEqFreqBw] = ReplySpec.Data(11, echo: true, indexed: true),
        [Cmd.SetEqFreqBw] = ReplySpec.Write(echo: true),
        [Cmd.GetNoiseGate] = ReplySpec.Data(2, echo: true),
        [Cmd.SetNoiseGate] = ReplySpec.Write(),       // 回显的是模式值而不是命令号
        [Cmd.GetSlider] = ReplySpec.Data(3, echo: true, indexed: true),
        [Cmd.SetSlider] = ReplySpec.Write(echo: true, indexed: true),
        [Cmd.GetDefaultBalance] = ReplySpec.Data(1),
        [Cmd.SetDefaultBalance] = ReplySpec.Write(echo: true),
        [Cmd.GetAlertVolume] = ReplySpec.Data(1),
        [Cmd.SetAlertVolume] = ReplySpec.Write(echo: true),
        [Cmd.SaveValues] = ReplySpec.Write(echo: true),
        [Cmd.GetBalance] = ReplySpec.Data(1),
    };

    public static byte[] BuildRequest(Cmd cmd, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > HidChannel.ReportLength - 3) throw new ArgumentException(L.T("载荷过长", "Payload too long"));
        var r = new byte[HidChannel.ReportLength];
        r[0] = ReportId;
        r[1] = (byte)cmd;
        if (payload.Length > 0)
        {
            r[2] = (byte)payload.Length;
            payload.CopyTo(r.AsSpan(3));
        }
        return r;
    }

    /// <summary>解析一份输入报文。设备报错则抛异常；不是本接口的回应返回 null。</summary>
    public static Reply? Parse(byte[] r)
    {
        if (r.Length < 3 || r[0] != ReportId) return null;
        var data = new byte[HidChannel.ReportLength - 3];
        r.AsSpan(3, Math.Min(data.Length, r.Length - 3)).CopyTo(data);
        switch (r[1])
        {
            case StatusOk:
            case StatusAccepted:
                return new Reply(r[1], r[2], data);
            case StatusError:
                var msg = ReadCString(data.AsSpan(4));
                if (msg.Length == 0) msg = L.T("未知错误", "unknown error");
                if (msg == "HID_ERROR_SLAVE_NO_SLAVE")
                    throw new HeadsetOfflineException(L.T("耳机未开机（或不在底座上）", "The headset is off (or not on the dock)"));
                throw new A50Exception(L.T("设备返回错误：", "The device returned an error: ") + Diagnostics.ErrorCodes.Short(msg), msg);
            default: return null;
        }
    }

    /// <summary>旧接口（测试用）：成功返回按长度字段截出的数据，状态 00 返回空数组。</summary>
    public static byte[]? ParseResponse(byte[] r) => Parse(r) is { } x ? (x.Accepted ? [] : x.Declared) : null;

    public static string ReadCString(ReadOnlySpan<byte> s)
    {
        int end = s.IndexOf((byte)0);
        if (end < 0) end = s.Length;
        return Encoding.UTF8.GetString(s[..end]);
    }
}
