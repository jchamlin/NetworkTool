using System.Text.Json;
using System.Runtime.InteropServices;
namespace NetworkTool;

sealed partial class WindowsStore
{
    static dynamic Folder()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
        return shell.NameSpace(49); // ssfCONNECTIONS
    }
    public static void Properties(Item x)
    {
        Check(x);
        foreach (dynamic entry in Folder().Items())
        {
            if (!string.Equals((string)entry.Name, x.Name, StringComparison.OrdinalIgnoreCase)) continue;
            entry.InvokeVerb("properties"); return;
        }
        throw new InvalidOperationException("This adapter is no longer in Network Connections. Press F5.");
    }
    static void Visibility(Inventory data)
    {
        try
        {
            var folder = Folder();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic entry in folder.Items()) names.Add((string)entry.Name);
            foreach (var x in data.Sorted(Kind.Adapter)) x.ShellListed = names.Contains(x.Name);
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
        try
        {
            const string cmd = @"$ErrorActionPreference='Stop';Get-NetAdapter -IncludeHidden | Select-Object InterfaceGuid,Hidden,Virtual,HardwareInterface,InterfaceAdminStatus | ConvertTo-Json -Compress";
            var txt = Run(@"WindowsPowerShell\v1.0\powershell.exe", ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", cmd]);
            using var doc = JsonDocument.Parse(txt.StartsWith('[') ? txt : "[" + txt + "]");
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (!Guid.TryParse(row.GetProperty("InterfaceGuid").ToString(), out var id) ||
                    !data.Items.TryGetValue(new Key(Kind.Adapter, id), out var x)) continue;
                x.Installed = true;
                if (bool.TryParse(row.GetProperty("Hidden").ToString(), out var hidden)) x.Hidden = hidden;
                x.Role = row.GetProperty("Virtual").ToString() == "True" ? "Virtual" : row.GetProperty("HardwareInterface").ToString() == "True" ? "Hardware" : "Software";
                if (row.GetProperty("InterfaceAdminStatus").ToString() == "2") { x.Disabled = true; x.State = "Disabled"; }
            }
        }
        catch (Exception e) { data.Warnings.Add("Adapter visibility: " + e.Message); }
        foreach (var x in data.Items.Values) Describe(x, data.LiveKnown);
    }
    internal static void Describe(Item x, bool liveKnown)
    {
        if (!x.Adapter)
        {
            (x.Visibility, x.Why) = x.NlmListed == false ? ("Registry only", "Windows did not enumerate this saved ID. The registry does not identify why.") :
                x.Online ? ("Connected", "Shown in the connected networks view.") :
                !liveKnown ? ("Unknown", "Windows connection status was unavailable.") :
                ("Disconnected", "The connected-only view omits saved networks until they reconnect. Show All Networks includes disconnected profiles.");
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
