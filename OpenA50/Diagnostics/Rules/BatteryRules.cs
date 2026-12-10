using static OpenA50.Diagnostics.Rules.DiagContext;

namespace OpenA50.Diagnostics.Rules;

/// <summary>电量 → 事件：低电量提醒、不充电时电量跳变、在底座上充电却不涨。</summary>
public sealed class BatteryRules(DiagContext ctx)
{
    private static readonly int[] LowLevels = [5, 10, 20];

    private readonly Queue<(long ts, int bat)> _history = new();
    private readonly HashSet<int> _lowNotified = [];
    private long _chargeRefAt;
    private int _chargeRefBat = -1;
    private bool _chargeStallNotified;

    /// <summary>耳机重新开机：之前的电量历史不能和现在比。</summary>
    public void ClearHistory() => _history.Clear();

    public void Evaluate(Sample p, Sample s)
    {
        if (s.Battery is not int bat || s.On != true) return;
        var sink = ctx.Sink;

        // 充电时清空低电量提醒
        if (s.Charging == true) _lowNotified.Clear();

        // 低电量提醒（每个放电周期每档一次）：取当前电量落入的最低一档，提醒后把它和更高的档位都标记为已提醒
        if (s.Charging != true)
        {
            int? hit = LowLevels.Cast<int?>().FirstOrDefault(t => bat <= t && !_lowNotified.Contains(t!.Value));
            if (hit is int t)
            {
                foreach (var x in LowLevels) if (x >= t) _lowNotified.Add(x);
                sink.Emit("battery_low", t <= 10 ? "warn" : "info", L.T($"电量低：{bat}%", $"Battery low: {bat}%"),
                    L.T($"耳机电量降到了 {bat}%。", $"The headset battery dropped to {bat}%."), "", L.T("尽快把耳机放回底座充电。", "Put the headset back on the dock to charge soon."),
                    new { battery = bat }, notify: true);
            }
        }

        // 电量跳变：不在充电、不在底座，3 分钟内变化 ≥ 8%
        bool settled = (ctx.OnlineAt == 0 || s.Ts - ctx.OnlineAt > 20_000) && s.Ts - ctx.DockChangedAt > 20_000;
        if (s.Charging != true && s.Docked != true && settled)
        {
            while (_history.Count > 0 && s.Ts - _history.Peek().ts > 180_000) _history.Dequeue();
            if (_history.Count > 0)
            {
                var (ts0, b0) = _history.Peek();
                int delta = bat - b0;
                if (Math.Abs(delta) >= 8)
                {
                    sink.Emit("battery_jump", "warn", L.T($"电量跳变 {b0}% → {bat}%", $"Battery jumped {b0}% → {bat}%"),
                        L.T($"{Dur(s.Ts - ts0)} 内电量{(delta < 0 ? "掉了" : "涨了")} {Math.Abs(delta)}%，而耳机没有在充电。",
                            $"The battery {(delta < 0 ? "dropped" : "rose")} {Math.Abs(delta)}% within {Dur(s.Ts - ts0)} while not charging."),
                        delta < 0
                            ? L.T("电量计（BQ27421）的估算不准，或者电池老化后在负载变化时电压骤降，电量计跟着重新估算。", "The fuel gauge (BQ27421) estimate is off, or an aging battery sags under changing load and the gauge re-estimates.")
                            : L.T("电量计重新校准了读数（例如负载降低后电压回升）。", "The fuel gauge re-calibrated its reading (e.g. voltage recovered after the load dropped)."),
                        L.T("把耳机完整充满一次，再连续使用到自动关机，让电量计重新学习电池容量。如果经常发生并伴随“电量还很高就关机”，多半是电池老化。", "Charge the headset fully once, then use it until it shuts off by itself so the gauge relearns the capacity. If this happens often together with \"shuts off while the battery still shows plenty\", the battery is probably aging."),
                        new { from = b0, to = bat, ms = s.Ts - ts0, sample = s }, notify: true, dedupeMs: 600_000);
                    _history.Clear();
                }
            }
            _history.Enqueue((s.Ts, bat));
        }
        else _history.Clear();

        // 充电不涨：在底座充电 45 分钟电量没涨，且未满
        if (s.Charging == true && s.Docked == true)
        {
            if (_chargeRefBat < 0 || bat > _chargeRefBat) { _chargeRefBat = bat; _chargeRefAt = s.Ts; _chargeStallNotified = false; }
            else if (!_chargeStallNotified && bat < 95 && s.Ts - _chargeRefAt > 45 * 60_000)
            {
                _chargeStallNotified = true;
                sink.Emit("charge_stall", "warn", L.T("充电但电量不涨", "Charging, but the battery is not rising"),
                    L.T($"耳机在底座上充电已经 {Dur(s.Ts - _chargeRefAt)}，电量一直停在 {bat}%。", $"The headset has been charging on the dock for {Dur(s.Ts - _chargeRefAt)} and is still at {bat}%."),
                    L.T("底座触点接触不良（有灰尘/氧化），或者温度过低时固件降低了充电速率，也可能电量计读数卡住了。", "Poor dock contact (dust/oxidation), the firmware slowing charging because it is too cold, or a stuck gauge reading."),
                    L.T("把耳机拿起来擦一下底座和耳机上的金属触点，再放稳；确认房间不太冷。", "Lift the headset, wipe the metal contacts on the dock and the headset, and seat it firmly; make sure the room is not too cold."),
                    new { battery = bat, since = _chargeRefAt }, notify: true);
            }
        }
        else { _chargeRefBat = -1; }
    }
}
