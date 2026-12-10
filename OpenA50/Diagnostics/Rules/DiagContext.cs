namespace OpenA50.Diagnostics.Rules;

/// <summary>
/// 各条规则共用的“最近发生过什么”：基站什么时候连上、耳机什么时候上线、最后的电量等。
/// 规则只通过它互相影响，方便单独测试和回放。
/// </summary>
public sealed class DiagContext(EventSink sink)
{
    public EventSink Sink { get; } = sink;
    public DiagStore Store => Sink.Store;

    /// <summary>基站最近一次连上的时刻。</summary>
    public long BaseUpAt { get; set; }
    /// <summary>耳机最近一次上线的时刻。</summary>
    public long OnlineAt { get; set; }
    /// <summary>最近一次读到的电量（离线时用来报告“离线前电量”）。</summary>
    public int? LastBattery { get; set; }
    /// <summary>耳机最近一次放上 / 拿离底座的时刻。</summary>
    public long DockChangedAt { get; set; }
    /// <summary>最近一次系统音频状态（采样时顺便读的）。</summary>
    public AudioState? LastAudio { get; set; }
    /// <summary>设置里的“持续读取耳机日志”。</summary>
    public Func<bool> HeadsetLogEnabled { get; init; } = () => true;
    /// <summary>基站日志能不能读（null = 还没确认）。</summary>
    public Func<bool?> BaseLogSupported { get; init; } = () => null;
    /// <summary>耳机重新开机 / 离线：耳机日志环要重新对齐。</summary>
    public Action ResetHeadsetLog { get; init; } = () => { };

    public static string Pct(int? v) => v is int x ? $"{x}%" : L.T("未知", "unknown");

    public static string Dur(long ms)
    {
        if (ms < 60_000) return L.T($"{Math.Max(1, ms / 1000)} 秒", $"{Math.Max(1, ms / 1000)} s");
        if (ms < 3_600_000) return L.T($"{ms / 60_000} 分 {ms / 1000 % 60} 秒", $"{ms / 60_000} min {ms / 1000 % 60} s");
        return L.T($"{ms / 3_600_000} 小时 {ms / 60_000 % 60} 分", $"{ms / 3_600_000} h {ms / 60_000 % 60} min");
    }
}
