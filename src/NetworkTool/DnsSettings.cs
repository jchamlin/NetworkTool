using System.Net;
using System.Runtime.InteropServices;

namespace NetworkTool;

// DNS_INTERFACE_SETTINGS3. Properties index into the corresponding static
// server list, not the ordered list of active servers returned by IP Helper.
sealed partial class WindowsStore
{
    [StructLayout(LayoutKind.Sequential)]
    struct DnsSettings
    {
        public uint Version;
        public ulong Flags;
        public nint Domain, NameServer, SearchList;
        public uint Register, RegisterName, Llmnr, QueryName;
        public nint ProfileNameServer;
        public uint DisableUnconstrained;
        public nint SupplementalSearchList;
        public uint Count;
        public nint Properties;
        public uint ProfileCount;
        public nint ProfileProperties;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ServerProperty
    {
        public uint Version, Index, Type;
        public nint Settings;
    }

    [DllImport("iphlpapi.dll")]
    static extern uint GetInterfaceDnsSettings(Guid id, ref DnsSettings settings);
    [DllImport("iphlpapi.dll")]
    static extern void FreeInterfaceDnsSettings(ref DnsSettings settings);

    sealed class ResolverSettings
    {
        public bool Known;
        public Dictionary<IPAddress, string> Servers = new();

        public void Add(nint names, uint count, nint properties)
        {
            var addresses = (Marshal.PtrToStringUni(names) ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
            foreach (var name in addresses)
                if (IPAddress.TryParse(name, out var ip)) Servers[ip] = "Unencrypted";
            for (int i = 0; properties != 0 && i < count; i++)
            {
                var p = Marshal.PtrToStructure<ServerProperty>(properties + i * Marshal.SizeOf<ServerProperty>());
                if (p.Index >= addresses.Length || p.Settings == 0 || !IPAddress.TryParse(addresses[p.Index], out var ip)) continue;
                if (p.Type == 1)
                {
                    // DNS_DOH_SERVER_SETTINGS contains a template pointer and 64-bit flags.
                    long flags = Marshal.ReadInt64(p.Settings, IntPtr.Size);
                    Servers[ip] = (flags & 3) == 0 ? "Unencrypted" :
                        (flags & 4) != 0 ? "DNS over HTTPS, fallback allowed" : "DNS over HTTPS";
                }
                else Servers[ip] = p.Type == 2 ? "DNS over TLS configured" : "Encryption unknown";
            }
        }

        public string Describe(IPAddress address, HashSet<string> autoDoh)
        {
            if (Servers.TryGetValue(address, out string? mode)) return mode;
            if (autoDoh.Contains(address.ToString())) return "DNS over HTTPS auto-upgrade";
            return Known ? "Unencrypted" : "Encryption unknown";
        }
    }

    static ResolverSettings ReadResolvers(Guid id)
    {
        var result = new ResolverSettings();
        var settings = new DnsSettings { Version = 3 };
        if (GetInterfaceDnsSettings(id, ref settings) != 0) return result;
        try
        {
            result.Add(settings.NameServer, settings.Count, settings.Properties);
            result.Add(settings.ProfileNameServer, settings.ProfileCount, settings.ProfileProperties);
            result.Known = true;
        }
        finally { FreeInterfaceDnsSettings(ref settings); }
        return result;
    }
}
