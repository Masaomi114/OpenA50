using OpenA50.Core;

namespace OpenA50.Tests;

/// <summary>报文格式：重构前后必须一致（这些字节就是发给基站的东西）。</summary>
public class ProtocolTests
{
    private static byte[] Reply(byte status, params byte[] data)
    {
        var r = new byte[64];
        r[0] = 0x02; r[1] = status; r[2] = (byte)data.Length;
        data.CopyTo(r, 3);
        return r;
    }

    [Fact]
    public void BuildRequest_PadsTo64AndWritesLength()
    {
        var r = A50Protocol.BuildRequest(Cmd.SetEqFreqBw, [3, 2, 0x00, 0x20, 0x9B, 0x00]);
        Assert.Equal(64, r.Length);
        Assert.Equal(new byte[] { 0x02, 0x6F, 0x06, 3, 2, 0x00, 0x20, 0x9B, 0x00 }, r[..9]);
        Assert.All(r[9..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void BuildRequest_NoPayloadLeavesLengthZero()
    {
        var r = A50Protocol.BuildRequest(Cmd.GetBattery, []);
        Assert.Equal(new byte[] { 0x02, 0x7C, 0x00 }, r[..3]);
    }

    [Fact]
    public void ParseResponse_StatusOkReturnsData()
        => Assert.Equal(new byte[] { 0x7C, 0x55 }, A50Protocol.ParseResponse(Reply(0x02, 0x7C, 0x55)));

    [Fact]
    public void ParseResponse_AcceptedReturnsEmpty()
        => Assert.Empty(A50Protocol.ParseResponse(Reply(0x00))!);

    [Fact]
    public void ParseResponse_WrongReportIdIsIgnored()
    {
        var r = Reply(0x02, 1);
        r[0] = 0x01;
        Assert.Null(A50Protocol.ParseResponse(r));
    }

    [Fact]
    public void ParseResponse_NoSlaveIsHeadsetOffline()
    {
        var name = "HID_ERROR_SLAVE_NO_SLAVE"u8.ToArray();
        var data = new byte[4 + name.Length + 1];
        name.CopyTo(data, 4);
        Assert.Throws<HeadsetOfflineException>(() => A50Protocol.ParseResponse(Reply(0x01, data)));
    }

    [Fact]
    public void ParseResponse_OtherErrorCarriesCode()
    {
        var name = "HID_ERROR_FC_NOT_VALID"u8.ToArray();
        var data = new byte[4 + name.Length + 1];
        name.CopyTo(data, 4);
        var ex = Assert.Throws<A50Exception>(() => A50Protocol.ParseResponse(Reply(0x01, data)));
        Assert.Equal("HID_ERROR_FC_NOT_VALID", ex.Code);
    }
}
