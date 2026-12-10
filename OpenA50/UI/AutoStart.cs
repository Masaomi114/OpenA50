namespace OpenA50.UI;

/// <summary>
/// 开机自启：在“启动”文件夹（shell:startup）里放一个快捷方式，带 --minimized，开机后只进托盘。
/// 以前写在 HKCU\...\Run 里，但实测这台电脑登录时 Explorer 会静默跳过这一项（其他程序都启动了，
/// 日志里没有任何记录），所以改用快捷方式；启动时自动把旧的 Run 项迁移过来。两处不能同时存在，
/// 否则会启动两次，第二个实例会把主窗口叫出来。
/// </summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "OpenA50";

    private static string LinkPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), Name + ".lnk");

    public static bool Enabled
    {
        get => File.Exists(LinkPath);
        set
        {
            RemoveRunValue();
            if (value) CreateLink();
            else if (File.Exists(LinkPath)) File.Delete(LinkPath);
        }
    }

    /// <summary>旧版本写过 Run 项：换成快捷方式（只在发布版里做，bin\ 里运行时不动）。</summary>
    public static void MigrateFromRunKey()
    {
        if (Environment.ProcessPath?.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) == true) return;
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
        if (k?.GetValue(Name) is null) { RefreshLink(); return; }
        Enabled = true;
    }

    /// <summary>程序挪了位置：快捷方式指向的不是现在这个 exe 时重新生成。</summary>
    private static void RefreshLink()
    {
        if (!File.Exists(LinkPath)) return;
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic lnk = shell.CreateShortcut(LinkPath);
            string target = lnk.TargetPath;
            if (!string.Equals(target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) CreateLink();
        }
        catch { }
    }

    private static void CreateLink()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException(L.T("找不到程序路径", "Cannot find the program path"));
        Directory.CreateDirectory(Path.GetDirectoryName(LinkPath)!);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic lnk = shell.CreateShortcut(LinkPath);
        lnk.TargetPath = exe;
        lnk.Arguments = "--minimized";
        lnk.WorkingDirectory = Path.GetDirectoryName(exe);
        lnk.Description = L.T("OpenA50（A50 控制和诊断）", "OpenA50 (A50 control and diagnostics)");
        lnk.IconLocation = exe + ",0";
        lnk.Save();
    }

    private static void RemoveRunValue()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        k?.DeleteValue(Name, false);
    }
}
