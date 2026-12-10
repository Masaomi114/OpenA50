using OpenA50.Diagnostics;

namespace OpenA50.Tests;

public class MiscTests
{
    [Fact]
    public void FindWritePointer_FindsPointerAfterBufTopPair()
    {
        var head = new byte[0x24];
        BitConverter.GetBytes(0x20012B50u).CopyTo(head, 0x10);
        BitConverter.GetBytes(0x20012D50u).CopyTo(head, 0x14);
        BitConverter.GetBytes(0x20012C00u).CopyTo(head, 0x18);
        Assert.Equal(0x18, RingLog.FindWritePointer(head, 0x20012B50, 0x20012D50));
        Assert.Equal(-1, RingLog.FindWritePointer(head, 0x20000000, 0x20000100));
    }

    [Theory]
    [InlineData(500, "1 秒")]
    [InlineData(12_000, "12 秒")]
    [InlineData(125_000, "2 分 5 秒")]
    [InlineData(3_900_000, "1 小时 5 分")]
    public void Dur_FormatsDurations(long ms, string text) => Assert.Equal(text, DiagnosticsService.Dur(ms));
}
