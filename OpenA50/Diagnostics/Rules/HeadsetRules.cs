using static OpenA50.Diagnostics.Rules.DiagContext;

namespace OpenA50.Diagnostics.Rules;

/// <summary>耳机状态变化 → 事件：放上 / 拿起底座，离线（电量耗尽 / 自动休眠 / 关机或掉线），重新上线（唤醒 / 短暂掉线 / 开机）。</summary>
public sealed class HeadsetRules(DiagContext ctx, LogRules logs)
{
    private long _offAt;       // 耳机离线时刻（不在底座上时）
    private int? _offBattery;  // 离线前最后的电量
    private bool _offWasSleep; // 这次离线判断为自动休眠

    /// <summary>耳机重新开机时电量历史要清空（由电量规则处理）。</summary>
    public event Action? CameOnline;

    public void Evaluate(Sample p, Sample s)
    {
        var sink = ctx.Sink;

        // 底座
        if (p.Docked != s.Docked) ctx.DockChangedAt = s.Ts;
        if (p.Docked == false && s.Docked == true)
            sink.Emit("dock", "info", L.T("耳机放回底座", "Headset docked"), L.T($"耳机放到了底座上（电量 {Pct(s.Battery ?? ctx.LastBattery)}）。", $"The headset was put on the dock (battery {Pct(s.Battery ?? ctx.LastBattery)})."), "", "", new { sample = s }, notify: false);
        if (p.Docked == true && s.Docked == false)
            sink.Emit("undock", "info", L.T("耳机离开底座", "Headset undocked"), L.T($"耳机从底座上拿起（电量 {Pct(s.Battery ?? ctx.LastBattery)}）。", $"The headset was lifted off the dock (battery {Pct(s.Battery ?? ctx.LastBattery)})."), "", "", new { sample = s }, notify: false);

        // 开机 → 离线
        if (p.On == true && s.On == false && s.Docked != true)
        {
            _offAt = s.Ts;
            ctx.ResetHeadsetLog();
            _offBattery = ctx.LastBattery;
            if (_offBattery is <= 5)
            {
                sink.Emit("hs_off_battery", "warn", L.T("耳机电量耗尽关机", "Headset shut down: battery empty"),
                    L.T($"耳机离线，离线前电量只剩 {Pct(_offBattery)}。", $"The headset went offline with only {Pct(_offBattery)} left."),
                    L.T("电池电量耗尽，耳机自动关机。", "The battery ran out and the headset turned itself off."),
                    L.T("把耳机放回底座充电。", "Put the headset on the dock to charge."),
                    new { lastBattery = _offBattery, prev = p, sample = s }, notify: true);
            }
            else if (logs.SleepCheck(s.Ts) is long still)
            {
                _offWasSleep = true;
                sink.Emit("hs_sleep", "info", L.T("耳机自动休眠", "Headset went to sleep"),
                    L.T($"耳机最后一次感应到动作是 {Dur(still)} 前，之后自动休眠、和基站断开（离线前电量 {Pct(_offBattery)}）。", $"The headset last sensed motion {Dur(still)} ago, then went to sleep and disconnected (battery before: {Pct(_offBattery)})."),
                    L.T("开关在“开”（固件里叫 auto）档时，耳机一段时间（实测约 20 秒）没检测到动作就会自动休眠省电，拿起来或动一下就会重新开机。放在桌上时这是正常的。", "With the switch on \"on\" (called auto in the firmware), the headset sleeps to save power when it senses no motion for a while (about 20 s measured) and wakes when moved. That is normal when it is lying on the desk.")
                    + L.T("如果你当时正戴着耳机、只是坐着没怎么动，那这就是“耳机自己关机”的原因：耳机把“没动”当成了没在用。", "If you were wearing it and just sitting still, this is why it \"turned itself off\": it took no motion for not in use."),
                    L.T("放着不用时不用管。如果是戴着的时候发生，记下当时的情况（有没有在放声音、坐得多静），多记几次后可以确认规律。", "Nothing to do if it was lying around. If it happened while you wore it, note the situation (was audio playing, how still you sat); a few records will show the pattern."),
                    new { stillMs = still, lastBattery = _offBattery, prev = p, sample = s }, notify: false);
            }
            else
            {
                var log = logs.LinkLog(s.Ts - 20_000, s.Ts);
                sink.Emit("hs_off", "info", L.T("耳机离线", "Headset offline"),
                    L.T($"基站报告耳机已关机或失去连接（离线前电量 {Pct(_offBattery)}，不在底座上）。", $"The base reports the headset is off or out of reach (battery before: {Pct(_offBattery)}, not docked).") + log.Note,
                    L.T("如果是你拨了关机开关，这是正常的。如果不是，可能是无线掉线（距离太远、干扰），或者耳机自己关机/重启了。", "Normal if you switched it off. If not, it could be a wireless dropout (too far, interference), or the headset shut down/restarted by itself."),
                    L.T("如果不是你关的：几十秒内自己恢复的，多半是无线掉线；一直不恢复的，可能是耳机自己关机了。", "If you did not switch it off: coming back within seconds usually means a wireless dropout; not coming back may mean it shut down by itself."),
                    new { lastBattery = _offBattery, prev = p, sample = s, baseLog = log.Lines }, notify: false);
            }
        }

        // 离线 → 开机
        if (p.On == false && s.On == true)
        {
            ctx.OnlineAt = s.Ts;
            ctx.ResetHeadsetLog(); // 耳机重新开机：日志环是新的，开机后第一轮补读
            CameOnline?.Invoke();
            long gap = _offAt > 0 ? s.Ts - _offAt : -1;
            if (_offWasSleep && gap > 0)
            {
                sink.Emit("hs_wake", "info", L.T($"耳机被唤醒（休眠了 {Dur(gap)}）", $"Headset woke up (slept {Dur(gap)})"),
                    L.T($"耳机自动休眠 {Dur(gap)} 后，被拿起 / 晃动唤醒，重新连上基站（电量 {Pct(s.Battery)}）。", $"After sleeping for {Dur(gap)} the headset was picked up / moved, woke up and reconnected (battery {Pct(s.Battery)})."), "", "",
                    new { gapMs = gap, sample = s }, notify: false);
            }
            else if (gap is > 0 and <= 15_000 && _offBattery is > 5 && s.Docked != true)
            {
                var log = logs.LinkLog(_offAt - 20_000, s.Ts);
                sink.Emit("hs_dropout", "warn", L.T($"耳机短暂掉线 {Dur(gap)}", $"Headset dropped out for {Dur(gap)}"),
                    L.T($"耳机离线 {Dur(gap)} 后又自己回来了（离线前电量 {Pct(_offBattery)}，回来后 {Pct(s.Battery)}）。", $"The headset was offline for {Dur(gap)} and came back by itself (battery before {Pct(_offBattery)}, after {Pct(s.Battery)}).") + log.Note,
                    log.RadioErrors > 0
                        ? L.T("基站在掉线前记录到了无线错误，说明是无线链路出了问题：离基站太远、中间有墙或金属遮挡、2.4G 干扰（路由器、无线鼠标接收器靠得太近）。", "The base logged wireless errors before the dropout, so the radio link failed: too far from the base, walls or metal in between, or 2.4 GHz interference (router, wireless mouse receivers too close).")
                        : L.T("常见原因：离基站太远、中间有墙或金属遮挡、2.4G 干扰（路由器、无线鼠标接收器靠得太近）。如果你离基站很近也会发生，可能是耳机自己重启了一次。", "Common causes: too far from the base, walls or metal in between, 2.4 GHz interference (router, wireless mouse receivers too close). If it also happens right next to the base, the headset may have restarted itself."),
                    L.T("把基站放在开阔、和耳机视线可及的位置，远离路由器和其他 2.4G 接收器；记录下发生时你在做什么。", "Put the base somewhere open with line of sight to the headset, away from routers and other 2.4 GHz receivers; note what you were doing when it happened."),
                    new { gapMs = gap, batteryBefore = _offBattery, batteryAfter = s.Battery, sample = s, baseLog = log.Lines }, notify: true);
            }
            else if (gap is > 15_000 and <= 90_000 && _offBattery is > 5 && s.Docked != true)
            {
                // 这么长的时间可能是你自己关了又开，也可能是掉线，分不清，只记录不通知
                var log = logs.LinkLog(_offAt - 20_000, s.Ts);
                sink.Emit("hs_back", "info", L.T($"耳机离线 {Dur(gap)} 后恢复", $"Headset back after {Dur(gap)} offline"),
                    L.T($"耳机离线 {Dur(gap)} 后重新连上（离线前电量 {Pct(_offBattery)}）。", $"The headset reconnected after {Dur(gap)} offline (battery before: {Pct(_offBattery)}).") + log.Note,
                    L.T("如果这段时间你关过机，这是正常的。如果没有，说明发生了较长的无线掉线或耳机重启。", "Normal if you switched it off in between. If not, there was a longer wireless dropout or the headset restarted."),
                    L.T("如果不是你关的，记下当时离基站多远、在做什么。", "If you did not switch it off, note how far from the base you were and what you were doing."),
                    new { gapMs = gap, batteryBefore = _offBattery, sample = s, baseLog = log.Lines }, notify: false);
            }
            else if (s.Ts - ctx.BaseUpAt > 15_000) // 基站刚连上时耳机“上线”不是开机，已有“基站已连接”
            {
                sink.Emit("hs_on", "info", L.T("耳机开机", "Headset on"), L.T($"耳机已连接（电量 {Pct(s.Battery)}）。", $"The headset is connected (battery {Pct(s.Battery)})."), "", "", new { sample = s }, notify: false);
            }
            _offAt = 0;
            _offWasSleep = false;
        }
    }
}
