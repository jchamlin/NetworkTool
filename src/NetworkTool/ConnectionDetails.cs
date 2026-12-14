using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetworkTool;

sealed partial class WindowsStore
{
    internal static string LinkSpeed(long rx, long tx)
    {
        if (rx <= 0 || tx <= 0) return "";
        if (rx % 1_000_000_000 == 0 && tx % 1_000_000_000 == 0)
            return $"{rx / 1_000_000_000}/{tx / 1_000_000_000} Gbps";
        return $"{rx / 1e6:0.###}/{tx / 1e6:0.###} Mbps";
    }

    internal static string LeaseTime(object? value) => value is int seconds && seconds is not (0 or -1)
        ? DateTimeOffset.FromUnixTimeSeconds(unchecked((uint)seconds)).LocalDateTime.ToString("G") : "";

    static void ReadConnectionDetails(Inventory data, NetworkInterface[] interfaces, List<string> suffixes, HashSet<string> autoDoh)
    {
        var host = IPGlobalProperties.GetIPGlobalProperties();
        var native = new Dictionary<Guid, AdapterInfo>();
        try { ReadAdapterInfo(native); }
        catch (Exception e) { data.Warnings.Add("IP Helper: " + e.Message); }
        foreach (var x in data.Sorted(Kind.Connection).Where(x => x.Connected))
        {
            var ni = interfaces.FirstOrDefault(n => Guid.TryParse(n.Id, out var id) && id == x.Key.Id);
            var rows = x.Connection;
            rows.Clear();
            x.AdditionalFields.Clear();
            x.WifiSignal = null;
            if (ni?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            {
                x.Type = "Wi-Fi";
                try { WifiDetails.Read(x); }
                catch (Exception error) { data.Warnings.Add(x.Name + " Wi-Fi: " + error.Message); }
            }
            void Add(string label, string value)
            {
                if (!string.IsNullOrWhiteSpace(value)) rows.Add((label, value));
            }
            try
            {
                if (ni != null)
                {
                    if (x.Hardware == "") x.Hardware = ni.Description;
                    if (x.Mac == "") x.Mac = Mac(ni.GetPhysicalAddress().GetAddressBytes());
                    var ip = ni.GetIPProperties();
                    var v4 = ni.Supports(NetworkInterfaceComponent.IPv4) ? ip.GetIPv4Properties() : null;
                    var dns = ReadResolvers(x.Key.Id);
                    if (v4 != null) Add("IP assignment", v4.IsDhcpEnabled ? "Automatic (DHCP)" : x.Vpn ? "VPN" : "Manual");
                    Add("DNS server assignment", !dns.Known ? "Unknown" : dns.Servers.Count > 0 ? "Manual" :
                        v4?.IsDhcpEnabled == true ? "Automatic (DHCP)" : "Automatic");
                    if (x.DuplexRate != "") Add("Link speed (receive/transmit)", x.DuplexRate);
                    else Add("Link speed", x.Rate);
                    foreach (var a in ip.UnicastAddresses)
                    {
                        bool ipv4 = a.Address.AddressFamily == AddressFamily.InterNetwork;
                        string label = ipv4 ? "IPv4 address" : a.Address.IsIPv6LinkLocal ? "Link-local IPv6 address" :
                            a.SuffixOrigin == SuffixOrigin.Random || a.IsTransient ? "Temporary IPv6 address" : "IPv6 address";
                        Add(label, $"{a.Address}/{a.PrefixLength} ({a.DuplicateAddressDetectionState})");
                        if (ipv4) Add("Subnet mask", a.IPv4Mask.ToString());
                    }
                    static string Family(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
                    foreach (var g in ip.GatewayAddresses) Add(Family(g.Address) + " default gateway", g.Address.ToString());
                    foreach (var server in ip.DnsAddresses)
                        Add(Family(server) + " DNS server", $"{server} ({dns.Describe(server, autoDoh)})");
                    Add("Primary DNS suffix", host.DomainName);
                    Add("Connection-specific DNS suffix", ip.DnsSuffix);
                    foreach (string suffix in suffixes) Add("DNS suffix search list", suffix);
                    rows = x.AdditionalFields;
                    Add("Host name", host.HostName);
                    Add("Node type", host.DhcpScopeName.Length == 0 ? host.NodeType.ToString() : $"{host.NodeType} ({host.DhcpScopeName})");
                    Add("WINS proxy enabled", host.IsWinsProxy ? "Yes" : "No");
                    foreach (var server in ip.WinsServersAddresses) Add("WINS server", server.ToString());
                    foreach (var server in ip.DhcpServerAddresses) Add("DHCP Server", server.ToString());
                    if (native.TryGetValue(x.Key.Id, out var info))
                    {
                        foreach (var name in info.Suffixes) Add("Interface DNS search list", name);
                        if (v4 != null) Add("NetBIOS over TCP/IP", info.Netbios ? "Enabled" : "Disabled");
                        if (info.Iaid != 0) Add("DHCPv6 IAID", info.Iaid.ToString());
                        Add("DHCPv6 client DUID", info.Duid);
                    }
                    if (v4 != null)
                    {
                        Add("IPv4 interface index", v4.Index.ToString());
                        Add("IPv4 MTU", v4.Mtu.ToString());
                        Add("IP routing enabled", v4.IsForwardingEnabled ? "Yes" : "No");
                        Add("DHCP enabled", v4.IsDhcpEnabled ? "Yes" : "No");
                        Add("Autoconfiguration enabled", v4.IsAutomaticPrivateAddressingEnabled ? "Yes" : "No");
                        if (v4.IsDhcpEnabled)
                        {
                            using var key = Open(Tcp + @"\" + x.Key.GuidText);
                            if (ip.UnicastAddresses.Any(a => a.Address.ToString() == Value(key, "DhcpIPAddress")))
                            {
                                Add("Current lease start", LeaseTime(key?.GetValue("LeaseObtainedTime")));
                                Add("Lease expires", LeaseTime(key?.GetValue("LeaseTerminatesTime")));
                            }
                        }
                    }
                    if (ni.Supports(NetworkInterfaceComponent.IPv6))
                    {
                        var v6 = ip.GetIPv6Properties();
                        Add("IPv6 interface index", v6.Index.ToString());
                        Add("IPv6 MTU", v6.Mtu.ToString());
                    }
                }
            }
            catch (Exception error) { data.Warnings.Add(x.Name + " connection: " + error.Message); }
        }
    }
}
