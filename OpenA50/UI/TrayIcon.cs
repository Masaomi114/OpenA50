using OpenA50.Model;
using Forms = System.Windows.Forms;

namespace OpenA50.UI;

/// <summary>托盘图标：右键直接切 EQ，双击打开窗口。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly AppController _app;
    private readonly Forms.ToolStripMenuItem[] _presetItems = new Forms.ToolStripMenuItem[3];
    private readonly Forms.ToolStripMenuItem _autoStart;
    /// <summary>固定菜单项和它们的文字（切换语言时重新取）。</summary>
    private readonly List<(Forms.ToolStripItem item, Func<string> text)> _labels = [];

    public TrayIcon(AppController app, Action showWindow, Action exit, Action? openDiagnostics = null, Action? reportSwitch = null, Action? leftClick = null)
    {
        _app = app;
        var menu = new Forms.ContextMenuStrip();
        for (int i = 0; i < 3; i++)
        {
            int preset = i + 1;
            _presetItems[i] = new Forms.ToolStripMenuItem($"EQ {preset}", null, async (_, _) => await app.Eq.SelectPresetAsync(preset));
            menu.Items.Add(_presetItems[i]);
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        if (reportSwitch is not null)
        {
            _labels.Add((menu.Items.Add("", null, (_, _) => reportSwitch()), () => L.T("我刚拨了关机，耳机没关", "I just switched off, but the headset stayed on")));
            menu.Items.Add(new Forms.ToolStripSeparator());
        }
        _labels.Add((menu.Items.Add("", null, (_, _) => showWindow()), () => L.T("打开完整窗口", "Open full window")));
        _autoStart = new Forms.ToolStripMenuItem("", null, (_, _) =>
        {
            AutoStart.Enabled = !AutoStart.Enabled;
            _autoStart!.Checked = AutoStart.Enabled;
        }) { Checked = AutoStart.Enabled };
        menu.Items.Add(_autoStart);
        _labels.Add((_autoStart, () => L.T("开机自动启动", "Start with Windows")));
        _labels.Add((menu.Items.Add("", null, (_, _) => exit()), () => L.T("退出", "Exit")));
        menu.Opening += (_, _) => Update();

        _icon = new Forms.NotifyIcon
        {
            Icon = AppIcon.Tray,
            ContextMenuStrip = menu,
            Visible = true,
        };
        // 左键弹出小面板（没有小面板时打开主窗口）
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) (leftClick ?? showWindow)(); };
        // 点诊断通知时打开诊断页；其他提示打开主窗口
        _icon.BalloonTipClicked += (_, _) => { if (_lastWasDiag && openDiagnostics is not null) openDiagnostics(); else showWindow(); };
        app.SummaryChanged += Update;
        Update();
    }

    private bool _lastWasDiag;

    public void Notify(string text)
    {
        _lastWasDiag = false;
        _icon.ShowBalloonTip(2500, "OpenA50", text, Forms.ToolTipIcon.None);
    }

    /// <summary>诊断事件的系统通知（Windows 11 上显示为通知中心里的通知）。</summary>
    public void NotifyEvent(string title, string text, bool error)
    {
        _lastWasDiag = true;
        if (text.Length > 200) text = text[..200] + "…";
        // 优先用 Windows 原生通知；失败时才退回托盘气泡
        if (Toast.Show(title, text, $"{Toast.Scheme}://diag")) return;
        _icon.ShowBalloonTip(8000, title, string.IsNullOrEmpty(text) ? " " : text, error ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
    }

    public void Update()
    {
        foreach (var (item, label) in _labels) item.Text = label();
        var st = _app.State;
        var text = st.TrayText;
        _icon.Text = text.Length > 63 ? text[..63] : text;
        for (int i = 0; i < 3; i++)
        {
            _presetItems[i].Text = $"EQ {i + 1}：{st.PresetNames[i]}";
            _presetItems[i].Checked = st.ActivePreset == i + 1;
            _presetItems[i].Enabled = st.Connected;
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
