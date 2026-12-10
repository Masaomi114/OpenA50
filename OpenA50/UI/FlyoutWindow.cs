using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using OpenA50.Diagnostics;
using Microsoft.Web.WebView2.Wpf;
using Forms = System.Windows.Forms;

using OpenA50.Model;

namespace OpenA50.UI;

/// <summary>
/// 托盘小面板：左键托盘图标弹出在任务栏旁边，亚克力材质，点外面自动收起（和 Windows 快速设置一样）。
/// 页面是 web/flyout.html，和主窗口共用同一个 WebView2 环境与数据。
/// </summary>
public sealed class FlyoutWindow : Window
{
    private const double Gap = 12;
    private readonly AppController _app;
    private readonly DiagnosticsService _diag;
    private readonly Func<bool> _isLight;
    private readonly WebView2 _web = new();
    private Task? _init;
    private DateTime _hiddenAt;
    private bool _prewarming;

    /// <summary>请求打开主窗口（可带页面名）。</summary>
    public event Action<string?>? ExpandRequested;

    public FlyoutWindow(AppController app, DiagnosticsService diag, Func<bool> isLight)
    {
        _app = app;
        _diag = diag;
        _isLight = isLight;
        Title = "OpenA50";
        Width = 360;
        Height = 440;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // 保留 DWM 边框（才能有材质、阴影和圆角），但不要标题栏
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });
        Content = _web;
        SourceInitialized += (_, _) => ApplyTheme();
        Deactivated += (_, _) => { if (!_prewarming) HideFlyout(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HideFlyout(); };
    }

    public void ApplyTheme()
    {
        Fluent.Apply(this, Fluent.Backdrop.Acrylic, _isLight());
        if (!Fluent.BackdropSupported) _web.DefaultBackgroundColor = Fluent.Fallback(_isLight());
    }

    /// <summary>启动后在屏幕外悄悄加载一次页面，第一次弹出时就不用等。</summary>
    public async void Prewarm()
    {
        if (_init is not null) return;
        _prewarming = true;
        ShowActivated = false;
        Left = -10000; Top = -10000;
        Show();
        try { await EnsureWebAsync(); await Task.Delay(400); } catch { }
        if (_prewarming) Hide();
        _prewarming = false;
        ShowActivated = true;
    }

    private Task EnsureWebAsync() => _init ??= InitAsync();

    private async Task InitAsync()
    {
        var core = await WebHost.InitAsync(_web);
        WebHost.SetScheme(core, _diag.ThemeMode);
        _ = new WebBridge(core, _app, _diag)
        {
            Expand = page => { HideFlyout(); ExpandRequested?.Invoke(page); },
            HideFlyout = HideFlyout,
            FlyoutSize = h => { Height = Math.Ceiling(h); if (IsVisible && !_prewarming) Place(); },
        };
        var loaded = new TaskCompletionSource();
        core.NavigationCompleted += (_, _) => loaded.TrySetResult();
        core.Navigate($"https://{WebHost.Host}/flyout.html?lang={L.Code}");
        L.Changed += () => Dispatcher.BeginInvoke(() => core.Navigate($"https://{WebHost.Host}/flyout.html?lang={L.Code}"));
        await loaded.Task;
    }

    /// <summary>托盘左键：显示 / 收起。</summary>
    public void Toggle()
    {
        if (IsVisible && !_prewarming) { HideFlyout(); return; }
        // 点托盘图标时，小面板先因为失去焦点收起，紧接着又收到这次点击：不要立刻再弹出来
        if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 300) return;
        ShowFlyout();
    }

    public async void ShowFlyout()
    {
        _prewarming = false;
        ShowActivated = true;
        Place();
        Show();
        Activate();
        try { await EnsureWebAsync(); } catch { return; }
        _web.Focus();
    }

    public void HideFlyout()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.Now;
        Hide();
    }

    /// <summary>贴着任务栏、靠近托盘的位置（任务栏在哪条边就贴哪条边）。</summary>
    private void Place()
    {
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        var wa = screen.WorkingArea;
        var b = screen.Bounds;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var src = HwndSource.FromHwnd(hwnd);
        var t = src?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
        var tl = t.Transform(new Point(wa.Left, wa.Top));
        var br = t.Transform(new Point(wa.Right, wa.Bottom));

        bool taskbarTop = wa.Top > b.Top, taskbarLeft = wa.Left > b.Left;
        Left = taskbarLeft ? tl.X + Gap : br.X - Width - Gap;
        Top = taskbarTop ? tl.Y + Gap : br.Y - Height - Gap;
    }
}
