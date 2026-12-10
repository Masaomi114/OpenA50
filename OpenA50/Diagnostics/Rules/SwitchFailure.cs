using OpenA50.Core;

namespace OpenA50.Diagnostics.Rules;

/// <summary>“我刚拨了关机，耳机没关”：根据这一刻的耳机状态和最近 60 秒的耳机日志给出判断。</summary>
public static class SwitchFailure
{
    public sealed record Verdict(string What, string Cause);

    public static Verdict Judge(HeadsetStatus? hs, IReadOnlyList<DevLogLine> hsRows, int? lastBattery)
    {
        bool Any(params string[] keys) => hsRows.Any(r => keys.Any(k => r.Line.Contains(k, StringComparison.OrdinalIgnoreCase)));

        if (hs is null)
            return new(L.T("你报告拨了关机开关但耳机没关。这一刻没能从基站读到耳机状态。", "You reported switching off but the headset stayed on. The headset state could not be read from the base at that moment."), L.T("无法判断。", "Cannot tell."));

        if (!hs.IsOn)
            return new(L.T("你报告拨了关机开关但耳机没关。不过这一刻基站已经联系不到耳机了。", "You reported switching off but the headset stayed on. However, the base could no longer reach the headset at that moment."),
                L.T("耳机可能在你点按钮前刚刚关掉（关机有延迟），或者只是无线断开、耳机其实还开着。", "The headset may have just turned off before you clicked (shutdown is delayed), or only the wireless link dropped while it is still on."));

        var what = L.T($"你报告拨了关机开关但耳机没关。这一刻基站确认耳机仍然开着（{(hs.IsDocked ? "在底座上" : "不在底座上")}，电量 {DiagContext.Pct(lastBattery)}）。",
            $"You reported switching off but the headset stayed on. The base confirmed it was still on at that moment ({(hs.IsDocked ? "docked" : "not docked")}, battery {DiagContext.Pct(lastBattery)}).");
        var cause = Any("I/O expander", "TCA9555")
            ? L.T("耳机日志里有 I/O 扩展芯片（TCA9555）读取失败：开关信号要经过这颗芯片，读失败时固件就不知道你拨了开关。这是耳机内部的偶发故障（假设 A）。", "The headset log shows an I/O expander (TCA9555) read failure: the switch signal goes through this chip, so when the read fails the firmware never learns you flipped it. An intermittent internal fault (hypothesis A).")
            : Any("ignored")
            ? L.T("耳机日志里有“输入被忽略”：固件当时处在不处理开关的状态（例如正在和基站同步），这次拨动被丢掉了（假设 C）。", "The headset log shows \"input ignored\": the firmware was in a state that ignores the switch (e.g. syncing with the base), so this flip was dropped (hypothesis C).")
            : Any("power_switch(off)", "poweroff")
            ? L.T("耳机日志显示固件其实收到了关机信号（power_switch(off) / poweroff），但之后没有真正断电。问题出在关机流程本身，而不是开关。", "The headset log shows the firmware did get the off signal (power_switch(off) / poweroff) but never actually powered down. The problem is in the shutdown sequence, not the switch.")
            : Any("io(?)")
            ? L.T("耳机日志里有开关芯片的原始输入变化，但固件没有把它当成关机。可能是开关只拨到一半、信号在两个位置之间抖动（假设 B）。", "The headset log shows raw input changes from the switch chip, but the firmware did not treat them as off. The switch may have been only half-way, bouncing between positions (hypothesis B).")
            : L.T("最近 60 秒的耳机日志里没有任何和开关有关的记录：固件根本没看到开关信号变化。最可能是开关本身接触不良 / 没拨到位（假设 B）。", "Nothing about the switch in the last 60 s of the headset log: the firmware never saw the switch change. Most likely the switch itself has poor contact or was not moved all the way (hypothesis B).");
        return new(what, cause);
    }
}
