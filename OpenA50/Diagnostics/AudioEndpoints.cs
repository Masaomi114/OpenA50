using System.Runtime.InteropServices;

namespace OpenA50.Diagnostics;

/// <summary>Windows 里 A50 声卡的状态（系统层排查用）。</summary>
public sealed record AudioState(
    bool GamePresent,      // 找到了 "Astro A50 Game" 播放设备（任何状态）
    bool GameActive,       // 它处于启用、已插入状态
    string GameState,      // active / disabled / unplugged / notpresent / missing
    bool GameIsDefault,    // 是默认播放设备
    string DefaultName);   // 当前默认播放设备名字

/// <summary>用 Core Audio（MMDevice API）查询播放设备。只读，不改任何系统设置。</summary>
public static class AudioEndpoints
{
    public static AudioState Query()
    {
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        try
        {
            string defaultId = "", defaultName = "";
            if (en.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var def) == 0 && def is not null)
            {
                try { def.GetId(out defaultId); defaultName = FriendlyName(def); }
                finally { Marshal.ReleaseComObject(def); }
            }

            if (en.EnumAudioEndpoints(EDataFlow.Render, DEVICE_STATEMASK_ALL, out var col) != 0 || col is null)
                return new AudioState(false, false, "missing", false, defaultName);
            bool present = false, active = false, isDefault = false;
            string state = "missing";
            try
            {
                col.GetCount(out uint n);
                for (uint i = 0; i < n; i++)
                {
                    col.Item(i, out var dev);
                    try
                    {
                        var name = FriendlyName(dev);
                        if (!name.Contains("A50 Game", StringComparison.OrdinalIgnoreCase)) continue;
                        dev.GetState(out uint st);
                        dev.GetId(out var id);
                        // 可能存在多个同名（历史残留），以最好的那个为准
                        bool a = st == DEVICE_STATE_ACTIVE;
                        if (!present || a)
                        {
                            state = st switch { 1 => "active", 2 => "disabled", 4 => "notpresent", 8 => "unplugged", _ => $"state{st}" };
                        }
                        present = true;
                        active |= a;
                        isDefault |= id == defaultId;
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(col); } // 循环里出错也要释放集合
            return new AudioState(present, active, state, isDefault, defaultName);
        }
        finally { Marshal.ReleaseComObject(en); }
    }

    private static string FriendlyName(IMMDevice dev)
    {
        if (dev.OpenPropertyStore(STGM_READ, out var ps) != 0 || ps is null) return "";
        try
        {
            var key = PKEY_Device_FriendlyName;
            if (ps.GetValue(ref key, out var pv) != 0) return "";
            try { return pv.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(pv.p) ?? "" : ""; }
            finally { PropVariantClear(ref pv); }
        }
        finally { Marshal.ReleaseComObject(ps); }
    }

    // ---------------- COM 声明 ----------------

    private const uint DEVICE_STATE_ACTIVE = 1;
    private const uint DEVICE_STATEMASK_ALL = 0xF;
    private const uint STGM_READ = 0;
    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14,
    };

    private enum EDataFlow { Render = 0, Capture = 1 }
    private enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pv);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, uint mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }
}
