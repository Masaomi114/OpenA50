using OpenA50.Core;

namespace OpenA50.Model;

/// <summary>
/// 耳机里的 3 个 EQ 槽位：切换、调增益、读曲线，以及预设库的“试听 / 撤销 / 保留”。
/// 试听 = 把库里一条曲线写进当前槽位；第一次套用前记下槽位原来的样子，撤销时写回。
/// </summary>
public sealed class EqController(DeviceSession s, EqLibrary library)
{
    private AppState State => s.State;

    public EqLibrary Library { get; } = library;

    // ---------------- 读 ----------------

    public async Task LoadNamesAsync()
    {
        for (int i = 1; i <= 3; i++)
        {
            int preset = i;
            State.SetPresetName(preset, await s.RunAsync(d => d.GetEqNameAsync(preset)) ?? L.T($"预设 {preset}", $"Preset {preset}"));
        }
    }

    /// <summary>读当前槽位的 5 段增益、频点和带宽。</summary>
    public async Task LoadActiveSlotAsync()
    {
        int preset = State.ActivePreset;
        if (preset is < 1 or > 3) return;
        var gains = await s.RunAsync(d => d.GetEqGainsAsync(preset));
        for (int b = 0; b < 5; b++)
        {
            int band = b + 1;
            var fb = await s.RunAsync(d => d.GetEqBandAsync(preset, band));
            State.SetBand(b, new BandState(gains!.Active[b], fb!.CenterHz, fb.Bandwidth));
        }
    }

    // ---------------- 切换 / 调整 ----------------

    public async Task SelectPresetAsync(int preset)
    {
        if (!State.Connected || preset == State.ActivePreset) return;
        try
        {
            await s.RunAsync(d => d.SetActiveEqAsync(preset));
            State.ActivePreset = preset;
            await Task.Delay(500); // 基站切换大约需要半秒才稳定
            await s.LoadingAsync(LoadActiveSlotAsync);
            State.Message = L.T($"已切换到 {State.ActivePresetName}", $"Switched to {State.ActivePresetName}");
        }
        catch (Exception ex) { s.ShowError(ex); }
        s.RaiseSummary();
    }

    public void SetBandGain(int band, int gain)
    {
        if (band is < 1 or > 5) return;
        gain = Math.Clamp(gain, A50ProtocolLimits.MinDb, A50ProtocolLimits.MaxDb);
        var old = State.Bands[band - 1];
        if (old.Gain == gain) return;
        State.SetBand(band - 1, old with { Gain = gain });
        OnGainsChanged();
    }

    public void ResetGains()
    {
        bool changed = false;
        for (int b = 0; b < 5; b++)
        {
            if (State.Bands[b].Gain == 0) continue;
            State.SetBand(b, State.Bands[b] with { Gain = 0 });
            changed = true;
        }
        if (changed) OnGainsChanged();
    }

    private void OnGainsChanged()
    {
        if (s.Loading) return;
        int preset = State.ActivePreset;
        if (State.Audition is { } a && a.Slot == preset && !a.Changed) { a.Changed = true; State.Touch(); }
        var gains = State.Gains();
        s.Send("eq", d => d.SetEqGainsAsync(preset, gains));
    }

    // ---------------- 预设库 / 试听 ----------------

    /// <summary>当前槽位的曲线（增益 + 频点 + 带宽），用来存进库。</summary>
    public EqCurve CurrentCurve()
    {
        if (!State.Connected || !State.HeadsetOnline || State.ActivePreset is < 1 or > 3 || State.Bands.Any(b => b.Hz <= 0))
            throw new A50Exception(L.T("耳机未开机，读不到当前曲线", "Headset is off; the current curve cannot be read"));
        return new EqCurve(
            [.. State.Bands.Select(b => b.Gain)],
            [.. State.Bands.Select(b => b.Hz)],
            [.. State.Bands.Select(b => b.Bw)]);
    }

    public LibraryPreset SaveCurrentToLibrary(string name) => Library.Add(name, CurrentCurve());

