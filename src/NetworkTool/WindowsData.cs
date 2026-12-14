using Microsoft.Win32;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace NetworkTool;

// Interface order follows the Windows SDK's netlistmgr.h dual COM interfaces.
[ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface INlm
{
    [return: MarshalAs(UnmanagedType.Interface)] INetworks GetNetworks(int filter);
    [return: MarshalAs(UnmanagedType.Interface)] INet GetNetwork(Guid id);
    [return: MarshalAs(UnmanagedType.Interface)] IConnections GetNetworkConnections();
}
[ComImport, Guid("DCB00003-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface INetworks
{
    void SkipEnum();
    [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out INet network, out uint fetched);
}
[ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface INet
{
    [return: MarshalAs(UnmanagedType.BStr)] string GetName();
    void SetName([MarshalAs(UnmanagedType.BStr)] string name);
    [return: MarshalAs(UnmanagedType.BStr)] string GetDescription();
    void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
    Guid GetNetworkId();
    void SkipDomain();
    void SkipConnections();
    void SkipTimes();
    void SkipInternet();
    [return: MarshalAs(UnmanagedType.VariantBool)] bool Connected();
    void SkipConnectivity();
    int GetCategory();
    void SetCategory(int category);
}
[ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface IConnections
{
    void SkipEnum();
    [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IConnection connection, out uint fetched);
}
[ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface IConnection
{
    [return: MarshalAs(UnmanagedType.Interface)] INet GetNetwork();
    void SkipInternet();
    void SkipConnected();
    void SkipConnectivity();
    void SkipId();
    Guid GetAdapterId();
}

sealed partial class WindowsStore : IStore
{
    const string NL = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList";
    const string Profiles = NL + @"\Profiles";
    const string Cards = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkCards";
    const string Sys = @"SYSTEM\CurrentControlSet\";
    const string Class = @"{4D36E972-E325-11CE-BFC1-08002BE10318}";
    const string Drivers = Sys + @"Control\Class\" + Class;
    const string Connections = Sys + @"Control\Network\" + Class;
    const string Tcp = Sys + @"Services\Tcpip\Parameters\Interfaces";
    internal static INlm Manager() => (INlm)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), true)!)!;
    static RegistryKey? Open(string path) => Registry.LocalMachine.OpenSubKey(path);
    static string Value(RegistryKey? r, string name) => r?.GetValue(name)?.ToString() ?? "";
    static string[] Sub(string path) { using var k = Open(path); return k?.GetSubKeyNames() ?? []; }
    static string Mac(byte[]? b) => b is { Length: > 0 } ? BitConverter.ToString(b) : "";
    internal static DateTime? Date(object? o)
    {
        if (o is not byte[] b || b.Length != 16) return null;
        int n(int i) => BitConverter.ToUInt16(b, i * 2);
        // NetworkList stores local wall time as SYSTEMTIME without a time zone.
        // Field 2 is the day of the week. Preserve the recorded date even across DST.
        try { return new DateTime(n(0), n(1), n(3), n(4), n(5), n(6), n(7), DateTimeKind.Unspecified); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
    static IEnumerable<string> SignaturePaths()
    {
        foreach (var type in new[] { "Managed", "Unmanaged" })
        {
            string path = NL + @"\Signatures\" + type;
            foreach (string name in Sub(path)) yield return path + @"\" + name;
        }
    }
    static Item Ensure(Inventory data, Kind kind, Guid id)
    {
        var key = new Key(kind, id);
        if (!data.Items.TryGetValue(key, out var x)) data.Items[key] = x = new Item(key, "");
        return x;
    }
    internal Action<string>? ReadStep { get; init; }
    public Inventory Read()
    {
        // F5 and explicit edits must refresh even state-independent commands
        // such as a VPN's default-connection setting.
        corrections.Clear();
        return ReadChanges();
    }

    public Inventory ReadChanges()
    {
        var data = new Inventory();
        foreach (var id in Sub(Profiles))
        {
            if (!Guid.TryParse(id, out var guid)) continue;
            using var k = Open(Profiles + @"\" + id);
            if (k == null) continue;
            var x = Ensure(data, Kind.Network, guid);
            x.Name = Value(k, "ProfileName"); if (x.Name == "") x.Name = id;
            x.Description = Value(k, "Description"); x.Category = (int)(k.GetValue("Category") ?? -1);
            x.Created = Date(k.GetValue("DateCreated")); x.Last = Date(k.GetValue("DateLastConnected"));
            x.Type = Value(k, "NameType") switch { "6" => "Ethernet", "71" => "Wi-Fi", "23" => "Point-to-point", var s => s };
            Capture(x, k, "Network profile");
        }
        foreach (string path in SignaturePaths())
        {
            using var k = Open(path);
            if (k == null || !Guid.TryParse(Value(k, "ProfileGuid"), out var id) || !data.Items.TryGetValue(new(Kind.Network, id), out var x)) continue;
            var sig = new Signature(path, Mac(k.GetValue("DefaultGatewayMac") as byte[]), Value(k, "DnsSuffix"), Value(k, "FirstNetwork"));
            x.Signatures.Add(sig);
            Capture(x, k, "Signature " + x.Signatures.Count + " · " + (path.Contains(@"\Unmanaged\") ? "Unmanaged" : "Managed"));
        }
        foreach (string n in Sub(Cards))
        {
            using var k = Open(Cards + @"\" + n);
            if (k == null || !Guid.TryParse(Value(k, "ServiceName"), out var id)) continue;
            var x = Ensure(data, Kind.Connection, id);
            x.Hardware = Value(k, "Description");
            Capture(x, k, "Network card " + n);
        }
        foreach (string n in Sub(Drivers).Where(n => int.TryParse(n, out _)))
        {
            using var k = Open(Drivers + @"\" + n);
            if (k == null || !Guid.TryParse(Value(k, "NetCfgInstanceId"), out var id)) continue;
            var x = Ensure(data, Kind.Connection, id);
            x.Driver = Value(k, "DriverVersion");
            x.Flags = k.GetValue("Characteristics") as int?;
            if (x.Hardware == "") x.Hardware = Value(k, "DriverDesc");
            Capture(x, k, "Driver " + n);
        }
        foreach (string n in Sub(Connections))
        {
            if (!Guid.TryParse(n, out var id)) continue;
            using var k = Open(Connections + @"\" + n + @"\Connection");
            if (k == null) continue;
            var x = Ensure(data, Kind.Connection, id);
            x.Name = Value(k, "Name"); x.HasAlias = x.Name.Length > 0;
            x.Device = Value(k, "PnpInstanceID");
            Capture(x, k, "Connection");
        }
        ReadStep?.Invoke("Registry");
        var registered = data.Sorted(Kind.Connection).Where(a => a.HasAlias).OrderByDescending(a => a.Name.Length).ToArray();
        var interfaces = NetworkInterface.GetAllNetworkInterfaces();
        foreach (var ni in interfaces)
        {
            if (!Guid.TryParse(ni.Id, out var id) || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            // IP Helper also enumerates per-adapter filter layers without independent devices.
            if (!data.Items.ContainsKey(new(Kind.Connection, id)) &&
               registered.FirstOrDefault(a => ni.Name.StartsWith(a.Name + "-", StringComparison.OrdinalIgnoreCase)) is Item parent)
            {
                parent.Sources.Add(new("Filter · " + ni.Name[(parent.Name.Length + 1)..], "Windows IP Helper · " + ni.Id,
                    [("Interface", ni.Name), ("Description", ni.Description), ("State", ni.OperationalStatus.ToString()), ("Interface ID", ni.Id)]));
                continue;
            }
            var x = Ensure(data, Kind.Connection, id);
            if (x.Name == "") x.Name = ni.Name;
            x.Hardware = ni.Description; x.Installed = true; x.State = ni.OperationalStatus.ToString();
            if (x.State == "Down") x.State = "Disconnected";
            x.Type = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : ni.NetworkInterfaceType.ToString();
            x.Mac = Mac(ni.GetPhysicalAddress().GetAddressBytes());
            if (ni.OperationalStatus == OperationalStatus.Up && ni.Speed > 0)
                x.Rate = ni.Speed >= 1000000000 ? $"{ni.Speed / 1e9:0.##} Gbps" : $"{ni.Speed / 1e6:0.##} Mbps";
            try
            {
                var ip = ni.GetIPProperties();
                x.Address = string.Join(", ", ip.UnicastAddresses.Select(v => v.Address.ToString()));
                x.Gateway = string.Join(", ", ip.GatewayAddresses.Select(g => g.Address.ToString()));
                x.Dns = string.Join(", ", ip.DnsAddresses);
            }
            catch (NetworkInformationException e) { data.Warnings.Add(x.Name + ": " + e.Message); }
        }
        ReadStep?.Invoke("Interfaces");
        ReadVpnConnections(data);
        ReadStep?.Invoke("VPN");
        foreach (var x in data.Items.Values.Where(i => i.IsConnection))
        {
            if (x.Name == "") x.Name = x.Hardware != "" ? x.Hardware : x.Key.GuidText;
            if (x.State == "") x.State = "Not active";
            if (x.Device != "")
            {
                try
                {
                    using var k = Open(Sys + @"Enum\" + x.Device);
                    if (k != null)
                    {
                        x.Disabled = ((int)(k.GetValue("ConfigFlags") ?? 0) & 1) != 0;
                        if (x.Disabled) x.State = "Disabled";
                        Capture(x, k, "Plug and Play");
                    }
                }
                catch (UnauthorizedAccessException e) { x.Sources.Add(new("Plug and Play", x.Device, [("Read error", e.Message)])); }
            }
        }
        ReadStep?.Invoke("Devices");
        ReadConnections(data, ReadStep);
        Visibility(data, interfaces, ReadStep);
        RefreshStaleMenus(data);
        ReadStep?.Invoke("Connection details");
        ReadDevices(data);
        ReadStep?.Invoke("Network adapters");
        RelatedRegistry(data);
        ReadStep?.Invoke("Related registry");
        Wireless(data);
        ReadStep?.Invoke("Wireless");
        return data;
    }

    internal static void ReadConnections(Inventory data, Action<string>? step = null)
    {
        try
        {
            var list = Manager().GetNetworkConnections();
            while (true)
            {
                int hr = list.Next(1, out var conn, out var count); Marshal.ThrowExceptionForHR(hr);
                if (count == 0) break;
                var net = conn.GetNetwork();
                var a = conn.GetAdapterId(); var p = net.GetNetworkId();
                if (net.Connected()) data.Link(p, a, null, true);
            }
            data.LiveKnown = true;
        }
        catch (Exception e) { data.Warnings.Add("Live connections unavailable: " + e.Message); }
        step?.Invoke("Live links");
        try { new ProfileHistory(data).Read(); }
        catch (Exception e) { data.Warnings.Add("Network history unavailable: " + e.Message); }
        MatchVpns(data);
        step?.Invoke("Event history");
    }

    internal static void MatchVpns(Inventory data)
    {
        foreach (var profile in data.Items.Values.Where(x => x.Key.Kind == Kind.Network))
            profile.VpnNames = data.Related(profile).Where(r => r.Target.Vpn && (r.Use.Current || r.Use.Direct != null)).Select(r => r.Target.Name).ToArray();
    }
}
