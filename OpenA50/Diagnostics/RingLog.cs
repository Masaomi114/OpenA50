using System.Buffers.Binary;
using System.Text;
using OpenA50.Core;

namespace OpenA50.Diagnostics;

/// <summary>一行设备日志。Approx=true 表示时间是推算的（启动 / 重连时补读的旧内容）。</summary>
public sealed record DevLogLine(long Ts, string Src, string Line, bool Approx);

/// <summary>
/// 抓取设备固件自己的调试日志（ChibiOS 输出队列 = 环形缓冲区，见 docs/protocol.md §6）。
/// 每次轮询读 1 次写指针，有新内容再分块读出，切成行。
///   基站：0x0A 读，512 字节，每块 ≤ 48 字节（固件 40372.43）。
///   耳机：0x8A 读，128 字节，每块 ≤ 15 字节、带超时字节（固件 39964.43）。
/// 先在队列结构里找到缓冲区起止指针，找不到（固件不同）就停用。
/// 所有设备访问都通过 DeviceService，和其他指令共用同一个通道和锁。
/// </summary>
public sealed class RingLog
{
    private const int MaxPartial = 400;
    private readonly string _src;
    private readonly uint Queue, Buf, Top;
    private readonly int Size, _chunk;
    private readonly Func<uint, int, Task<byte[]>> _read;
    private readonly DeviceService svc;
    private readonly DiagStore store;
    private readonly string _tailKey;

    private RingLog(string src, uint queue, uint buf, uint top, int chunk, Func<uint, int, Task<byte[]>> read, DeviceService svc, DiagStore store)
    {
        _src = src; Queue = queue; Buf = buf; Top = top; Size = (int)(top - buf); _chunk = chunk;
        _read = read; this.svc = svc; this.store = store;
        _tailKey = src + "log_tail";
    }

    public static RingLog ForBase(DeviceService svc, DiagStore store)
        => new("base", 0x20012928, 0x20012B50, 0x20012D50, 48,
            async (a, n) => (await svc.RunAsync(d => d.ReadBaseMemoryAsync(a, n), Priority.Background).ConfigureAwait(false))!, svc, store);

    public static RingLog ForHeadset(DeviceService svc, DiagStore store)
        => new("headset", 0x200015A8, 0x200015DC, 0x2000165C, 15, async (a, n) =>
        {
            // 无线偶尔出错（SLAVE_TIMEOUT 等），稍等重试；耳机离线就直接放弃
            for (int tries = 0; ; tries++)
            {
                try { return (await svc.RunAsync(d => d.ReadHeadsetMemoryAsync(a, n), Priority.Background).ConfigureAwait(false))!; }
                catch (A50Exception e) when (e is not HeadsetOfflineException && tries < 2)
                {
                    await Task.Delay(400).ConfigureAwait(false);
                }
            }
        }, svc, store);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _synced;       // 本次连接已经对齐过写指针
    private uint _wr;           // 上次读到的写指针
    private uint _wrAddr;       // 写指针字段的地址
    private string _partial = ""; // 还没遇到换行的半行
    private long _partialAt;

    /// <summary>null = 还没校验；false = 结构对不上（固件不同），已停用。</summary>
    public bool? Supported { get; private set; }

    /// <summary>新的日志行（后台线程）。</summary>
    public event Action<IReadOnlyList<DevLogLine>>? LinesAdded;

    /// <summary>设备重连 / 重新开机后调用：可能重启过，重新校验、重新对齐。</summary>
    public void Reset()
    {
        _synced = false;
        Supported = null; // 固件可能换过，重新找一次
    }

    /// <summary>读一次新日志。返回新增的行（未连接 / 不支持时返回空）。</summary>
    public async Task<IReadOnlyList<DevLogLine>> PollAsync()
    {
        if (Supported == false || !svc.IsConnected) return [];
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var lines = new List<DevLogLine>();
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!_synced)
            {
                var head = await ReadRange(Queue, 0x24).ConfigureAwait(false);
                int wo = FindWritePointer(head, Buf, Top);
                uint wr = wo >= 0 ? U32(head, wo) : 0;
                if (wo < 0 || wr < Buf || wr >= Top)
                {
                    Supported = false;
                    return [];
                }
                _wrAddr = Queue + (uint)wo;
                Supported = true;
                var ring = await ReadRange(Buf, Size).ConfigureAwait(false);
                Backlog(ring, (int)(wr - Buf), now, lines);
                _wr = wr;
                _synced = true;
            }
            else
            {
                var w = await Read(_wrAddr, 4).ConfigureAwait(false);
                uint wr = U32(w, 0);
                if (wr < Buf || wr >= Top) { _synced = false; return []; }
                if (wr != _wr)
                {
                    int n = (int)((wr - _wr + Size) % Size);
                    byte[] data;
                    if (wr > _wr) data = await ReadRange(_wr, n).ConfigureAwait(false);
                    else
                    {
                        var a = await ReadRange(_wr, (int)(Top - _wr)).ConfigureAwait(false);
                        var b = wr > Buf ? await ReadRange(Buf, (int)(wr - Buf)).ConfigureAwait(false) : [];
                        data = [.. a, .. b];
                    }
                    _wr = wr;
                    Split(Text(data), now, approx: false, lines);
                    SaveTail(data);
                }
                // 一直没等到换行的半行，10 秒后也先存下来
                if (_partial.Length > 0 && now - _partialAt > 10_000)
                {
                    lines.Add(new DevLogLine(_partialAt, _src, _partial, false));
                    _partial = "";
                }
            }

