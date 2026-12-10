namespace OpenA50.Diagnostics.Rules;

/// <summary>设备自己的日志行 → 事件（基站的无线错误、耳机的开关 / 电量计异常），以及掉线时附带的日志摘要。</summary>
public sealed class LogRules(DiagContext ctx)
{
    private readonly Queue<long> _radioErrAt = new();

    public static bool IsRadioError(string line)
        => line.Contains("Sequence mismatch", StringComparison.OrdinalIgnoreCase)
        || (line.Contains("Avnera", StringComparison.OrdinalIgnoreCase)
            && (line.Contains("fail", StringComparison.OrdinalIgnoreCase) || line.Contains("exceeded", StringComparison.OrdinalIgnoreCase)));

    private static bool Has(string line, string s) => line.Contains(s, StringComparison.OrdinalIgnoreCase);

    /// <summary>基站日志。单条无线错误很常见，只有 1 分钟内连续出现才算“链路不稳定”。</summary>
    public void OnBaseLines(IReadOnlyList<DevLogLine> lines)
    {
        foreach (var l in lines)
        {
            if (l.Approx) continue; // 启动时补读的旧内容，时间不准，不生成事件
            if (IsRadioError(l.Line))
            {
                _radioErrAt.Enqueue(l.Ts);
                while (_radioErrAt.Count > 0 && l.Ts - _radioErrAt.Peek() > 60_000) _radioErrAt.Dequeue();
                if (_radioErrAt.Count >= 3)
                {
                    ctx.Sink.Emit("radio_unstable", "warn", L.T("无线链路不稳定", "Wireless link unstable"),
                        L.T($"基站在 1 分钟内记录到 {_radioErrAt.Count} 次无线错误（最近一条：{l.Line}）。", $"The base logged {_radioErrAt.Count} wireless errors within a minute (latest: {l.Line})."),
                        L.T("耳机和基站之间的 2.4G 信号差：距离远、有遮挡，或者附近有路由器、无线接收器干扰。接下来可能会断音或掉线。", "Poor 2.4 GHz signal between headset and base: distance, obstacles, or interference from routers and wireless receivers. Audio dropouts or disconnects may follow."),
                        L.T("靠近基站一些，或者把基站挪到开阔、视线可及的位置，远离路由器和其他 USB 无线接收器。", "Move closer to the base, or put it somewhere open with line of sight, away from routers and other USB wireless receivers."),
                        new { line = l.Line, count = _radioErrAt.Count }, notify: false, dedupeMs: 600_000);
                }
            }
            // 正常关机 / 开机时基站都会记一条 "Avnera message timeout"（实测 2026-12-03），不当作错误
            else if (l.Line.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase) && !Has(l.Line, "message timeout"))
            {
                ctx.Sink.Emit("base_log_error", "info", L.T("基站日志报错", "Base station log error"), l.Line, L.T("基站固件自己记录的错误，含义还在收集中。", "An error logged by the base firmware itself; its meaning is still being collected."), "",
                    new { line = l.Line }, notify: false, dedupeMs: 1_800_000, dedupeKey: "base_log_error:" + l.Line);
            }
        }
    }

    /// <summary>耳机日志。对应“关不掉”的三个假设和“自己关机”。</summary>
    public void OnHeadsetLines(IReadOnlyList<DevLogLine> lines)
    {
        foreach (var l in lines)
        {
            if (l.Approx) continue;
            var t = l.Line;
            if (Has(t, "I/O expander") || Has(t, "TCA9555"))
                ctx.Sink.Emit("hs_expander_fail", "warn", L.T("耳机读取开关芯片失败", "Headset failed to read the switch chip"),
                    L.T($"耳机日志：{t}", $"Headset log: {t}"),
                    L.T("电源开关和按键的信号要经过 I/O 扩展芯片（TCA9555）。这一刻固件读它失败了，如果你正好在拨开关或按键，这次操作会被丢掉——这正是“拨了关机却没关”的怀疑原因之一。", "The power switch and buttons go through an I/O expander (TCA9555). The firmware failed to read it just now; if you were flipping the switch or pressing a button, that input was lost — one suspected cause of \"switched off but it stayed on\"."),
                    L.T("如果刚才你拨了开关没反应，再拨一次。经常出现的话，说明耳机内部这颗芯片或它的连接不稳定。", "If the switch did nothing just now, flip it again. If this happens often, that chip or its connection inside the headset is unreliable."),
                    new { line = t }, notify: false, dedupeMs: 60_000);
            else if (Has(t, "in(ignored)") || Has(t, "in(exp)(ignored)"))
                ctx.Sink.Emit("hs_input_ignored", "warn", L.T("耳机忽略了一次开关 / 按键输入", "Headset ignored a switch / button input"),
                    L.T($"耳机日志：{t}", $"Headset log: {t}"),
                    L.T("耳机固件当时处在不处理这个输入的状态（例如正在开机、和基站同步），这次拨动或按键被丢掉了。", "The headset firmware was in a state that ignores this input (e.g. booting, syncing with the base), so the switch or button press was dropped."),
                    L.T("如果刚才你拨了关机没反应，再拨一次。", "If switching off did nothing just now, flip the switch again."),
                    new { line = t }, notify: false, dedupeMs: 30_000);
            else if (Has(t, "Batt gauge") && Has(t, "resetting"))
                ctx.Sink.Emit("hs_gauge_reset", "error", L.T("耳机电量计异常，耳机自己重启了", "Headset fuel gauge fault: the headset restarted itself"),
                    L.T($"耳机日志：{t}", $"Headset log: {t}"),
                    L.T("耳机固件发现电量计（BQ27421）没有响应或发生了复位，于是主动重启整个耳机。这会表现为“耳机突然自己关机 / 断开”，之后电量读数也可能跳变。", "The headset firmware found the fuel gauge (BQ27421) unresponsive or reset and restarted the whole headset. It looks like \"the headset suddenly turned off / disconnected\", and the battery reading may jump afterwards."),
                    L.T("偶尔一次不用管。频繁发生多半是电池或电量计接触不良 / 老化，建议做一次完整的充放电校准；仍然频繁就需要售后。", "Once in a while is fine. If frequent, the battery or gauge connection is probably poor or aging: do a full charge/discharge calibration; if it persists, contact support."),
                    new { line = t }, notify: true, dedupeMs: 60_000);
            else if (Has(t, "fail") || Has(t, "error"))
                ctx.Sink.Emit("hs_log_error", "info", L.T("耳机日志报错", "Headset log error"), t, L.T("耳机固件自己记录的错误，含义还在收集中。", "An error logged by the headset firmware itself; its meaning is still being collected."), "",
                    new { line = t }, notify: false, dedupeMs: 1_800_000, dedupeKey: "hs_log_error:" + t);
        }
    }

    public sealed record LinkLogInfo(string Note, int RadioErrors, string[] Lines);

    /// <summary>一段时间内的基站日志摘要，附到掉线事件上。</summary>
    public LinkLogInfo LinkLog(long from, long to)
    {
        if (ctx.BaseLogSupported() != true) return new("", 0, []);
        List<DevLogLine> log;
        try { log = ctx.Store.DevLog(from, to + 2_000, "base", 60); }
        catch { return new("", 0, []); }
        int errs = log.Count(l => IsRadioError(l.Line));
        bool disc = log.Any(l => Has(l.Line, "slave disconnected"));
        string note = errs > 0
            ? L.T($"基站日志：这段时间记录到 {errs} 次无线错误，说明无线链路出了问题。", $"Base log: {errs} wireless errors in this period, so the radio link had problems.")
            : disc ? L.T("基站日志：只记录到“耳机断开”，之前没有无线错误，更像是耳机那边主动断开（关机或重启），而不是信号变差。", "Base log: only \"headset disconnected\" with no wireless errors before it — more likely the headset disconnected on its own side (shutdown or restart) than a weak signal.")
            : "";
        return new(note, errs, [.. log.Select(Format)]);
    }

    public static string Format(DevLogLine l) => $"{DateTimeOffset.FromUnixTimeMilliseconds(l.Ts).ToLocalTime():HH:mm:ss}  {l.Line}";

    /// <summary>
    /// 判断这次离线是不是自动休眠：最近 2 分钟的耳机日志里有动作记录（accel），
    /// 最后一次动作在 12–45 秒前（实测休眠发生在静止约 20 秒后），而且离线前没有拨开关、没有无线错误。
    /// 是的话返回静止了多久，否则 null。
    /// </summary>
    public long? SleepCheck(long now)
    {
        if (!ctx.HeadsetLogEnabled()) return null;
        List<DevLogLine> hs;
        try { hs = ctx.Store.DevLog(now - 120_000, now, "headset", 200); } catch { return null; }
        if (hs.Any(l => Has(l.Line, "power_switch(off)") && now - l.Ts < 15_000)) return null;
        var motion = hs.LastOrDefault(l => Has(l.Line, "accel") && !l.Approx);
        if (motion is null) return null;
        long still = now - motion.Ts;
        if (still is < 12_000 or > 45_000) return null;
        if (LinkLog(now - 20_000, now).RadioErrors > 0) return null;
        return still;
    }
}
