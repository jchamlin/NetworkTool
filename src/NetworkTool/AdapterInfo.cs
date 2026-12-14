using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NetworkTool;

sealed partial class WindowsStore
{
    // IP_ADAPTER_ADDRESSES_LH adds the effective NetBIOS flag, DHCPv6 identifiers
    // and interface suffix list missing from the managed IPInterfaceProperties.
    [StructLayout(LayoutKind.Sequential)]
    struct Addresses
    {
        public uint Length, Index;
        public nint Next, Name, Unicast, Anycast, Multicast, DnsServers, Suffix, Description, FriendlyName;
        public ulong PhysicalAddress;
        public uint PhysicalLength, Flags, Mtu, Type, Status, V6Index;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public uint[] ZoneIndices;
        public nint Prefix;
        public ulong Tx, Rx;
        public nint Wins, Gateway;
        public uint V4Metric, V6Metric;
        public ulong Luid;
        public SocketEndpoint DhcpV4;
        public uint Compartment;
        public Guid Network;
        public uint ConnectionType, TunnelType;
        public SocketEndpoint DhcpV6;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 130)] public byte[] Duid;
        public uint DuidLength, Iaid;
        public nint FirstDnsSuffix;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SocketEndpoint { public nint Address; public int Length; }

    [DllImport("iphlpapi.dll")]
    static extern int GetAdaptersAddresses(uint family, uint flags, nint reserved, nint buffer, ref uint size);

    record AdapterInfo(bool Netbios, uint Iaid, string Duid, List<string> Suffixes);

    static void ReadAdapterInfo(Dictionary<Guid, AdapterInfo> results)
    {
        uint size = 15 * 1024;
        for (int attempt = 0; ; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(checked((int)size));
            try
            {
                int error = GetAdaptersAddresses(0, 0, 0, buffer, ref size);
                if (error == 111 && attempt < 2) continue; // ERROR_BUFFER_OVERFLOW
                if (error == 232) return; // ERROR_NO_DATA
                if (error != 0) throw new Win32Exception(error);
                for (var p = buffer; p != 0;)
                {
                    if (Marshal.ReadInt32(p) < Marshal.SizeOf<Addresses>()) break;
                    var info = Marshal.PtrToStructure<Addresses>(p);
                    p = info.Next;
                    if (!Guid.TryParse(Marshal.PtrToStringAnsi(info.Name), out var id)) continue;
                    var suffixes = new List<string>();
                    for (var s = info.FirstDnsSuffix; s != 0; s = Marshal.ReadIntPtr(s))
                        if (Marshal.PtrToStringUni(s + IntPtr.Size) is { Length: > 0 } name) suffixes.Add(name);
                    string duid = info.DuidLength is > 0 and <= 130 ? BitConverter.ToString(info.Duid, 0, (int)info.DuidLength) : "";
                    results[id] = new((info.Flags & 0x40) != 0, info.Iaid, duid, suffixes);
                }
                return;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }
}
