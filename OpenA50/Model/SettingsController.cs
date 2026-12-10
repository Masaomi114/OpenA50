using OpenA50.Core;

namespace OpenA50.Model;

/// <summary>语音页的设置（噪声门、麦克风、侧音、开机默认平衡、提示音）、改名和“保存到耳机”。</summary>
public sealed class SettingsController(DeviceSession s)
{
    private AppState State => s.State;

    public async Task LoadAsync()
    {
        State.NoiseGate = (int)await s.RunAsync(d => d.GetNoiseGateAsync());
        State.MicLevel = await s.RunAsync(d => d.GetSliderAsync(Slider.Mic));
        State.SideTone = await s.RunAsync(d => d.GetSliderAsync(Slider.SideTone));
        State.Balance = await s.RunAsync(d => d.GetDefaultBalanceAsync());
        State.AlertVolume = await s.RunAsync(d => d.GetAlertVolumeAsync());
    }

    public void SetNoiseGate(int value)
    {
        value = Math.Clamp(value, 0, 3);
        if (Change(State.NoiseGate, value, v => State.NoiseGate = v))
            s.Send("gate", d => d.SetNoiseGateAsync((NoiseGateMode)value));
    }

    public void SetMicLevel(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (Change(State.MicLevel, value, v => State.MicLevel = v))
            s.Send("mic", d => d.SetSliderAsync(Slider.Mic, value));
    }

    public void SetSideTone(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (Change(State.SideTone, value, v => State.SideTone = v))
            s.Send("side", d => d.SetSliderAsync(Slider.SideTone, value));
    }

    public void SetBalance(int value)
    {
        value = Math.Clamp(value, 0, 255);
        if (Change(State.Balance, value, v => State.Balance = v))
            s.Send("bal", d => d.SetDefaultBalanceAsync(value));
    }

    public void SetAlertVolume(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (Change(State.AlertVolume, value, v => State.AlertVolume = v))
            s.Send("alert", d => d.SetAlertVolumeAsync(value));
    }

    /// <summary>给当前槽位改名（写进耳机，还没保存）。</summary>
    public async Task RenameAsync(string name)
    {
        int preset = State.ActivePreset;
        name = name.Trim();
        try
        {
            await s.RunAsync(d => d.SetEqNameAsync(preset, name));
            State.SetPresetName(preset, name);
            if (State.Audition is { } a) a.OtherChanged = true;
            State.Dirty = true;
            State.Message = L.T("名称已修改，记得点“保存到耳机”", "Renamed; remember to click \"Save to headset\"");
        }
        catch (Exception ex) { s.ShowError(ex); }
        s.RaiseSummary();
    }

    /// <summary>把当前生效的设置写进耳机闪存（断电不丢），同时结束试听。</summary>
    public async Task SaveAsync()
    {
        try
        {
            State.Message = L.T("正在保存…", "Saving…");
            await s.RunAsync(d => d.SaveAsync());
            State.Dirty = false;
            State.Audition = null;
            State.Message = L.T("已保存到耳机，断电也不会丢", "Saved to the headset; it survives power-off");
        }
        catch (Exception ex) { s.ShowError(ex); }
    }

    /// <summary>值真的变了才算（从设备加载时只更新显示，不发回去）。</summary>
    private bool Change(int old, int value, Action<int> set)
    {
        if (old == value) return false;
        set(value);
        return !s.Loading;
    }
}
