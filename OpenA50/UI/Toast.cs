using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace OpenA50.UI;

/// <summary>
/// Windows 原生通知（右下角弹出，并留在通知中心里）。
/// 托盘气泡（ShowBalloonTip）在 Windows 11 上会被静默丢弃，所以改用这个。
///
/// 非打包程序要发通知，需要先在 HKCU\Software\Classes\AppUserModelId 下登记一个应用 ID（名字和图标）。
/// 点通知时通过 opena50:// 协议重新调用本程序，单实例机制会把它转给正在运行的程序。
/// 没有引用 Windows SDK 投影（会让程序大 20 多 MB），直接通过 combase 调 WinRT。
/// </summary>
public static unsafe class Toast
{
    public const string Aumid = "OpenA50.App";
    public const string Scheme = "opena50";

    /// <summary>登记应用 ID 和 opena50:// 协议（只写当前用户的注册表，退出前不需要清理）。</summary>
    public static void Register()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenA50");
            Directory.CreateDirectory(dir);
            var icon = Path.Combine(dir, "icon.png");
            AppIcon.SavePng(icon, 128);

            using (var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{Aumid}"))
            {
                k.SetValue("DisplayName", "OpenA50");
                k.SetValue("IconUri", icon);
            }

            // 开发时从 bin\ 运行，不要把临时路径写进协议
            var exe = Environment.ProcessPath;
            if (exe is null || exe.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)) return;
            using var p = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
            p.SetValue("", "URL:OpenA50");
            p.SetValue("URL Protocol", "");
            using var c = p.CreateSubKey(@"shell\open\command");
            c.SetValue("", $"\"{exe}\" --open \"%1\"");
        }
        catch { /* 登记失败时 Show 会返回 false，退回托盘气泡 */ }
    }

    /// <summary>发一条通知。必须在 STA（UI）线程调用。失败返回 false。</summary>
    public static bool Show(string title, string body, string launch)
    {
        var xml = $"""
            <toast launch="{Esc(launch)}" activationType="protocol">
              <visual><binding template="ToastGeneric"><text>{Esc(title)}</text><text>{Esc(body)}</text></binding></visual>
            </toast>
            """;
        IntPtr doc = 0, docIo = 0, xmlDoc = 0, factory = 0, notification = 0, statics = 0, notifier = 0;
        try
        {
            Check(RoActivateInstance(H("Windows.Data.Xml.Dom.XmlDocument"), out doc));
            Check(Qi(doc, IID_IXmlDocumentIO, out docIo));
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(docIo, 6))(docIo, H(xml)));        // LoadXml
            Check(Qi(doc, IID_IXmlDocument, out xmlDoc));

            var iidF = IID_IToastNotificationFactory;
            Check(RoGetActivationFactory(H("Windows.UI.Notifications.ToastNotification"), ref iidF, out factory));
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, out IntPtr, int>)Vt(factory, 6))(factory, xmlDoc, out notification)); // CreateToastNotification

            var iidS = IID_IToastNotificationManagerStatics;
            Check(RoGetActivationFactory(H("Windows.UI.Notifications.ToastNotificationManager"), ref iidS, out statics));
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, out IntPtr, int>)Vt(statics, 7))(statics, H(Aumid), out notifier)); // CreateToastNotifierWithId
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(notifier, 6))(notifier, notification)); // Show
            return true;
        }
        catch { return false; }
        finally
        {
            foreach (var p in new[] { notifier, statics, notification, factory, xmlDoc, docIo, doc })
                if (p != 0) Marshal.Release(p);
            FreeStrings();
        }
    }

    // ---------------- WinRT 底层 ----------------

    private static readonly Guid IID_IXmlDocumentIO = new("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");
    private static readonly Guid IID_IXmlDocument = new("F7F3A506-1E87-42D6-BCFB-B8C809FA5494");
    private static readonly Guid IID_IToastNotificationFactory = new("04124B20-82C6-4229-B109-FD9ED4662B53");
    private static readonly Guid IID_IToastNotificationManagerStatics = new("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");

    [ThreadStatic] private static List<IntPtr>? _strings;

    private static IntPtr H(string s)
    {
        Check(WindowsCreateString(s, (uint)s.Length, out var h));
        (_strings ??= []).Add(h);
        return h;
    }

    private static void FreeStrings()
    {
        if (_strings is null) return;
        foreach (var h in _strings) WindowsDeleteString(h);
        _strings.Clear();
    }

    private static IntPtr Vt(IntPtr obj, int slot) => (*(IntPtr**)obj)[slot];

    private static int Qi(IntPtr obj, Guid iid, out IntPtr result) => Marshal.QueryInterface(obj, in iid, out result);

    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    private static string Esc(string s) => SecurityElement.Escape(s) ?? "";

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoActivateInstance(IntPtr classId, out IntPtr instance);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", PreserveSig = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string s, uint length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);
}
