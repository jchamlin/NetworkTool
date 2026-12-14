using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace NetworkTool;

sealed partial class WindowsStore
{
    // The shell folder and its items hold a snapshot of connection state.
    // Release the collection and every entry as soon as the operation ends.
    static void WithConnections(Action<List<(string Name, object Entry)>> use)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
        object? folder = null, items = null;
        var entries = new List<(string, object)>();
        try
        {
            folder = shell.NameSpace(49); // ssfCONNECTIONS
            items = ((dynamic)folder).Items();
            int count = ((dynamic)items).Count;
            for (int i = 0; i < count; i++)
            {
                dynamic entry = ((dynamic)items).Item(i);
                if (entry == null) continue;
                entries.Add(((string)entry.Name, (object)entry));
            }
            use(entries);
        }
        finally
        {
            foreach (var (_, entry) in entries) Marshal.ReleaseComObject(entry);
            if (items != null) Marshal.ReleaseComObject(items);
            if (folder != null) Marshal.ReleaseComObject(folder);
            Marshal.ReleaseComObject(shell);
        }
    }
    internal static void Visibility(Inventory data, NetworkInterface[]? interfaces = null, Action<string>? step = null)
    {
        try
        {
            var icons = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            var menus = new Dictionary<string, ConnectionAction[]>(StringComparer.OrdinalIgnoreCase);
            WithConnections(entries =>
            {
                foreach (var (name, entry) in entries)
                {
                    // Read canonical verbs alongside icons on the inventory thread.
                    // No COM objects or menu handles escape the folder enumeration.
                    if (icons.ContainsKey(name)) menus.Remove(name); // Ambiguous name.
                    else
                    {
                        try
                        {
                            WithMenu(entry, 0, (context, menu) =>
                                menus[name] = Commands(context, menu).Select(c => c.Action).ToArray());
                        }
                        catch (Exception e) { data.Warnings.Add($"{name} menu: {e.Message}"); }
                    }
                    try { icons[name] = ConnectionIcon(entry); }
                    catch (Exception) { icons[name] = null; } // Fall back to a local glyph.
                }
            });
            foreach (var x in data.Sorted(Kind.Connection))
            {
                x.ShellListed = icons.TryGetValue(x.Name, out var icon);
                x.ShellIcon = icon;
                x.Menu = menus.GetValueOrDefault(x.Name) ?? [];
            }
        }
        catch (Exception e) { data.Warnings.Add("Network Connections: " + e.Message); }
        try
        {
            var nets = Manager().GetNetworks(3);
            var ids = new HashSet<Guid>();
            while (true)
            {
                int hr = nets.Next(1, out var network, out var count); Marshal.ThrowExceptionForHR(hr);
                if (count == 0) break;
                var id = network.GetNetworkId(); ids.Add(id);
                if (data.Items.TryGetValue(new Key(Kind.Network, id), out var x)) x.Online = network.Connected();
            }
            foreach (var x in data.Sorted(Kind.Network)) x.NlmListed = ids.Contains(x.Key.Id);
            data.LiveKnown = true;
        }
        catch (Exception e) { data.Warnings.Add("Network List Manager: " + e.Message); }
        step?.Invoke("Shell and networks");
        var suffixes = new List<string>();
        var autoDoh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (object row in QueryWmi(@"root\StandardCimv2", "SELECT SuffixSearchList FROM MSFT_DNSClientGlobalSetting"))
                if (Property(row, "SuffixSearchList") is Array names) suffixes.AddRange(names.OfType<string>());
        }
        catch (COMException) { } // Optional resolver providers vary by Windows version.
        try
        {
            foreach (object row in QueryWmi(@"root\StandardCimv2", "SELECT ServerAddress, AutoUpgrade FROM MSFT_DNSClientDohServerAddress"))
                if (Property(row, "AutoUpgrade") is true) autoDoh.Add(Field(row, "ServerAddress"));
        }
        catch (COMException) { }
        try
        {
            foreach (object row in QueryWmi(@"root\StandardCimv2",
                "SELECT InterfaceGuid, Hidden, Virtual, HardwareInterface, InterfaceAdminStatus, MediaConnectState, " +
                "InterfaceOperationalStatus, ReceiveLinkSpeed, TransmitLinkSpeed, DriverVersionString, InterfaceType FROM MSFT_NetAdapter", includeHidden: true))
            {
                if (!Guid.TryParse(Field(row, "InterfaceGuid"), out var id) ||
                    !data.Items.TryGetValue(new Key(Kind.Connection, id), out var x)) continue;
                if (x.Vpn) continue;
                if (Field(row, "InterfaceType") == "71") x.Type = "Wi-Fi";
                if (long.TryParse(Field(row, "ReceiveLinkSpeed"), out var rx) &&
                    long.TryParse(Field(row, "TransmitLinkSpeed"), out var tx))
                    x.DuplexRate = LinkSpeed(rx, tx);
                if (x.Driver == "") x.Driver = Field(row, "DriverVersionString");
                x.Installed = true;
                if (bool.TryParse(Field(row, "Hidden"), out var hidden)) x.Hidden = hidden;
                x.Role = Field(row, "Virtual") == "True" ? "Virtual" : Field(row, "HardwareInterface") == "True" ? "Hardware" : "Software";
                var admin = Field(row, "InterfaceAdminStatus");
                var media = Field(row, "MediaConnectState");
                x.AdminKnown = admin is "1" or "2";
                if (x.Device != "" && CM_Locate_DevNode(out uint device, x.Device, 0) == 0)
                {
                    x.Present = true;
                    x.Manufacturer = DeviceManufacturer(device);
                }
                // A present but disabled NIC can report operational status 'Not Present'.
                if (admin == "2" || x.Disabled) { x.Disabled = true; x.Online = false; x.State = "Disabled"; }
                else if (media == "2") { x.Online = false; x.State = "Disconnected"; }
                else if (media == "1" && Field(row, "InterfaceOperationalStatus") == "1")
                { x.Online = true; x.State = "Connected"; }
            }
        }
        catch (Exception e) { data.Warnings.Add("Adapter visibility: " + e.Message); }
        step?.Invoke("Adapter and DNS");
        foreach (var x in data.Items.Values) Describe(x, data.LiveKnown);
        if (data.Items.Values.Any(x => x.Connected))
            ReadConnectionDetails(data, interfaces ?? NetworkInterface.GetAllNetworkInterfaces(), suffixes, autoDoh);
    }
    internal static void Describe(Item x, bool liveKnown)
    {
        if (!x.IsConnection)
        {
            (x.Visibility, x.Why) = x.NlmListed == false ? ("Registry only", "Windows did not enumerate this saved ID. The registry does not identify why.") :
                x.Online ? ("Connected", "Shown in the connected networks view.") :
                !liveKnown ? ("Unknown", "Windows connection status was unavailable.") :
                ("Disconnected", "The connected-only view omits saved networks until they reconnect. Show All Networks includes disconnected profiles.");
            return;
        }
        if (x.Vpn)
        {
            x.Visibility = x.ShellListed switch { true => "Visible", false => "Not listed", _ => "Unknown" };
            x.Why = "Windows manages this VPN connection separately from saved network profiles.";
            return;
        }
        bool flagged = (x.Flags.GetValueOrDefault() & 8) != 0;
        x.Visibility = x.Hidden == true || flagged ? "Hidden" : x.ShellListed == true ? "Visible" : x.ShellListed == false ? "Not listed" : "Unknown";
        x.Why = flagged ? "The driver sets NCF_HIDDEN (0x8), which asks Windows to hide this component." :
            x.Hidden == true ? "Windows reports Hidden. The driver does not specify a more detailed reason." :
            x.ShellListed == true ? "This connection appears in Network Connections." :
            x.ShellListed == false && (!x.Installed || x.State == "NotPresent") ? "The device is not present. Windows still has a saved interface record." :
            x.ShellListed == false ? "The shell omits this interface. No explicit driver reason was found." : "The Windows shell list could not be read.";
        if (x.Visibility == "Hidden")
        {
            if (x.Type == "Tunnel") x.Why += " Windows manages this virtual tunnel for IP connectivity.";
            if (x.Hardware.Contains("WAN Miniport")) x.Why += " Windows uses this miniport for protocols or remote access.";
            if (x.Hardware.Contains("Wi-Fi Direct")) x.Why += " Windows manages this virtual interface for Wi-Fi Direct.";
            if (x.Hardware.Contains("Kernel Debug")) x.Why += " Used for kernel debugging.";
        }
    }
}
