using OpenA50.Core;
using static OpenA50.Diagnostics.Rules.DiagContext;

namespace OpenA50.Diagnostics.Rules;

/// <summary>Windows 这一层：A50 声卡在不在、默认播放设备是不是 A50；还有基站返回的错误码。</summary>
public sealed class AudioRules(DiagContext ctx)
{
    private int _badCount;
    private bool _badReported, _defaultAwayReported, _startupChecked;

    public void Reset() => _badCount = 0;

    public void Evaluate(Sample s)
    {
        var a = ctx.LastAudio;
        if (a is null) return;
        // 基站刚插上时 Windows 需要几秒建立声卡
        if (s.Ts - ctx.BaseUpAt < 15_000) return;
        var sink = ctx.Sink;

        if (!a.GameActive)
        {
            if (++_badCount >= 2 && !_badReported)
            {
                _badReported = true;
                var what = a.GamePresent
                    ? L.T($"基站连着，但 Windows 里的“Astro A50 Game”声卡状态是 {StateText(a.GameState)}。", $"The base is connected, but the \"Astro A50 Game\" sound device in Windows is {StateText(a.GameState)}.")
                    : L.T("基站连着，但 Windows 里找不到“Astro A50 Game”声卡。", "The base is connected, but Windows has no \"Astro A50 Game\" sound device.");
                sink.Emit("audio_missing", "error", L.T("系统层：A50 声卡不可用", "Windows: A50 sound device unavailable"), what,
                    a.GameState == "disabled" ? L.T("声卡在 Windows 里被禁用了。", "The sound device is disabled in Windows.") : L.T("Windows 音频驱动没有正确加载基站的声卡，或者被别的软件（音效软件、虚拟声卡）干扰。", "The Windows audio driver did not load the base's sound device properly, or other software (audio effects, virtual sound cards) interferes."),
                    a.GameState == "disabled" ? L.T("在“设置 → 系统 → 声音 → 所有声音设备”里重新启用 Astro A50 Game。", "Re-enable Astro A50 Game in Settings → System → Sound → All sound devices.") : L.T("拔插一次基站；如果还不行，在设备管理器里卸载 Astro A50 的音频设备后重新插上。", "Unplug and replug the base; if that does not help, uninstall the Astro A50 audio devices in Device Manager and plug it in again."),
                    new { audio = a }, notify: true);
            }
        }
        else
        {
            if (_badReported)
                sink.Emit("audio_back", "info", L.T("A50 声卡恢复", "A50 sound device back"), L.T("Windows 里的 Astro A50 Game 声卡恢复正常。", "The Astro A50 Game sound device in Windows is working again."), "", "", new { audio = a }, notify: false);
            _badCount = 0;
            _badReported = false;

            if (!a.GameIsDefault && !_defaultAwayReported)
            {
                _defaultAwayReported = true;
                sink.Emit("audio_default_away", "warn", L.T("默认播放设备不是 A50", "Default playback device is not the A50"),
                    L.T($"Windows 的默认播放设备现在是“{a.DefaultName}”，不是 A50。耳机连着也可能听不到声音。", $"The Windows default playback device is now \"{a.DefaultName}\", not the A50. You may hear nothing even though the headset is connected."),
                    L.T("插入了别的音频设备、某个程序切换了输出，或者 Windows 更新后重置了默认设备。", "Another audio device was plugged in, a program switched the output, or a Windows update reset the default device."),
                    L.T("点任务栏的音量图标，把输出切回“Astro A50 Game”。", "Click the volume icon on the taskbar and switch the output back to \"Astro A50 Game\"."),
                    new { audio = a }, notify: _startupChecked);
            }
            else if (a.GameIsDefault && _defaultAwayReported)
            {
                _defaultAwayReported = false;
                sink.Emit("audio_default_back", "info", L.T("默认播放设备切回 A50", "Default playback device is the A50 again"), L.T("Windows 的默认播放设备切回了 Astro A50 Game。", "The Windows default playback device is back to Astro A50 Game."), "", "", new { audio = a }, notify: false);
            }
        }
        _startupChecked = true;
    }

    private static string StateText(string st) => st switch
    {
        "disabled" => L.T("已禁用", "disabled"), "unplugged" => L.T("未插入", "unplugged"), "notpresent" => L.T("不存在", "not present"), "missing" => L.T("找不到", "missing"), _ => st,
    };
}

/// <summary>采样时基站返回了错误码（耳机不在线这类正常情况除外）。</summary>
public sealed class ErrorCodeRule(DiagContext ctx)
{
    public void Evaluate(Sample s)
    {
        if (s.Error is not { } code || code == "COMM" || ErrorCodes.IsBenign(code)) return;
        var info = ErrorCodes.Lookup(code);
        ctx.Sink.Emit("hid_error", "warn", L.T($"基站报错：{info?.Short ?? code}", $"Base station error: {info?.Short ?? code}"),
            info?.What ?? L.T($"基站返回了未知错误码 {code}。", $"The base returned an unknown error code {code}."),
            info?.Cause ?? L.T("未知。", "Unknown."), info?.Advice ?? L.T("偶尔一次可以忽略。", "Once in a while can be ignored."),
            new { code, sample = s }, notify: true, dedupeMs: 600_000, dedupeKey: "hid_error:" + code);
    }
}

/// <summary>基站连上 / 断开、电脑睡眠 / 唤醒 → 事件。</summary>
public sealed class ConnectionRules(DiagContext ctx)
{
    private long _lostAt, _suspendAt, _resumeAt;
    private bool _lostNotified;

