param(
    [switch]$Json
)

$code = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class AudioDeviceItem {
    public string FriendlyName;
    public string Id;
    public bool IsDefaultConsole;
    public bool IsDefaultCommunications;
}

public static class AudioEnumerator {
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject {}

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out uint pdwState);
    }

    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Explicit)] struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr ptr; }

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PROPVARIANT pvar);

    public static List<AudioDeviceItem> ListActive() {
        var list = new List<AudioDeviceItem>();
        var e = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

        string defConsole = "", defComm = "";
        IMMDevice d;
        if (e.GetDefaultAudioEndpoint(0, 0, out d) == 0 && d != null) { d.GetId(out defConsole); }
        if (e.GetDefaultAudioEndpoint(0, 2, out d) == 0 && d != null) { d.GetId(out defComm); }

        IMMDeviceCollection col;
        if (e.EnumAudioEndpoints(0, 1, out col) == 0 && col != null) {
            uint count; col.GetCount(out count);
            var pk = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            for (uint i = 0; i < count; i++) {
                IMMDevice dev;
                if (col.Item(i, out dev) != 0 || dev == null) continue;
                string id = ""; dev.GetId(out id);
                string name = "(unknown)";
                IPropertyStore store;
                if (dev.OpenPropertyStore(0, out store) == 0 && store != null) {
                    PROPVARIANT pv;
                    if (store.GetValue(ref pk, out pv) == 0) {
                        if (pv.vt == 31 && pv.ptr != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.ptr);
                        PropVariantClear(ref pv);
                    }
                }
                list.Add(new AudioDeviceItem {
                    FriendlyName = name,
                    Id = id,
                    IsDefaultConsole = string.Equals(id, defConsole, StringComparison.OrdinalIgnoreCase),
                    IsDefaultCommunications = string.Equals(id, defComm, StringComparison.OrdinalIgnoreCase)
                });
            }
        }
        return list;
    }
}
'@

Add-Type -TypeDefinition $code
$devices = [AudioEnumerator]::ListActive()

if ($Json) {
    $devices | ConvertTo-Json -Depth 3
} else {
    $devices | ForEach-Object {
        $mark = if ($_.IsDefaultConsole) { "* " } else { "  " }
        Write-Host ("{0}{1}" -f $mark, $_.FriendlyName)
    }
}
