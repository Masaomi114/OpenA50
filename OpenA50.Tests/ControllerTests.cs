using OpenA50.Core;
using OpenA50.Model;

namespace OpenA50.Tests;

/// <summary>设置和 EQ / 试听的业务逻辑，跑在模拟基站上。</summary>
public class ControllerTests : IDisposable
{
    private readonly FakeBase _base = new();
    private readonly DeviceService _svc;
    private readonly AppState _state = new();
    private readonly DeviceSession _s;
    private readonly SettingsController _settings;
    private readonly EqController _eq;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "opena50-tests-" + Guid.NewGuid().ToString("N"));

    public ControllerTests()
    {
        _svc = new DeviceService(() => new A50Device(_base, TimeSpan.FromSeconds(1)));
        Assert.True(_svc.TryConnectNow());
        _s = new DeviceSession(_svc, _state);
        _settings = new SettingsController(_s);
        Directory.CreateDirectory(_dir);
        var lib = Path.Combine(_dir, "eq-library.json");
        File.WriteAllText(lib, "[]");
        _eq = new EqController(_s, new EqLibrary(lib));
        _state.Connected = true;
        _state.HeadsetOnline = true;
        _state.ActivePreset = 1;
    }

    public void Dispose()
    {
        _svc.Dispose();
        Directory.Delete(_dir, true);
    }

    private static async Task Settle() => await Task.Delay(400); // 等去抖（180 ms）发出去

    [Fact]
    public async Task Load_ReadsEverythingWithoutSendingBack()
    {
        await _s.LoadingAsync(async () =>
        {
            await _eq.LoadNamesAsync();
            await _eq.LoadActiveSlotAsync();
            await _settings.LoadAsync();
        });
        await Settle();
        Assert.Equal(["ASTRO", "PRO", "STUDIO"], _state.PresetNames);
        Assert.Equal(new BandState(6, 90, 0), _state.Bands[0]);
        Assert.Equal(100, _state.MicLevel);
        Assert.Equal(128, _state.Balance);
        Assert.False(_state.Dirty);
        Assert.DoesNotContain((byte)0x62, _base.Commands);
        Assert.DoesNotContain((byte)0x63, _base.Commands);
    }

    [Fact]
    public async Task SliderDrag_SendsOnlyLastValue()
    {
        for (int v = 50; v <= 70; v += 5) _settings.SetMicLevel(v);
        await Settle();
        Assert.Equal(70, _base.Sliders[4]);
        Assert.Single(_base.Commands, c => c == 0x62);
        Assert.True(_state.Dirty);
    }

    [Fact]
    public async Task Save_WritesFlashAndClearsDirty()
    {
        _settings.SetBalance(200);
        await Settle();
        await _settings.SaveAsync();
        Assert.Equal(1, _base.Saves);
        Assert.False(_state.Dirty);
        Assert.Equal(200, _base.DefaultBalance);
    }

    [Fact]
    public async Task SetGain_ClampsAndSendsWholeSlot()
    {
        await _s.LoadingAsync(_eq.LoadActiveSlotAsync);
        _eq.SetBandGain(2, -20);
        await Settle();
        Assert.Equal([6, -7, 0, 7, 7], _base.Gains[0]);
    }

    [Fact]
    public async Task Audition_ApplyThenUndoRestoresTheSlot()
    {
        await _s.LoadingAsync(async () => { await _eq.LoadNamesAsync(); await _eq.LoadActiveSlotAsync(); });
        int[] gains = [.. _base.Gains[0]], hz = [.. _base.Hz[0]], bw = [.. _base.Bw[0]];

        var df = _eq.Library.Add("扩散场 DF", new EqCurve([-4, -7, -6, 7, 6], [136, 155, 1245, 4289, 9960], [0, 11633, 1925, 1229, 0]));
        await _eq.ApplyLibraryAsync(df.Id);
        Assert.Equal([136, 155, 1245, 4289, 9960], _base.Hz[0]);
        Assert.Equal([0, 11633, 1925, 1229, 0], _base.Bw[0]);
        Assert.Equal("扩散场 DF", _base.Names[0]);
        Assert.Equal(new BandState(-7, 155, 11633), _state.Bands[1]); // 读回了设备里的值
        Assert.NotNull(_state.Audition);
        Assert.True(_state.Dirty);

        await _eq.UndoAuditionAsync();
        Assert.Equal(gains, _base.Gains[0]);
        Assert.Equal(hz, _base.Hz[0]);
        Assert.Equal(bw, _base.Bw[0]);
        Assert.Equal("ASTRO", _base.Names[0]);
        Assert.Null(_state.Audition);
        Assert.False(_state.Dirty);
    }

    [Fact]
    public async Task Audition_UndoKeepsDirtyWhenOtherSettingsChanged()
    {
        await _s.LoadingAsync(_eq.LoadActiveSlotAsync);
        await _eq.ApplyLibraryAsync("builtin-studio");
        _settings.SetSideTone(30);
        await Settle();
        await _eq.UndoAuditionAsync();
        Assert.True(_state.Dirty); // 侧音改了还没保存
    }

    [Fact]
    public async Task NewBlank_CreatesFlatPresetAndAuditionsIt()
    {
        await _s.LoadingAsync(_eq.LoadActiveSlotAsync);
        var p = await _eq.NewBlankAsync();
        Assert.Equal("自定义 1", p.Name);
        Assert.Equal([0, 0, 0, 0, 0], _base.Gains[0]);
        Assert.Equal(p.Id, _state.Audition!.LibraryId);
    }

    [Fact]
    public void DeviceName_TruncatesTo20Utf8Bytes()
    {
        Assert.Equal("扩散场柔和曲", EqController.DeviceName("扩散场柔和曲线测试")); // 每个汉字 3 字节，6 个 = 18
        Assert.Equal("EQ", EqController.DeviceName("   "));
    }
}
