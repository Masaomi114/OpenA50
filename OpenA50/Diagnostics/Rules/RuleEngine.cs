namespace OpenA50.Diagnostics.Rules;

/// <summary>
/// 所有规则放在一起：输入采样、日志行、连接变化，输出事件（经 <see cref="EventSink"/>）。
/// 不碰设备、不读系统状态，所以可以拿数据库里的真实记录回放测试。
/// </summary>
public sealed class RuleEngine
{
    public RuleEngine(DiagContext ctx)
    {
        Context = ctx;
        Logs = new LogRules(ctx);
        Headset = new HeadsetRules(ctx, Logs);
        Battery = new BatteryRules(ctx);
        Audio = new AudioRules(ctx);
        Errors = new ErrorCodeRule(ctx);
        Connection = new ConnectionRules(ctx);
        Headset.CameOnline += Battery.ClearHistory;
    }

    public DiagContext Context { get; }
    public LogRules Logs { get; }
    public HeadsetRules Headset { get; }
    public BatteryRules Battery { get; }
    public AudioRules Audio { get; }
    public ErrorCodeRule Errors { get; }
    public ConnectionRules Connection { get; }

    /// <summary>一次采样（p = 上一次采样）。baseConnected = 此刻程序和基站是连着的。</summary>
    public void Evaluate(Sample? p, Sample s, bool baseConnected)
    {
        if (s.Battery is int b) Context.LastBattery = b;
        Errors.Evaluate(s);
        if (s.Base && p is { Base: true })
        {
            Headset.Evaluate(p, s);
            Battery.Evaluate(p, s);
        }
        if (s.Base && baseConnected) Audio.Evaluate(s);
        else Audio.Reset();
    }
}
