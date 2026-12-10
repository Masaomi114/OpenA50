using System.Text.Json;
using System.Windows.Threading;
using OpenA50.Core;
using OpenA50.Diagnostics;
using OpenA50.Model;
using Microsoft.Web.WebView2.Core;

namespace OpenA50.UI;

/// <summary>
/// 网页 ↔ C# 的通道。
/// 网页发：{ id, method, params }，C# 回：{ type:"reply", id, ok, result?, error? }
/// C# 主动推：{ type:"state", state:{...} }（状态有变化时合并成一次推送）、{ type:"event" }、{ type:"nav" }
/// 每个方法在构造函数里登记一次（<see cref="On"/>），参数按 JSON 自动转成对应的记录类型。
/// </summary>
public sealed class WebBridge
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly CoreWebView2 _web;
    private readonly AppController _app;
    private readonly DiagnosticsService _diag;
    private readonly DispatcherTimer _flush;
    private readonly Dictionary<string, Func<JsonElement, Task<object?>>> _methods = [];

    /// <summary>设置页切换外观时调用（由窗口提供）。</summary>
    public Action<string>? ThemeChanged { get; init; }
    /// <summary>主窗口："收起为小面板"。</summary>
    public Action? Collapse { get; init; }
    /// <summary>小面板："打开完整窗口"（可带页面名，如 diag）。</summary>
    public Action<string?>? Expand { get; init; }
    /// <summary>小面板：按 Esc 等请求收起。</summary>
    public Action? HideFlyout { get; init; }
    /// <summary>小面板：页面内容高度变了（CSS 像素 = WPF 的设备无关单位）。</summary>
    public Action<double>? FlyoutSize { get; init; }

    // 参数记录（网页传来的 params）
    private sealed record ValueArg<T>(T Value);
    private sealed record PresetArg(int Preset);
    private sealed record GainArg(int Band, int Gain);
    private sealed record NameArg(string? Name);
    private sealed record IdArg(string Id);
    private sealed record IdNameArg(string Id, string? Name);
    private sealed record PageArg(string? Page);
    private sealed record HeightArg(double H);
    private sealed record EventsArg(long Before = 0, int Limit = 100);
    private sealed record RangeArg(long From, long To, int Limit = 300);

    public WebBridge(CoreWebView2 web, AppController app, DiagnosticsService diag)
    {
        _web = web;
        _app = app;
        _diag = diag;
        var ui = Dispatcher.CurrentDispatcher;
        // 新事件实时推给页面（时间线和曲线上的标记）
        diag.EventAdded += (ev, _) => ui.BeginInvoke(() => Post(new { type = "event", @event = ev }));
        // 拖滑块时状态会连续变化，合并到每 30ms 最多推一次
        _flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _flush.Tick += (_, _) => { _flush.Stop(); PushState(); };
        app.State.Changed += () => { if (!_flush.IsEnabled) _flush.Start(); };
        web.WebMessageReceived += OnMessage;
        Register();
    }

    public void PushState() => Post(new { type = "state", state = _app.Snapshot() });

    public void Navigate(string page) => Post(new { type = "nav", page });

    // ---------------- 方法表 ----------------

    private void Register()
    {
        var eq = _app.Eq;
        var set = _app.Settings;
        var lib = eq.Library;

        // 状态和设备
        On("getState", () => PushState());
        On<PresetArg>("selectPreset", a => eq.SelectPresetAsync(a.Preset));
        On<GainArg>("setGain", a => eq.SetBandGain(a.Band, a.Gain));
        On("resetEq", eq.ResetGains);
        On<NameArg>("rename", a => set.RenameAsync(a.Name ?? ""));
        On<ValueArg<int>>("setNoiseGate", a => set.SetNoiseGate(a.Value));
        On<ValueArg<int>>("setMicLevel", a => set.SetMicLevel(a.Value));
        On<ValueArg<int>>("setSideTone", a => set.SetSideTone(a.Value));
        On<ValueArg<int>>("setBalance", a => set.SetBalance(a.Value));
        On<ValueArg<int>>("setAlertVolume", a => set.SetAlertVolume(a.Value));
        On("save", set.SaveAsync);
        On("refresh", _app.LoadAllAsync);

        // 设置
        On<ValueArg<bool>>("setAutoStart", a => _app.AutoStartEnabled = a.Value);
        On<ValueArg<string>>("setTheme", a => { ThemeChanged?.Invoke(a.Value ?? "auto"); PushState(); });
        On<ValueArg<string>>("setLanguage", a => { _diag.Language = a.Value ?? "auto"; L.Apply(_diag.Language); PushState(); });
        On<ValueArg<bool>>("setHeadsetLog", a => { _diag.HeadsetLogEnabled = a.Value; PushState(); });
        On<ValueArg<bool>>("setNotify", a => { _diag.NotifyEnabled = a.Value; PushState(); });
        On("openDataFolder", () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_diag.Store.Path}\""));

        // 诊断数据
        OnResult<EventsArg>("getEvents", a => Background(() => _diag.Store.Events(a.Before, Math.Clamp(a.Limit, 1, 500))));
        // 紧凑格式：[ts, base, on, docked, battery, charging, audioOk, audioDefault, error]
        OnResult<RangeArg>("getSeries", a => Background(() => _diag.Store.Samples(a.From, a.To)
            .Select(s => new object?[] { s.Ts, s.Base, s.On, s.Docked, s.Battery, s.Charging, s.AudioOk, s.AudioDefault, s.Error }).ToList()));
        // 紧凑格式：[ts, src, line, approx]
        OnResult<RangeArg>("getDevLog", a => Background(() => _diag.Store.DevLog(a.From, a.To, null, Math.Clamp(a.Limit, 1, 1000))
            .Select(x => new object[] { x.Ts, x.Src, x.Line, x.Approx }).ToList()));
        OnResult("reportSwitch", async () => (object?)await Task.Run(_diag.ReportSwitchFailureAsync));

        // 预设库
        OnResult("getLibrary", () => Task.FromResult<object?>(LibraryList()));
        On<IdArg>("applyLibrary", a => eq.ApplyLibraryAsync(a.Id));
        OnResult<NameArg>("saveToLibrary", a => Brief(eq.SaveCurrentToLibrary(a.Name ?? "")));
        On("undoAudition", eq.UndoAuditionAsync);
        On("keepAudition", eq.KeepAudition);
        On("saveAudition", eq.SaveAuditionToLibrary);
        OnResult("newBlank", async () => Brief(await eq.NewBlankAsync()));
        On<IdNameArg>("renameLibrary", a => lib.Rename(a.Id, a.Name ?? ""));
        On<IdArg>("deleteLibrary", a => lib.Delete(a.Id));
        OnResult("importLibrary", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = L.T("导入 EQ 预设", "Import EQ presets"), Filter = L.T("ASTRO EQ 预设 (*.astroeq)|*.astroeq", "ASTRO EQ presets (*.astroeq)|*.astroeq"), Multiselect = true,
                InitialDirectory = EqLibrary.AccFolder() ?? "",
            };
            return Task.FromResult<object?>(ShowDialog(dlg) ? lib.Import(dlg.FileNames) : null);
        });
        OnResult<IdArg>("exportLibrary", a =>
        {
            var preset = lib.Get(a.Id);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = L.T("导出 EQ 预设", "Export EQ preset"), Filter = L.T("ASTRO EQ 预设 (*.astroeq)|*.astroeq", "ASTRO EQ presets (*.astroeq)|*.astroeq"),
                FileName = string.Concat(preset.Name.Split(Path.GetInvalidFileNameChars())) + ".astroeq",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            bool done = ShowDialog(dlg);
            if (done) lib.Export(preset.Id, dlg.FileName);
            return Task.FromResult<object?>(done);
        });

        // 窗口
        On("collapse", () => Collapse?.Invoke());
        On<PageArg>("expand", a => Expand?.Invoke(a.Page));
        On("hideFlyout", () => HideFlyout?.Invoke());
        On<HeightArg>("flyoutSize", a => FlyoutSize?.Invoke(a.H));
    }

    private static object Brief(LibraryPreset p) => new { id = p.Id, name = p.Name };

    private object[] LibraryList() => _app.Eq.Library.All()
        .Select(x => new { id = x.Id, name = x.Name, builtIn = x.BuiltIn, gains = x.Gains, hz = x.Hz, bw = x.Bw })
        .ToArray<object>();

    private static async Task<object?> Background<T>(Func<T> f) => await Task.Run(f);

    // 登记方法的几种写法：有没有参数、同步还是异步、有没有返回值
    private void On(string name, Action f) => _methods[name] = _ => { f(); return Task.FromResult<object?>(null); };
    private void On(string name, Func<Task> f) => _methods[name] = async _ => { await f(); return null; };
    private void On<T>(string name, Action<T> f) => _methods[name] = p => { f(Args<T>(p)); return Task.FromResult<object?>(null); };
    private void On<T>(string name, Func<T, Task> f) => _methods[name] = async p => { await f(Args<T>(p)); return null; };
    private void OnResult(string name, Func<Task<object?>> f) => _methods[name] = _ => f();
    private void OnResult<T>(string name, Func<T, Task<object?>> f) => _methods[name] = p => f(Args<T>(p));
    private void OnResult<T>(string name, Func<T, object?> f) => _methods[name] = p => Task.FromResult(f(Args<T>(p)));

    private static T Args<T>(JsonElement p)
        => p.ValueKind == JsonValueKind.Object
            ? p.Deserialize<T>(Json) ?? throw new A50Exception(L.T("参数不对", "Bad parameters"))
            : JsonSerializer.Deserialize<T>("{}", Json) ?? throw new A50Exception(L.T("缺少参数", "Missing parameters"));

    // ---------------- 收发 ----------------

    private void Post(object msg)
    {
        try { _web.PostWebMessageAsJson(JsonSerializer.Serialize(msg, Json)); }
        catch (InvalidOperationException) { /* 窗口关闭中 */ }
    }

    private static bool ShowDialog(Microsoft.Win32.CommonDialog dlg)
        => (Owner() is { } o ? dlg.ShowDialog(o) : dlg.ShowDialog()) == true;

    private static System.Windows.Window? Owner()
        => System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive)
           ?? System.Windows.Application.Current.MainWindow;

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? id = null;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            id = root.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
            var method = root.GetProperty("method").GetString() ?? "";
            var p = root.TryGetProperty("params", out var pe) ? pe.Clone() : default;
            if (!_methods.TryGetValue(method, out var handler)) throw new A50Exception(L.T("未知操作：", "Unknown action: ") + method);
            var result = await handler(p);
            Post(result is null ? new { type = "reply", id, ok = true } : new { type = "reply", id, ok = true, result });
        }
        catch (Exception ex)
        {
            Post(new { type = "reply", id, ok = false, error = ex.Message });
        }
    }
}
