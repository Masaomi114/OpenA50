using System.Windows;
using OpenA50.Core;
using OpenA50.Diagnostics;
using OpenA50.Model;
using OpenA50.UI;

namespace OpenA50;

/// <summary>
/// 启动参数：
///   --minimized   只放在托盘里启动（开机自启用）
///   --eq 1|2|3    直接切换 EQ 后退出，可绑到快捷方式 / 宏键上
/// </summary>
public partial class App : Application
{
    private const string MutexName = "OpenA50.SingleInstance";
    private const string ShowEventName = "OpenA50.ShowWindow";
    private const string DiagEventName = "OpenA50.ShowDiagnostics";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _diagEvent;
    private readonly List<EventWaitHandle> _eqEvents = [];
    private DeviceService? _svc;
    private DiagnosticsService? _diag;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private FlyoutWindow? _flyout;
    private bool _trayHintShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args.Select(a => a.ToLowerInvariant()).ToArray();

        int eqIndex = Array.IndexOf(args, "--eq");
        if (eqIndex >= 0)
        {
            int code = eqIndex + 1 < args.Length && int.TryParse(args[eqIndex + 1], out var p)
                ? QuickSwitchEq(p) : 2;
            Shutdown(code);
            return;
        }

        // 调试：发一条测试通知后退出（退出码 0 = Windows 接受了通知）
        if (args.Contains("--test-toast"))
        {
            Toast.Register();
            Shutdown(Toast.Show(L.T("OpenA50 通知测试", "OpenA50 notification test"), L.T("如果你在右下角看到这条，说明系统通知正常。点它会打开诊断页。", "If you can see this, Windows notifications work. Click it to open the Diagnostics page."), $"{Toast.Scheme}://diag") ? 0 : 1);
            return;
        }

        // 点系统通知时以 --open opena50://diag 启动
        int openIndex = Array.IndexOf(args, "--open");
        bool openDiag = openIndex >= 0 && openIndex + 1 < args.Length && args[openIndex + 1].Contains("diag");

        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // 已经在运行：叫它把窗口拿出来（点通知时直接打开诊断页）
            try { EventWaitHandle.OpenExisting(openDiag ? DiagEventName : ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, executeOnlyOnce: false);
        _diagEvent = new EventWaitHandle(false, EventResetMode.AutoReset, DiagEventName);
        ThreadPool.RegisterWaitForSingleObject(_diagEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _window?.ShowPage("diag")), null, Timeout.Infinite, executeOnlyOnce: false);

        Toast.Register();

        EnableAutoStartOnFirstRun();
        try { AutoStart.MigrateFromRunKey(); } catch { /* 迁移失败不影响使用 */ }

        _svc = new DeviceService();
        _diag = new DiagnosticsService(_svc, OpenStore());
        L.Apply(_diag.Language);
        var app = new AppController(_svc, _diag);
        _window = new MainWindow(app, _diag);
        int capIndex = Array.IndexOf(args, "--capture");
        if (capIndex >= 0 && capIndex + 1 < e.Args.Length) _window.CapturePath = e.Args[capIndex + 1];
        int scriptIndex = Array.IndexOf(args, "--script");
        if (scriptIndex >= 0 && scriptIndex + 1 < e.Args.Length) _window.ScriptPath = e.Args[scriptIndex + 1];
        _window.HiddenToTray += () =>
        {
            if (_trayHintShown) return;
            _trayHintShown = true;
            _tray?.Notify(L.T("已收进托盘，右键图标可以直接切 EQ", "Minimized to the tray. Right-click the icon to switch EQ."));
        };
        // 托盘小面板（左键托盘图标弹出），和主窗口随时互跳
        _flyout = new FlyoutWindow(app, _diag, () => _window!.IsLight());
        _flyout.ExpandRequested += page => { if (page is null) ShowWindow(); else _window.ShowPage(page); };
        _window.CollapseRequested += () => { _window.Hide(); _flyout.ShowFlyout(); };
        _window.ThemeApplied += () => _flyout?.ApplyTheme();
        _tray = new TrayIcon(app, ShowWindow, ExitApp, () => _window?.ShowPage("diag"), ReportSwitchFromTray, () => _flyout.Toggle());
        L.Changed += () => Dispatcher.BeginInvoke(() => _tray?.Update());
        _diag.EventAdded += (ev, notify) =>
        {
            if (notify) Dispatcher.BeginInvoke(() => _tray?.NotifyEvent(ev.Title, ev.What, ev.Level != "info"));
        };

