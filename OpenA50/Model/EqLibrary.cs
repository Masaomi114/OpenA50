using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenA50.Model;

/// <summary>一条完整的 EQ 曲线：5 段的增益（dB）、中心频率（Hz）、带宽（中心频率的倍数 × 4096，首末段为 0）。</summary>
public sealed record EqCurve(int[] Gains, int[] Hz, int[] Bw)
{
    public bool SameAs(EqCurve o) => Gains.SequenceEqual(o.Gains) && Hz.SequenceEqual(o.Hz) && Bw.SequenceEqual(o.Bw);
}

public sealed class LibraryPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public bool BuiltIn { get; set; }
    public int[] Gains { get; set; } = new int[5];
    public int[] Hz { get; set; } = new int[5];
    public int[] Bw { get; set; } = new int[5];
    public long Added { get; set; }

    [JsonIgnore] public EqCurve Curve => new(Gains, Hz, Bw);
}

/// <summary>
/// 电脑上的 EQ 预设库（和 Astro Command Center 的 PresetsLibrary 一样）：
/// 耳机里只有 3 个槽位，库里可以存任意多条曲线，需要时套用到当前槽位。
/// 内置 5 条是 ACC 给 A50 Gen4 的出厂预设；自己的预设存在数据目录的 eq-library.json。
/// 文件格式兼容 ACC 的 .astroeq（INI）。
/// </summary>
public sealed class EqLibrary
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly List<LibraryPreset> _user = [];
    private readonly object _lock = new();

    public static readonly IReadOnlyList<LibraryPreset> BuiltIns =
    [
        Make("astro", "ASTRO", [6, -5, 0, 7, 7], [90, 406, 783, 4001, 7001], [0, 2, 2, 2, 0]),
        Make("pro", "PRO", [5, -2, 1, 7, 1], [95, 406, 783, 3901, 6339], [0, 2, 2, 0.5, 0]),
        Make("studio", "STUDIO", [0, 0, 0, 5, 7], [95, 419, 783, 3499, 6100], [0, 1, 2, 1, 0]),
        Make("media", "MEDIA", [0, -3, 0, 2, 4], [95, 406, 783, 3901, 6339], [0, 2, 2, 1.7, 0]),
        Make("modkit", "A50 MOD KIT", [-5, -7, 5, -7, 5], [200, 325, 2753, 6691, 11002], [0, 1.7, 2, 0.5, 0]),
    ];

    private static LibraryPreset Make(string id, string name, int[] g, int[] hz, double[] ratio) => new()
    {
        Id = "builtin-" + id, Name = name, BuiltIn = true, Gains = g, Hz = hz,
        Bw = ratio.Select(r => (int)Math.Round(r * 4096)).ToArray(),
    };

    /// <summary>第一次创建库时从 ACC 导入的条数（和内置相同的不算）。</summary>
    public int ImportedFromAcc { get; }

    public EqLibrary(string path)
    {
        _path = path;
        if (File.Exists(path))
        {
            try { _user.AddRange(JsonSerializer.Deserialize<List<LibraryPreset>>(File.ReadAllText(path), Json) ?? []); }
            catch { File.Copy(path, path + ".bad", overwrite: true); }
            foreach (var p in _user) { p.BuiltIn = false; Sanitize(p); }
        }
        else
        {
            // 第一次：把 ACC 留在电脑上的预设搬过来（出厂的那几条除外）
            foreach (var f in AccPresetFiles())
            {
                try
                {
                    var p = ParseAstroEq(File.ReadAllText(f), Path.GetFileNameWithoutExtension(f));
                    if (BuiltIns.Any(b => b.Curve.SameAs(p.Curve)) || _user.Any(u => u.Curve.SameAs(p.Curve))) continue;
                    _user.Add(p);
                }
                catch { }
            }
            ImportedFromAcc = _user.Count;
            Save();
        }
    }

    public IReadOnlyList<LibraryPreset> All()
    {
        lock (_lock) return [.. BuiltIns, .. _user.OrderBy(p => p.Added)];
    }

    public LibraryPreset Get(string id)
        => All().FirstOrDefault(p => p.Id == id) ?? throw new ArgumentException(L.T("预设库里没有这一条了", "This preset is no longer in the library"));

    public LibraryPreset Add(string name, EqCurve c)
    {
        var p = new LibraryPreset
        {
            Name = UniqueName(CheckName(name)), Gains = [.. c.Gains], Hz = [.. c.Hz], Bw = [.. c.Bw],
            Added = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
        };
        Sanitize(p);
        lock (_lock) _user.Add(p);
        Save();
        return p;
    }

    /// <summary>空白预设：全部 0 dB，频点和带宽用 ACC 的常用值。</summary>
    public static EqCurve Flat => new([0, 0, 0, 0, 0], [95, 406, 783, 3901, 6339], [0, 8192, 8192, 8192, 0]);

    /// <summary>“自定义 1”“自定义 2”…里第一个没用过的。</summary>
    public string NextName(string prefix)
    {
        var taken = All().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++) if (!taken.Contains($"{prefix} {i}")) return $"{prefix} {i}";
    }

    public void Update(string id, EqCurve c)
    {
        var p = UserPreset(id);
        p.Gains = [.. c.Gains]; p.Hz = [.. c.Hz]; p.Bw = [.. c.Bw];
        Sanitize(p);
        Save();
    }

    public void Rename(string id, string name)
    {
        var p = UserPreset(id);
        name = CheckName(name);
        if (name == p.Name) return;
        p.Name = UniqueName(name);
        Save();
    }

    public void Delete(string id)
    {
        var p = UserPreset(id);
        lock (_lock) _user.Remove(p);
        Save();
    }

    /// <summary>导入 .astroeq 文件；和库里已有曲线完全相同的跳过。返回新加的条数。</summary>
    public int Import(IEnumerable<string> files)
    {
        int n = 0;
        foreach (var f in files)
        {
            LibraryPreset p;
            try { p = ParseAstroEq(File.ReadAllText(f), Path.GetFileNameWithoutExtension(f)); }
            catch (Exception ex) { throw new ArgumentException(L.T($"{Path.GetFileName(f)} 读不了：{ex.Message}", $"Cannot read {Path.GetFileName(f)}: {ex.Message}")); }
            if (All().Any(x => x.Curve.SameAs(p.Curve))) continue;
            p.Name = UniqueName(p.Name);
            p.Added = DateTimeOffset.Now.ToUnixTimeMilliseconds() + n;
            lock (_lock) _user.Add(p);
            n++;
        }
        if (n > 0) Save();
        return n;
    }

    public void Export(string id, string file) => File.WriteAllText(file, FormatAstroEq(Get(id)), new UTF8Encoding(true));

    /// <summary>ACC 存预设的文件夹（没装过就是 null）。</summary>
    public static string? AccFolder()
    {
        var pkgs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(pkgs)) return null;
        return Directory.EnumerateDirectories(pkgs, "AstroGaming.AstroCommandCenter_*")
            .Select(d => Path.Combine(d, "LocalState", "ASTRO A50 New Wireless"))
            .FirstOrDefault(Directory.Exists);
    }

    private static IEnumerable<string> AccPresetFiles()
    {
        var dir = AccFolder();
        return dir is null ? [] : Directory.EnumerateFiles(dir, "*.astroeq");
    }

    // ---------------- .astroeq（ACC 的 INI 格式） ----------------

    public static LibraryPreset ParseAstroEq(string text, string fallbackName)
    {
        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            int eq = line.IndexOf('=');
            if (line.StartsWith('[') || eq <= 0) continue;
            kv[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        double Num(string key, double def)
            => kv.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;

        if (!kv.ContainsKey("Eq_Band_1") || !kv.ContainsKey("Eq_Freq_Band_1"))
            throw new FormatException(L.T("不是 ACC 的 EQ 预设文件", "Not an Astro Command Center EQ preset file"));
        var p = new LibraryPreset
        {
            Name = kv.TryGetValue("Name", out var n) && n.Length > 0 ? n : fallbackName,
            Added = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
        };
        int[] defaultHz = [95, 406, 783, 3901, 6339];
        for (int i = 0; i < 5; i++)
        {
            p.Gains[i] = (int)Math.Round(Num($"Eq_Band_{i + 1}", 0));
            p.Hz[i] = (int)Math.Round(Num($"Eq_Freq_Band_{i + 1}", defaultHz[i]));
            p.Bw[i] = i is 0 or 4 ? 0 : (int)Math.Round(Num($"Eq_Bandwidth_{i + 1}", 2) * 4096);
        }
        Sanitize(p);
        return p;
    }

    public static string FormatAstroEq(LibraryPreset p)
    {
        var sb = new StringBuilder();
        sb.Append("[General]\r\nName=").Append(p.Name).Append("\r\n\r\n[Eq_Bands]\r\n");
        for (int i = 0; i < 5; i++) sb.Append($"Eq_Band_{i + 1}={p.Gains[i]}\r\n");
        for (int i = 0; i < 5; i++) sb.Append($"Eq_Freq_Band_{i + 1}={p.Hz[i]}\r\n");
        for (int i = 1; i < 4; i++)
            sb.Append($"Eq_Bandwidth_{i + 1}=").Append((p.Bw[i] / 4096.0).ToString("0.###", CultureInfo.InvariantCulture)).Append("\r\n");
        return sb.Append("\r\n").ToString();
    }

    // ---------------- 内部 ----------------

    private static void Sanitize(LibraryPreset p)
    {
        if (p.Gains.Length != 5 || p.Hz.Length != 5 || p.Bw.Length != 5) throw new FormatException(L.T("需要 5 个频段", "5 bands are required"));
        for (int i = 0; i < 5; i++)
        {
            p.Gains[i] = Math.Clamp(p.Gains[i], -7, 7);
            p.Hz[i] = Math.Clamp(p.Hz[i], 80, 15000);
            p.Bw[i] = i is 0 or 4 ? 0 : Math.Clamp(p.Bw[i], 409, 12288);
        }
        p.Name = p.Name.Trim();
        if (p.Name.Length == 0) p.Name = L.T("未命名", "Untitled");
        if (p.Name.Length > 40) p.Name = p.Name[..40];
    }

    private static string CheckName(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException(L.T("名称不能为空", "The name cannot be empty"));
        if (name.Length > 40) throw new ArgumentException(L.T("名称太长（最多 40 个字）", "The name is too long (40 characters max)"));
        return name;
    }

    private string UniqueName(string name)
    {
        var taken = All().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (int i = 2; ; i++)
            if (!taken.Contains($"{name} ({i})")) return $"{name} ({i})";
    }

    private LibraryPreset UserPreset(string id)
    {
        lock (_lock)
            return _user.FirstOrDefault(p => p.Id == id)
                ?? throw new ArgumentException(id.StartsWith("builtin-") ? L.T("内置预设不能修改", "Built-in presets cannot be changed") : L.T("预设库里没有这一条了", "This preset is no longer in the library"));
    }

    private void Save()
    {
        List<LibraryPreset> copy;
        lock (_lock) copy = [.. _user];
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(copy, Json));
        File.Move(tmp, _path, overwrite: true);
    }
}
