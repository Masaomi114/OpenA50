using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using OpenA50.Diagnostics;
using OpenA50.Model;
using OpenA50.UI;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace OpenA50;

public partial class MainWindow : Window
{
    public const string Host = WebHost.Host;

    private readonly AppController _app;
    private readonly DiagnosticsService _diag;
    private WebBridge? _bridge;
    private string? _startPage;
    private bool _webStarted;

    public MainWindow(AppController app, DiagnosticsService diag)
    {
        InitializeComponent();
        _app = app;
        _diag = diag;
        Icon = AppIcon.Window;
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(ApplyTheme);
        };
        SourceInitialized += (_, _) => ApplyTheme();
        Loaded += async (_, _) => await StartWebAsync();
    }

    /// <summary>为 true 时真正关闭；否则点 × 只是收进托盘。</summary>
    public bool AllowClose { get; set; }

    /// <summary>调试用：页面加载完后把画面存成 PNG（--capture 参数）。</summary>
    public string? CapturePath { get; set; }

    /// <summary>调试用：截图前先在页面里执行这个 JS 文件（--script 参数），用来自动化验证界面操作。</summary>
    public string? ScriptPath { get; set; }

    public event Action? HiddenToTray;

    /// <summary>主窗口请求"收起为小面板"。</summary>
    public event Action? CollapseRequested;
    /// <summary>外观变了（小面板跟着变）。</summary>
    public event Action? ThemeApplied;

    /// <summary>当前实际是不是浅色：用户选了白天/黑夜就用选的，自动则跟随 Windows。</summary>
    public bool IsLight() => _diag.ThemeMode switch
    {
        "light" => true,
        "dark" => false,
        _ => IsLightTheme(),
    };

    /// <summary>切换外观（设置页的 自动 / 白天 / 黑夜）。</summary>
    public void SetTheme(string mode)
    {
        _diag.ThemeMode = mode;
        ApplyTheme();
    }

    public static bool IsLightTheme()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("AppsUseLightTheme") is not int v || v != 0;
    }

    private void ApplyTheme()
    {
        Fluent.Apply(this, Fluent.Backdrop.Mica, IsLight());
        if (!Fluent.BackdropSupported) Web.DefaultBackgroundColor = Fluent.Fallback(IsLight());
        if (Web.CoreWebView2 is { } core) WebHost.SetScheme(core, _diag.ThemeMode);
        ThemeApplied?.Invoke();
    }

    private async Task StartWebAsync()
    {
        if (_webStarted) return;
        _webStarted = true;

        var core = await WebHost.InitAsync(Web);
        ApplyTheme();
        _bridge = new WebBridge(core, _app, _diag) { ThemeChanged = SetTheme, Collapse = () => CollapseRequested?.Invoke() };
        if (CapturePath is not null)
            core.NavigationCompleted += async (_, _) => await CaptureAsync(CapturePath);

        core.Navigate($"https://{Host}/index.html?lang={L.Code}" + (_startPage is null ? "" : "#" + _startPage));
        // 切换语言：页面带着新语言重新加载（网页里的文字在加载时按语言生成）
        L.Changed += () => Dispatcher.BeginInvoke(() => core.Navigate($"https://{Host}/index.html?lang={L.Code}#settings"));
    }

    private async Task CaptureAsync(string path)
    {
        await Task.Delay(3000); // 等设备数据和动画
        if (ScriptPath is not null)
        {
            // 脚本可以返回一个 Promise；ExecuteScriptAsync 不等 Promise，所以脚本自己约定写入 window.__done
            await Web.CoreWebView2.ExecuteScriptAsync(await File.ReadAllTextAsync(ScriptPath));
            for (int i = 0; i < 100; i++)
            {
                if (await Web.CoreWebView2.ExecuteScriptAsync("window.__done === true") == "true") break;
                await Task.Delay(100);
            }
        }
        await using var fs = File.Create(path);
        await Web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
        }
        base.OnClosing(e);
    }

    /// <summary>打开窗口并切到某一页（点通知时跳到诊断页）。</summary>
    public void ShowPage(string page)
    {
        if (_bridge is null) _startPage = page;
        else _bridge.Navigate(page);
        ShowAndActivate();
    }

    public void ShowAndActivate()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

}
