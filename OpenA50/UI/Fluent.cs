using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace OpenA50.UI;

/// <summary>
/// Windows 11 外观：云母（Mica）/ 亚克力（Acrylic）窗口材质、深浅色标题栏、系统强调色。
/// 材质需要 Windows 11 22H2（build 22621）以上；更老的系统退回纯色背景。
/// </summary>
public static class Fluent
{
    public enum Backdrop { Mica = 2, Acrylic = 3 }

    public static bool BackdropSupported => Environment.OSVersion.Version.Build >= 22621;

    /// <summary>材质不可用时的纯色底（Windows 11 设置页的底色）。</summary>
    public static System.Drawing.Color Fallback(bool light)
        => light ? System.Drawing.Color.FromArgb(0xF3, 0xF3, 0xF3) : System.Drawing.Color.FromArgb(0x20, 0x20, 0x20);

    /// <summary>给窗口加上材质，并让 WPF 内容区透明，透出材质。必须在 SourceInitialized 之后调用。</summary>
    public static void Apply(Window w, Backdrop kind, bool light)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == 0) return;
        int dark = light ? 0 : 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));        // 深色标题栏 / 深色材质
        int round = 2;
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));       // 圆角

        if (!BackdropSupported)
        {
            var c = Fallback(light);
            w.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            return;
        }
        w.Background = Brushes.Transparent;
        if (HwndSource.FromHwnd(hwnd) is { } src) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(hwnd, ref m);
        int type = (int)kind;
        DwmSetWindowAttribute(hwnd, 38, ref type, sizeof(int));        // DWMWA_SYSTEMBACKDROP_TYPE
    }

    /// <summary>
    /// 系统强调色的两种变体（#RRGGBB）：浅色主题用 AccentDark1，深色主题用 AccentLight2，和 Windows 11 自己的控件一致。
    /// 读不到时返回 Windows 默认蓝。
    /// </summary>
    public static (string Light, string Dark) Accent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (k?.GetValue("AccentPalette") is byte[] p && p.Length >= 32)
            {
                string Hex(int i) => $"#{p[i * 4]:x2}{p[i * 4 + 1]:x2}{p[i * 4 + 2]:x2}";
                return (Hex(4), Hex(1));
            }
        }
        catch { }
        return ("#005fb8", "#60cdff");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref Margins margins);
}
