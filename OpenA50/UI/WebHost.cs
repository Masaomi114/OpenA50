using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace OpenA50.UI;

/// <summary>主窗口和托盘小面板共用的 WebView2 环境与初始化（同一个浏览器进程、同一套页面文件）。</summary>
public static class WebHost
{
    public const string Host = "opena50.app";

    private static Task<CoreWebView2Environment>? _env;

    /// <summary>只能在 UI 线程调用。</summary>
    public static Task<CoreWebView2Environment> Environment()
    {
        var userData = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "OpenA50", "WebView2");
        return _env ??= CoreWebView2Environment.CreateAsync(null, userData);
    }

    public static async Task<CoreWebView2> InitAsync(WebView2 web)
    {
        // 背景透明：透出窗口的云母 / 亚克力材质（必须在初始化之前设）
        web.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        await web.EnsureCoreWebView2Async(await Environment());
        var core = web.CoreWebView2;

        var s = core.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsStatusBarEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsPinchZoomEnabled = false;
        s.IsSwipeNavigationEnabled = false;
#if !DEBUG
        s.AreDevToolsEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "web"), CoreWebView2HostResourceAccessKind.Deny);
        // 只允许打开自己的页面
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        return core;
    }

    /// <summary>页面的 prefers-color-scheme 跟随外观设置（两个窗口共用一个 Profile，设一次两边都变）。</summary>
    public static void SetScheme(CoreWebView2 core, string mode)
        => core.Profile.PreferredColorScheme = mode switch
        {
            "light" => CoreWebView2PreferredColorScheme.Light,
            "dark" => CoreWebView2PreferredColorScheme.Dark,
            _ => CoreWebView2PreferredColorScheme.Auto,
        };
}
