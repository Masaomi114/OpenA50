using System.Collections.Concurrent;
using OpenA50.Core;

namespace OpenA50.Tests;

/// <summary>假的 HID 通道：记下发出去的报文，按预先排好的顺序回应。</summary>
internal sealed class FakeTransport : IHidTransport
{
    public readonly List<byte[]> Sent = [];
    private readonly ConcurrentQueue<byte[]> _replies = new();

    public FakeTransport Reply(byte status, params byte[] data)
    {
        var r = new byte[64];
        r[0] = 0x02; r[1] = status; r[2] = (byte)data.Length;
        data.CopyTo(r, 3);
        _replies.Enqueue(r);
        return this;
    }

    /// <summary>长度字段报错的回应（HeadsetControl 说这个固件偶尔会这样）。</summary>
    public FakeTransport ReplyWrongLength(byte status, byte declared, params byte[] data)
    {
        Reply(status, data);
        _replies.Reverse().First()[2] = declared;
        return this;
    }

    public void Flush() { }
    public Task WriteAsync(byte[] report, CancellationToken ct) { Sent.Add(report); return Task.CompletedTask; }

    public async Task<byte[]> ReadAsync(CancellationToken ct)
    {
        if (_replies.TryDequeue(out var r)) return r;
        await Task.Delay(Timeout.Infinite, ct);
        throw new OperationCanceledException();
    }

    public void Dispose() { }
}

public class DeviceTests
{
    private static (A50Device dev, FakeTransport t) Make()
    {
        var t = new FakeTransport();
        return (new A50Device(t, TimeSpan.FromMilliseconds(300)), t);
    }

    [Fact]
    public async Task SetEqBand_SendsHeadsetControlLayout()
    {
        var (dev, t) = Make();
        t.Reply(0x02, 0x6F, 3, 2, 0);
        await dev.SetEqBandAsync(3, 2, 155, 11633);
        Assert.Equal(new byte[] { 0x02, 0x6F, 0x06, 3, 2, 0x71, 0x2D, 155, 0 }, t.Sent[0][..9]);
    }

    [Fact]
    public async Task SetEqBand_ShelvesAlwaysSendZeroBandwidth()
    {
        var (dev, t) = Make();
        t.Reply(0x00);
        await dev.SetEqBandAsync(1, 5, 9960, 4096);
        Assert.Equal(new byte[] { 1, 5, 0, 0, 0xE8, 0x26 }, t.Sent[0][3..9]);
    }

    [Fact]
    public async Task SetEqBand_AcceptsAckWithoutPayload()
    {
        var (dev, t) = Make();
        t.Reply(0x00);
        await dev.SetEqBandAsync(1, 3, 1245, 1925); // 不超时就算通过
    }

    [Fact]
    public async Task SetEqBand_OutOfRangeErrorIsThrown()
    {
        var (dev, t) = Make();
        var name = "HID_ERROR_FC_NOT_VALID"u8.ToArray();
        var data = new byte[4 + name.Length + 1];
        name.CopyTo(data, 4);
        t.Reply(0x01, data);
        var ex = await Assert.ThrowsAsync<A50Exception>(() => dev.SetEqBandAsync(1, 3, 1245, 1925));
        Assert.Equal("HID_ERROR_FC_NOT_VALID", ex.Code);
    }

    [Fact]
    public async Task EchoedReplyIsAcceptedEvenWithWrongLengthField()
    {
        var (dev, t) = Make();
        t.ReplyWrongLength(0x02, 1, 0x69, 2, 12, 12, 12, 17, 19, 12, 12, 12, 17, 19);
        var g = await dev.GetEqGainsAsync(2);
        Assert.Equal([0, 0, 0, 5, 7], g.Active);
    }

    [Fact]
    public async Task StrayReportsAreSkipped()
    {
        var (dev, t) = Make();
        t.Reply(0x02, 0x6E, 1, (byte)'X', 0)   // 别的槽位的名字（迟到的回应）
         .Reply(0x02, 0x6E, 2, (byte)'S', (byte)'T', 0);
        Assert.Equal("ST", await dev.GetEqNameAsync(2));
    }

    [Fact]
    public async Task NoReplyTimesOut()
    {
        var (dev, _) = Make();
        await Assert.ThrowsAsync<TimeoutException>(() => dev.GetBatteryAsync());
    }

    [Fact]
    public async Task SetSlider_ChecksSliderIndex()
    {
        var (dev, t) = Make();
        t.Reply(0x02, 0x62, 5, 0).Reply(0x02, 0x62, 4, 80);
        await dev.SetSliderAsync(Slider.Mic, 80);
        Assert.Equal(new byte[] { 0x02, 0x62, 0x02, 4, 80 }, t.Sent[0][..5]);
    }

    [Fact]
    public async Task Battery_ParsesChargingBit()
    {
        var (dev, t) = Make();
        t.Reply(0x02, 0x80 | 83);
        Assert.Equal(new BatteryStatus(true, 83), await dev.GetBatteryAsync());
    }

    [Fact]
    public async Task HeadsetMemoryRead_CarriesTimeoutByte()
    {
        var (dev, t) = Make();
        t.Reply(0x02, Enumerable.Range(1, 15).Select(i => (byte)i).ToArray());
        var d = await dev.ReadHeadsetMemoryAsync(0x200015DC, 15);
        Assert.Equal(15, d.Length);
        Assert.Equal(new byte[] { 0x02, 0x8A, 0x06, 0x0A, 15, 0xDC, 0x15, 0x00, 0x20 }, t.Sent[0][..9]);
    }

    [Fact]
    public async Task PriorityGate_ServesUserBeforeBackground()
    {
        var gate = new PriorityGate();
        var first = await gate.EnterAsync(Priority.Sample);
        var order = new List<string>();
        var bg = gate.EnterAsync(Priority.Background).ContinueWith(t => { order.Add("bg"); t.Result.Dispose(); });
        var user = gate.EnterAsync(Priority.User).ContinueWith(t => { order.Add("user"); t.Result.Dispose(); });
        Assert.True(gate.HasWaitingAbove(Priority.Background));
        first.Dispose();
        await Task.WhenAll(bg, user);
        Assert.Equal(["user", "bg"], order);
    }
}
