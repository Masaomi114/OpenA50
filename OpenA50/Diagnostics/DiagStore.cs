using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace OpenA50.Diagnostics;

/// <summary>一次状态采样。可空字段表示这次没读到（例如耳机离线时读不到电量）。</summary>
public sealed record Sample(
    long Ts,            // Unix 毫秒
    bool Base,          // 基站是否连接
    bool? On,           // 耳机开机
    bool? Docked,       // 在底座上
    int? Battery,       // 电量 %
    bool? Charging,
    int? Eq,            // 当前 EQ 预设
    bool? AudioOk,      // Windows 里 A50 Game 声卡在且启用
    bool? AudioDefault, // A50 Game 是默认播放设备
    string? Error);     // 这次采样遇到的设备错误码

/// <summary>诊断事件："发生了什么 / 可能原因 / 建议操作 / 原始证据"。</summary>
public sealed record DiagEvent(
    long Id,
    long Ts,
    string Kind,      // 机器可读的类别，如 base_lost
    string Level,     // info / warn / error
    string Title,
    string What,
    string Cause,
    string Advice,
    string Evidence); // JSON

/// <summary>
/// SQLite 存储：samples（状态变化 + 每分钟心跳）、events（事件）、meta（设置）。永久保留，不自动删除。
/// 所有方法线程安全（单连接 + 锁）。
/// </summary>
public sealed class DiagStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _lock = new();

    public string Path { get; }

    public DiagStore(string path)
    {
        Path = path;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Exec("""
            CREATE TABLE IF NOT EXISTS samples(
              ts INTEGER NOT NULL, base INTEGER NOT NULL, hs_on INTEGER, docked INTEGER,
              battery INTEGER, charging INTEGER, eq INTEGER, audio_ok INTEGER, audio_default INTEGER, error TEXT);
            CREATE INDEX IF NOT EXISTS ix_samples_ts ON samples(ts);
            CREATE TABLE IF NOT EXISTS events(
              id INTEGER PRIMARY KEY AUTOINCREMENT, ts INTEGER NOT NULL, kind TEXT NOT NULL, level TEXT NOT NULL,
              title TEXT NOT NULL, what TEXT NOT NULL, cause TEXT NOT NULL, advice TEXT NOT NULL, evidence TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_events_ts ON events(ts);
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS devlog(ts INTEGER NOT NULL, src TEXT NOT NULL, line TEXT NOT NULL, approx INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS ix_devlog_ts ON devlog(ts);
            """);
    }

    /// <summary>设备日志行（src：base = 基站，headset = 耳机）。</summary>
    public void AddDevLog(IEnumerable<DevLogLine> lines)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var c = _db.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT INTO devlog VALUES($ts,$s,$l,$a)";
            var ts = c.Parameters.Add("$ts", SqliteType.Integer);
            var s = c.Parameters.Add("$s", SqliteType.Text);
            var l = c.Parameters.Add("$l", SqliteType.Text);
            var a = c.Parameters.Add("$a", SqliteType.Integer);
            foreach (var x in lines)
            {
                ts.Value = x.Ts; s.Value = x.Src; l.Value = x.Line; a.Value = x.Approx ? 1 : 0;
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>时间段内的设备日志（按时间正序，最多 limit 条，超出时保留最新的）。src 为 null 时不过滤。</summary>
    public List<DevLogLine> DevLog(long from, long to, string? src = null, int limit = 500)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = """
                SELECT * FROM (SELECT ts,src,line,approx,rowid FROM devlog
                  WHERE ts >= $f AND ts <= $t AND ($s IS NULL OR src = $s) ORDER BY ts DESC, rowid DESC LIMIT $n)
                ORDER BY ts, rowid
                """;
            c.Parameters.AddWithValue("$f", from);
            c.Parameters.AddWithValue("$t", to);
            c.Parameters.AddWithValue("$s", (object?)src ?? DBNull.Value);
            c.Parameters.AddWithValue("$n", limit);
            using var r = c.ExecuteReader();
            var list = new List<DevLogLine>();
            while (r.Read()) list.Add(new DevLogLine(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0));
            return list;
        }
    }

    /// <summary>
    /// 数据文件位置：程序所在目录或上级目录里已有 data\opena50.db（便携用法）或者是源码目录时用那里的，
    /// 否则用 %LOCALAPPDATA%\OpenA50\data。
    /// </summary>
    public static string DefaultPath()
    {
        // 便携 / 开发：从程序所在目录往上找，遇到已有的 data\opena50.db 或者源码根目录（OpenA50.sln）就用那里的 data\
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var db = System.IO.Path.Combine(d.FullName, "data", "opena50.db");
            if (File.Exists(db) || File.Exists(System.IO.Path.Combine(d.FullName, "OpenA50.sln"))) return db;
        }
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenA50", "data", "opena50.db");
    }

    private void Exec(string sql)
    {
        using var c = _db.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    private static object Db(object? v) => v switch { null => DBNull.Value, bool b => b ? 1 : 0, _ => v };

    public void AddSample(Sample s)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "INSERT INTO samples VALUES($ts,$b,$on,$d,$bat,$ch,$eq,$ao,$ad,$err)";
            c.Parameters.AddWithValue("$ts", s.Ts);
            c.Parameters.AddWithValue("$b", s.Base ? 1 : 0);
            c.Parameters.AddWithValue("$on", Db(s.On));
            c.Parameters.AddWithValue("$d", Db(s.Docked));
            c.Parameters.AddWithValue("$bat", Db(s.Battery));
            c.Parameters.AddWithValue("$ch", Db(s.Charging));
            c.Parameters.AddWithValue("$eq", Db(s.Eq));
            c.Parameters.AddWithValue("$ao", Db(s.AudioOk));
            c.Parameters.AddWithValue("$ad", Db(s.AudioDefault));
            c.Parameters.AddWithValue("$err", Db(s.Error));
            c.ExecuteNonQuery();
        }
    }

    public DiagEvent AddEvent(long ts, string kind, string level, string title, string what, string cause, string advice, object? evidence)
    {
        var ev = JsonSerializer.Serialize(evidence ?? new { }, JsonOpts);
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "INSERT INTO events(ts,kind,level,title,what,cause,advice,evidence) VALUES($ts,$k,$l,$t,$w,$c,$a,$e); SELECT last_insert_rowid();";
            c.Parameters.AddWithValue("$ts", ts);
            c.Parameters.AddWithValue("$k", kind);
            c.Parameters.AddWithValue("$l", level);
            c.Parameters.AddWithValue("$t", title);
            c.Parameters.AddWithValue("$w", what);
            c.Parameters.AddWithValue("$c", cause);
            c.Parameters.AddWithValue("$a", advice);
            c.Parameters.AddWithValue("$e", ev);
            long id = (long)c.ExecuteScalar()!;
            return new DiagEvent(id, ts, kind, level, title, what, cause, advice, ev);
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>按时间倒序取事件；before 为 0 时从最新开始。</summary>
    public List<DiagEvent> Events(long before, int limit)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT id,ts,kind,level,title,what,cause,advice,evidence FROM events WHERE ($b=0 OR ts<$b) ORDER BY ts DESC, id DESC LIMIT $n";
            c.Parameters.AddWithValue("$b", before);
            c.Parameters.AddWithValue("$n", limit);
            using var r = c.ExecuteReader();
            var list = new List<DiagEvent>();
            while (r.Read())
                list.Add(new DiagEvent(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8)));
            return list;
        }
    }

    /// <summary>某个时间段内的采样（另外带上区间开始前的最后一条，曲线才能从左边界画起）。</summary>
    public List<Sample> Samples(long from, long to)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = """
                SELECT * FROM (SELECT * FROM samples WHERE ts < $f ORDER BY ts DESC LIMIT 1)
                UNION ALL
                SELECT * FROM samples WHERE ts >= $f AND ts <= $t
                ORDER BY ts
                """;
            c.Parameters.AddWithValue("$f", from);
            c.Parameters.AddWithValue("$t", to);
            using var r = c.ExecuteReader();
            var list = new List<Sample>();
            bool? B(int i) => r.IsDBNull(i) ? null : r.GetInt64(i) != 0;
            int? I(int i) => r.IsDBNull(i) ? null : (int)r.GetInt64(i);
            while (r.Read())
                list.Add(new Sample(r.GetInt64(0), r.GetInt64(1) != 0, B(2), B(3), I(4), B(5), I(6), B(7), B(8),
                    r.IsDBNull(9) ? null : r.GetString(9)));
            return list;
        }
    }

    public string? GetMeta(string key)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT value FROM meta WHERE key=$k";
            c.Parameters.AddWithValue("$k", key);
            return c.ExecuteScalar() as string;
        }
    }

    public void SetMeta(string key, string value)
    {
        lock (_lock)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "INSERT INTO meta(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v";
            c.Parameters.AddWithValue("$k", key);
            c.Parameters.AddWithValue("$v", value);
            c.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_lock) _db.Dispose();
    }
}