    /// <summary>把库里的一条套用到当前槽位试听：增益、5 段频点和带宽、名称。</summary>
    public async Task ApplyLibraryAsync(string id)
    {
        var p = Library.Get(id);
        int preset = State.ActivePreset;
        if (!State.Connected || !State.HeadsetOnline || preset is < 1 or > 3)
            throw new A50Exception(L.T("耳机未开机：开机或放回底座后再套用", "Headset is off: turn it on or dock it, then apply"));
        s.CancelPending("eq");
        // 连续试听多条时，只记最早那次套用前的样子
        var keep = State.Audition is { } a && a.Slot == preset ? a : null;
        var original = keep is null ? CurrentCurve() : null;
        // 名字也要在写入之前记下（2.x 在写完才记，撤销时名字恢复不回去）
        var originalName = State.PresetNames[preset - 1];
        try
        {
            await s.LoadingAsync(async () =>
            {
                State.Message = L.T($"正在套用 {p.Name}…", $"Applying {p.Name}…");
                await WriteSlotAsync(preset, p.Curve, p.Name);
                State.Audition = keep is not null
                    ? keep with { LibraryId = p.Id, LibraryName = p.Name, UserPreset = !p.BuiltIn, Changed = false }
                    : new AuditionState(preset, original!, originalName, State.Dirty, p.Id, p.Name, !p.BuiltIn);
                State.Dirty = true;
                State.Message = L.T($"正在试听 {p.Name}，不满意可以撤销", $"Trying {p.Name}; you can undo if you don't like it");
            });
        }
        catch (Exception ex) { s.ShowError(ex); throw; }
        finally { s.RaiseSummary(); }
    }

    /// <summary>撤销试听：把槽位写回套用前的样子。</summary>
    public async Task UndoAuditionAsync()
    {
        if (State.Audition is not { } a) return;
        if (!State.Connected || !State.HeadsetOnline) throw new A50Exception(L.T("耳机未开机，没法写回", "Headset is off; cannot write back"));
        s.CancelPending("eq");
        try
        {
            await s.LoadingAsync(async () =>
            {
                await WriteSlotAsync(a.Slot, a.Original, a.OriginalName, reload: a.Slot == State.ActivePreset);
                State.Audition = null;
                State.Dirty = a.WasDirty || a.OtherChanged;
                State.Message = L.T($"已撤销，EQ {a.Slot} 恢复成 {a.OriginalName}", $"Undone; EQ {a.Slot} is {a.OriginalName} again");
            });
        }
        catch (Exception ex) { s.ShowError(ex); throw; }
        finally { s.RaiseSummary(); }
    }

    /// <summary>结束试听，留在槽位里（还没保存到耳机）。</summary>
    public void KeepAudition()
    {
        if (State.Audition is null) return;
        State.Audition = null;
        State.Message = L.T("已留在槽位里，点“保存到耳机”永久生效", "Kept in the slot; click \"Save to headset\" to make it permanent");
    }

    /// <summary>试听时调过的曲线存回库里那一条（只限自己的预设）。</summary>
    public void SaveAuditionToLibrary()
    {
        if (State.Audition is not { UserPreset: true } a) throw new A50Exception(L.T("内置预设不能修改，可以“存进库”另存一条", "Built-in presets cannot be changed; use \"Save to library\" to keep a copy"));
        if (a.Slot != State.ActivePreset) throw new A50Exception(L.T($"先切回 EQ {a.Slot}", $"Switch back to EQ {a.Slot} first"));
        Library.Update(a.LibraryId, CurrentCurve());
        a.Changed = false;
        State.Touch();
        State.Message = L.T($"已存回预设库：{a.LibraryName}", $"Saved to the library: {a.LibraryName}");
    }

    /// <summary>新建一条平直的空白预设，并马上套到当前槽位试听。</summary>
    public async Task<LibraryPreset> NewBlankAsync()
    {
        var p = Library.Add(Library.NextName(L.T("自定义", "Custom")), EqLibrary.Flat);
        try { await ApplyLibraryAsync(p.Id); }
        catch { Library.Delete(p.Id); throw; }
        return p;
    }

    /// <summary>整条曲线写进一个槽位：增益、5 段频点带宽、名称；默认再读回设备里的实际值。</summary>
    private async Task WriteSlotAsync(int preset, EqCurve c, string rawName, bool reload = true)
    {
        await s.RunAsync(d => d.SetEqGainsAsync(preset, c.Gains));
        for (int b = 1; b <= 5; b++)
        {
            int band = b;
            await s.RunAsync(d => d.SetEqBandAsync(preset, band, c.Hz[band - 1], c.Bw[band - 1]));
        }
        var name = DeviceName(rawName);
        await s.RunAsync(d => d.SetEqNameAsync(preset, name));
        State.SetPresetName(preset, name);
        if (reload) await LoadActiveSlotAsync();
    }

    /// <summary>耳机里的名称最多 20 个字节（UTF-8），按字符截断。</summary>
    internal static string DeviceName(string name)
    {
        name = name.Trim();
        while (System.Text.Encoding.UTF8.GetByteCount(name) > A50Protocol.MaxNameBytes) name = name[..^1];
        return name.Length == 0 ? "EQ" : name;
    }
}