    public void OnConnected()
    {
        long now = ctx.Sink.Now;
        ctx.BaseUpAt = now;
        if (_lostAt > 0)
        {
            long gap = now - _lostAt;
            ctx.Sink.Emit("base_back", "info", L.T($"基站重新连接（断开了 {Dur(gap)}）", $"Base station reconnected (was gone {Dur(gap)})"), L.T("基站重新出现并连接成功。", "The base station reappeared and connected."), "", "",
                new { gapMs = gap }, notify: _lostNotified);
        }
        else
        {
            ctx.Sink.Emit("base_up", "info", L.T("基站已连接", "Base station connected"), L.T("找到基站并连接成功。", "Found the base station and connected."), "", "", null, notify: false);
        }
        _lostAt = 0;
    }

    /// <param name="reason">removed = 基站从系统里消失；io = 还在但通信失败。</param>
    public void OnDisconnected(string reason, string detail, object? last)
    {
        long now = ctx.Sink.Now;
        var sink = ctx.Sink;
        _lostAt = now;
        long sinceResume = _resumeAt > 0 ? now - _resumeAt : -1;
        bool afterSleep = sinceResume is >= 0 and < 120_000;
        bool sleeping = _suspendAt > _resumeAt;
        var evidence = new { reason, detail, sinceResumeMs = sinceResume, last };

        if (sleeping)
        {
            // 睡眠时 USB 断电是正常的，不提醒
            sink.Emit("base_lost", "info", L.T("基站断开（电脑睡眠中）", "Base station disconnected (PC sleeping)"), L.T("电脑进入睡眠后，基站的 USB 连接断开。", "The base station's USB connection dropped after the PC went to sleep."), L.T("睡眠时 USB 断电，属于正常现象。", "USB loses power during sleep; this is normal."), "", evidence, notify: false);
            _lostNotified = false;
            return;
        }

        if (reason == "removed")
        {
            sink.Emit("base_lost", "error", L.T("基站断开了", "Base station disconnected"),
                L.T("基站（USB 设备）从系统里消失了，耳机的声音和控制都会中断。", "The base station (USB device) disappeared from Windows; audio and control are interrupted."),
                afterSleep
                    ? L.T($"电脑在 {Dur(sinceResume)} 前刚从睡眠唤醒：Windows 唤醒时可能重置了 USB，或者 USB 节能把基站挂起了。", $"The PC woke from sleep {Dur(sinceResume)} ago: Windows may have reset USB on wake, or USB power saving suspended the base.")
                    : L.T("USB 线松动、接口接触不良、USB 集线器/前置面板供电不足，或者基站自己重启了。", "Loose USB cable, poor port contact, an underpowered hub/front panel, or the base restarted itself."),
                afterSleep
                    ? L.T("在设备管理器里找到基站所在的“USB 根集线器”，在“电源管理”页取消“允许计算机关闭此设备以节约电源”。", "In Device Manager, find the \"USB Root Hub\" the base is on and, on the Power Management tab, untick \"Allow the computer to turn off this device to save power\".")
                    : L.T("换到机箱背后的 USB 口直接连接（不要用集线器和前置口），检查线有没有松；如果你没碰它却经常发生，留意是否和某些操作（开游戏、插别的设备）同时出现。", "Plug it directly into a rear USB port (no hubs or front panel) and check the cable. If it happens often without you touching it, watch whether it coincides with something (starting a game, plugging in another device)."),
                evidence, notify: true);
        }
        else if (now - ctx.BaseUpAt < 15_000)
        {
            // 基站刚插上、还在启动时第一条指令经常超时，自动重连即可，不算异常
            sink.Emit("base_settle", "info", L.T("基站刚连接时暂时没响应", "Base station not responding right after connecting"),
                L.T("基站刚连上，还没准备好回应指令（", "The base was just connected and is not ready for commands yet (") + detail + L.T("），程序已自动重连。", "); reconnected automatically."),
                L.T("基站插上后需要几秒钟启动。", "The base needs a few seconds to boot after being plugged in."), "", evidence, notify: false);
            _lostNotified = false;
            _lostAt = 0; // 不把它算作一次断开
            return;
        }
        else
        {
            sink.Emit("base_lost", "warn", L.T("和基站通信失败", "Communication with the base failed"),
                L.T("基站还在系统里，但这次通信失败了（", "The base is still present, but this exchange failed (") + detail + L.T("），程序已断开并自动重连。", "); disconnected and reconnected automatically."),
                L.T("基站正忙、固件短暂卡住，或者别的程序（如官方程序）同时在和基站通信。", "The base was busy, the firmware stalled briefly, or another program (such as the official app) was talking to the base at the same time."),
                L.T("一般会自动恢复；如果反复出现，关掉官方 Astro 程序，或者拔插一次基站。", "Usually recovers by itself; if it keeps happening, close the official Astro app or replug the base."),
                evidence, notify: true, dedupeMs: 300_000);
        }
        _lostNotified = true;
    }

    public void OnSuspend()
    {
        _suspendAt = ctx.Sink.Now;
        ctx.Sink.Emit("sleep", "info", L.T("电脑进入睡眠", "PC went to sleep"), "", "", "", null, notify: false);
    }

    public void OnResume()
    {
        _resumeAt = ctx.Sink.Now;
        ctx.Sink.Emit("resume", "info", L.T("电脑从睡眠唤醒", "PC woke from sleep"), "", "", "", null, notify: false);
    }
}
