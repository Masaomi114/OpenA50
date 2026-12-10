namespace OpenA50.Diagnostics;

/// <summary>
/// 规则产生的事件从这里出去：去重、写库、通知界面。
/// 时间取自 <see cref="Clock"/>：平时是系统时间，回放测试时是被回放那一刻的时间。
/// </summary>
public sealed class EventSink(DiagStore store, Func<long> clock, Func<bool> notifyEnabled)
{
    private readonly Dictionary<string, long> _dedupe = [];

    public Func<long> Clock { get; } = clock;
    public DiagStore Store { get; } = store;

    /// <summary>新事件。notify=true 表示应该弹系统通知（已考虑设置里的开关）。</summary>
    public event Action<DiagEvent, bool>? Added;

    public long Now => Clock();

    /// <summary>
    /// 记一条事件。dedupeMs &gt; 0 时，同一个 key（默认 kind）在这段时间内只记第一条。
    /// 数据库写失败不影响主功能，直接忽略。
    /// </summary>
    public DiagEvent? Emit(string kind, string level, string title, string what, string cause, string advice, object? evidence,
        bool notify, long dedupeMs = 0, string? dedupeKey = null)
    {
        long now = Now;
        if (dedupeMs > 0)
        {
            var key = dedupeKey ?? kind;
            lock (_dedupe)
            {
                if (_dedupe.TryGetValue(key, out var t) && now - t < dedupeMs) return null;
                _dedupe[key] = now;
            }
        }
        try
        {
            var ev = Store.AddEvent(now, kind, level, title, what, cause, advice, evidence);
            Added?.Invoke(ev, notify && notifyEnabled());
            return ev;
        }
        catch { return null; }
    }

    /// <summary>已经写好库的事件（例如“我刚拨了关机”）也从这里通知界面。</summary>
    public void Announce(DiagEvent ev, bool notify) => Added?.Invoke(ev, notify && notifyEnabled());
}
