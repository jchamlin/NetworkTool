using System.Runtime.InteropServices;

namespace NetworkTool;

sealed partial class WindowsStore
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShellFileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll")]
    static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out nint pidl);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern nuint SHGetFileInfo(nint pidl, uint attributes, out ShellFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(nint icon);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Locate_DevNode(out uint devInst, string device, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_DevNode_Registry_Property(uint devInst, uint property, out uint type,
        System.Text.StringBuilder buffer, ref uint bytes, uint flags);

    static string DeviceManufacturer(uint device)
    {
        // Read the resolved manufacturer from the same Plug and Play device
        // used for enable/disable, avoiding an enumeration of Win32_NetworkAdapter.
        const uint CM_DRP_MFG = 0x0C;
        var value = new System.Text.StringBuilder(512);
        uint bytes = (uint)value.Capacity * sizeof(char);
        return CM_Get_DevNode_Registry_Property(device, CM_DRP_MFG, out _, value, ref bytes, 0) == 0
            ? value.ToString() : "";
    }

    // Use the shell item's ID list: VPN and physical connections can have the
    // same shell path. Keep only managed pixels across the worker/UI boundary.
    static byte[]? ConnectionIcon(object item)
    {
        const uint Pidl = 8, IconFlag = 0x100, Small = 1, Overlays = 0x20;
        if (SHGetIDListFromObject(item, out var pidl) < 0 || pidl == 0) return null;
        try
        {
            if (SHGetFileInfo(pidl, 0, out var info, (uint)Marshal.SizeOf<ShellFileInfo>(),
                Pidl | IconFlag | Small | Overlays) == 0 || info.Icon == 0) return null;
            try
            {
                using var icon = Icon.FromHandle(info.Icon);
                using var bitmap = icon.ToBitmap();
                using var bytes = new MemoryStream();
                bitmap.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
                return bytes.ToArray();
            }
            finally { DestroyIcon(info.Icon); }
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }
}