        if (openDiag) _window.ShowPage("diag");
        else if (!args.Contains("--minimized")) _window.Show();
        _diag.Start();
        app.Start();
        // 别的进程用 --eq n 请求切 EQ：由这里（唯一和基站通信的程序）去切
        for (int i = 1; i <= 3; i++)
        {
            int preset = i;
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, EqEventName(preset));
            _eqEvents.Add(ev);
            ThreadPool.RegisterWaitForSingleObject(ev,
                (_, _) => Dispatcher.BeginInvoke(async () => await app.Eq.SelectPresetAsync(preset)), null, Timeout.Infinite, executeOnlyOnce: false);
        }
        // 启动几秒后在屏幕外预加载小面板，第一次点托盘时不用等页面加载
        var warm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        warm.Tick += (_, _) => { warm.Stop(); _flyout?.Prewarm(); };
        warm.Start();
    }

    private void ShowWindow() => _window?.ShowAndActivate();

    /// <summary>托盘菜单"我刚拨了关机"：后台记录现场，完成后用通知告诉结果，点通知打开诊断页。</summary>
    private async void ReportSwitchFromTray()
    {
        if (_diag is null) return;
        _tray?.Notify(L.T("正在记录现场，读耳机日志大约需要几秒…", "Recording what happened; reading the headset log takes a few seconds…"));
        try
        {
            var ev = await Task.Run(() => _diag.ReportSwitchFailureAsync());
            if (ev is not null) _tray?.NotifyEvent(L.T("已记录：拨了关机，耳机没关", "Recorded: switched off, but the headset stayed on"), ev.Cause, true);
        }
        catch (Exception ex) { _tray?.Notify(L.T("记录失败：", "Recording failed: ") + ex.Message); }
    }

    /// <summary>打开项目文件夹 data\ 下的数据库；打不开（例如没有写权限）时退回用户目录。</summary>
    private static DiagStore OpenStore()
    {
        try { return new DiagStore(DiagStore.DefaultPath()); }
        catch
        {
            return new DiagStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenA50", "data", "opena50.db"));
        }
    }

    /// <summary>诊断需要常驻后台：第一次运行时默认打开开机自启（之后尊重用户在设置里的选择）。</summary>
    private static void EnableAutoStartOnFirstRun()
    {
        var marker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenA50", "first-run.done");
        if (File.Exists(marker)) return;
        // 开发时从 bin\ 里运行，不要把临时路径写进开机启动
        if (Environment.ProcessPath?.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) == true) return;
        try
        {
            AutoStart.Enabled = true;
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, DateTime.Now.ToString("O"));
        }
        catch { /* 写注册表失败不影响使用 */ }
    }

    private void ExitApp()
    {
        _flyout?.Close();
        if (_window is not null) { _window.AllowClose = true; _window.Close(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _diag?.Dispose();
        _svc?.Dispose();
        _showEvent?.Dispose();
        _diagEvent?.Dispose();
        foreach (var ev in _eqEvents) ev.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// --eq n：OpenA50 已经在运行时交给它去切（同一时间只能有一个程序和基站通信，
    /// 两个程序同时发命令会把基站卡死）；没在运行时才自己打开基站切一下就退出。
    /// 退出码：0 成功，1 失败（没找到基站等），2 参数不对。
    /// </summary>
    private static int QuickSwitchEq(int preset)
    {
        if (preset is < 1 or > 3) return 2;
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(EqEventName(preset)).Set(); return 0; }
            catch { return 1; } // 正在运行的是没有这个功能的旧版本
        }
        try
        {
            using var dev = A50Device.TryOpen();
            if (dev is null) return 1;
            dev.SetActiveEqAsync(preset).GetAwaiter().GetResult();
            return 0;
        }
        catch { return 1; }
        finally { mutex.ReleaseMutex(); }
    }

    private static string EqEventName(int preset) => $"OpenA50.SwitchEq{preset}";
}
