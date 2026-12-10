using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace OpenA50.Core;

/// <summary>
/// 直接用 Win32 HID 句柄和基站的厂商接口（Usage Page 0xFF32，报文 ID 2，64 字节）通信。
/// 不依赖 UWP / 商店运行时，打开只要几毫秒。
/// </summary>
/// <summary>和基站之间收发 64 字节报文的通道（真机是 <see cref="HidChannel"/>，测试里换成假的）。</summary>
internal interface IHidTransport : IDisposable
{
    /// <summary>丢弃驱动里还没读走的旧输入报文。</summary>
    void Flush();
    Task WriteAsync(byte[] report, CancellationToken ct);
    Task<byte[]> ReadAsync(CancellationToken ct);
}

internal sealed class HidChannel : IHidTransport
{
    public const int ReportLength = 64;

    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;

    private HidChannel(string path, SafeFileHandle handle)
    {
        DevicePath = path;
        _handle = handle;
        _stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
    }

    public string DevicePath { get; }

    /// <summary>找到当前插着的设备接口路径；没有则返回 null。</summary>
    public static string? FindDevicePath(ushort vendorId, ushort productId, ushort usagePage)
    {
        // HID 接口类 GUID。注册表里列出的是曾经出现过的接口，要逐个尝试打开确认在线。
        const string hidClass = @"SYSTEM\CurrentControlSet\Control\DeviceClasses\{4d1e55b2-f16f-11cf-88cb-001111000030}";
        using var key = Registry.LocalMachine.OpenSubKey(hidClass);
        if (key is null) return null;

        var needle = $"vid_{vendorId:x4}&pid_{productId:x4}";
        foreach (var name in key.GetSubKeyNames())
        {
            if (!name.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
            // 子键形如 "##?#HID#VID_...#{guid}"，换成 "\\?\HID#VID_...#{guid}"
            var path = @"\\?\" + name[4..];
            using var probe = Native.CreateFile(path, 0, Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE,
                0, Native.OPEN_EXISTING, 0, 0);
            if (probe.IsInvalid) continue; // 已拔掉的旧记录
            if (GetUsagePage(probe) == usagePage) return path;
        }
        return null;
    }

    public static HidChannel Open(string path)
    {
        var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE,
            Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, 0, Native.OPEN_EXISTING,
            Native.FILE_FLAG_OVERLAPPED, 0);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), L.T("无法打开设备", "Cannot open the device"));
        return new HidChannel(path, h);
    }

    /// <summary>丢弃驱动里还没读走的旧输入报文，避免读到上一次的回应。</summary>
    public void Flush() => Native.HidD_FlushQueue(_handle);

    public async Task WriteAsync(byte[] report, CancellationToken ct)
    {
        if (report.Length != ReportLength) throw new ArgumentException(L.T("报文长度必须是 64", "Reports must be 64 bytes"));
        await _stream.WriteAsync(report, ct).ConfigureAwait(false);
    }

    public async Task<byte[]> ReadAsync(CancellationToken ct)
    {
        var buf = new byte[ReportLength];
        int n = await _stream.ReadAsync(buf, ct).ConfigureAwait(false);
        if (n <= 0) throw new IOException(L.T("设备已断开", "The device was disconnected"));
        return buf;
    }

    public void Dispose()
    {
        try { _stream.Dispose(); } catch { /* 设备已拔出时可能抛错 */ }
        _handle.Dispose();
    }

    private static ushort GetUsagePage(SafeFileHandle h)
    {
        if (!Native.HidD_GetPreparsedData(h, out var pp)) return 0;
        try
        {
            var caps = new byte[64];
            return Native.HidP_GetCaps(pp, caps) == Native.HIDP_STATUS_SUCCESS
                ? BitConverter.ToUInt16(caps, 2)
                : (ushort)0;
        }
        finally { Native.HidD_FreePreparsedData(pp); }
    }

    private static class Native
    {
        public const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        public const int HIDP_STATUS_SUCCESS = 0x00110000;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint sa,
            uint creation, uint flags, nint template);

        [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out nint pp);
        [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(nint pp);
        [DllImport("hid.dll")] public static extern int HidP_GetCaps(nint pp, byte[] caps);
        [DllImport("hid.dll")] public static extern bool HidD_FlushQueue(SafeFileHandle h);
    }
}