            // 同一次读到的连续重复行合并成一行 "xxx ×N"（耳机一动就会刷一串 accel_irq）
            lines = Collapse(lines);
            if (lines.Count > 0)
            {
                store.AddDevLog(lines);
                LinesAdded?.Invoke(lines);
            }
            return lines;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// 启动 / 重连时环里已有的旧内容：从写指针开始绕一圈就是时间顺序。
    /// 和上次退出前记下的尾巴比对，只保留之后的部分，避免重复入库。
    /// </summary>
    private void Backlog(byte[] ring, int wrOff, long now, List<DevLogLine> lines)
    {
        var linear = new byte[Size];
        ring.AsSpan(wrOff).CopyTo(linear);
        ring.AsSpan(0, wrOff).CopyTo(linear.AsSpan(Size - wrOff));
        bool wrapped = linear[0] != 0; // 写满过一圈：开头那行是被截断的
        string text = Text(linear);

        var tail = store.GetMeta(_tailKey);
        int cut = string.IsNullOrEmpty(tail) ? -1 : text.LastIndexOf(tail, StringComparison.Ordinal);
        if (cut >= 0) text = text[(cut + tail!.Length)..];
        else if (wrapped)
        {
            int nl = text.IndexOf('\n');
            text = nl >= 0 ? text[(nl + 1)..] : "";
        }
        _partial = "";
        Split(text, now, approx: true, lines);
        SaveTail(linear);
    }

    private void Split(string text, long now, bool approx, List<DevLogLine> lines)
    {
        if (text.Length == 0) return;
        if (_partial.Length == 0) _partialAt = now;
        text = _partial + text;
        var parts = text.Split('\n');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            var line = parts[i].Trim();
            if (line.Length > 0) lines.Add(new DevLogLine(i == 0 ? _partialAt : now, _src, line, approx));
        }
        _partial = parts[^1];
        if (_partial.Length > MaxPartial)
        {
            lines.Add(new DevLogLine(_partialAt, _src, _partial.Trim(), approx));
            _partial = "";
        }
    }

    /// <summary>记下最近读到的 40 个字符，下次启动用来判断哪些是新内容。</summary>
    private void SaveTail(byte[] data)
    {
        var t = Text(data);
        if (t.Length == 0) return;
        var prev = store.GetMeta(_tailKey) ?? "";
        var combined = t.Length >= 40 ? t : prev + t;
        store.SetMeta(_tailKey, combined.Length > 40 ? combined[^40..] : combined);
    }

    private static string Text(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(b.Length);
        foreach (var c in b)
        {
            if (c == '\n' || (c >= 0x20 && c < 0x7F)) sb.Append((char)c);
            // \r、NUL 和其他控制字符丢掉
        }
        return sb.ToString();
    }

    private Task<byte[]> Read(uint addr, int count) => _read(addr, count);

    private async Task<byte[]> ReadRange(uint addr, int count)
    {
        var outp = new byte[count];
        for (int o = 0; o < count; o += _chunk)
        {
            int n = Math.Min(_chunk, count - o);
            var chunk = await Read(addr + (uint)o, n).ConfigureAwait(false);
            chunk.CopyTo(outp, o);
        }
        return outp;
    }

    private static List<DevLogLine> Collapse(List<DevLogLine> lines)
    {
        var outp = new List<DevLogLine>(lines.Count);
        for (int i = 0; i < lines.Count; )
        {
            int j = i + 1;
            while (j < lines.Count && lines[j].Line == lines[i].Line) j++;
            outp.Add(j - i > 1 ? lines[j - 1] with { Line = $"{lines[i].Line} ×{j - i}" } : lines[i]);
            i = j;
        }
        return outp;
    }

    /// <summary>
    /// 在队列结构里找"缓冲区起点、终点"这一对指针，紧跟其后的就是写指针。返回写指针的偏移，找不到返回 -1。
    /// （实测基站结构是 +0x10 起点、+0x14 终点、+0x18 写指针；按值查找可以不依赖具体偏移。）
    /// </summary>
    public static int FindWritePointer(byte[] head, uint buf, uint top)
    {
        for (int o = 0; o + 12 <= head.Length; o += 4)
            if (U32(head, o) == buf && U32(head, o + 4) == top) return o + 8;
        return -1;
    }

    private static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));
}
