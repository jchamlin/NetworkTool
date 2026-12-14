using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTool;

sealed partial class WindowsStore
{
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID_List_Size(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID_List(string filter, [Out] char[] list, uint length, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    static string[] NetworkDeviceIds()
    {
        const uint filterClass = 0x200; // Include phantom devices, too.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int rc = CM_Get_Device_ID_List_Size(out uint length, Class, filterClass);
            if (rc != 0) throw new IOException($"Device list size failed ({rc:X}).");
            var buffer = new char[length];
            rc = CM_Get_Device_ID_List(Class, buffer, length, filterClass);
            if (rc == 0) return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (rc != 0x1a) throw new IOException($"Device enumeration failed ({rc:X}).");
        }
        throw new IOException("Device list changed during enumeration. Refresh to retry.");
    }

    static string DeviceString(uint node, uint property)
    {
        var buffer = new StringBuilder(1024);
        uint size = (uint)buffer.Capacity * 2;
        return CM_Get_DevNode_Registry_Property(node, property, out _, buffer, ref size, 0) == 0 ? buffer.ToString() : "";
    }

    internal static void ReadDevices(Inventory data)
    {
        string[] ids;
        try { ids = NetworkDeviceIds(); }
        catch (Exception e) { data.Warnings.Add("Network adapters: " + e.Message); return; }
        foreach (string id in ids)
        {
            try
            {
                bool present = CM_Locate_DevNode(out uint node, id, 0) == 0;
                if (!present && CM_Locate_DevNode(out node, id, 1) != 0) continue;
                bool known = CM_Get_DevNode_Status(out uint flags, out uint problem, node, 0) == 0;
                string description = DeviceString(node, 1);
                string name = DeviceString(node, 0x0d);
                if (name == "") name = description != "" ? description : id;
                string service = DeviceString(node, 5);
                string driver = DeviceString(node, 0x0a);
                string path = driver.StartsWith(Class + @"\", StringComparison.OrdinalIgnoreCase) ? Sys + @"Control\Class\" + driver : "";
                var item = new Item(Key.ForDevice(id), name)
                {
                    Device = id, Hardware = description, Manufacturer = DeviceManufacturer(node),
                    AdminKnown = known && present, Present = present, Installed = present,
                    Disabled = present && known && problem == 22, Hidden = known && (flags & 0x40000000) != 0,
                    State = !present ? "Not present" : !known ? "Unknown" : problem == 22 ? "Disabled" :
                        problem != 0 ? $"Code {problem}" : (flags & 8) != 0 ? "Started" : "Not started"
                };
                item.Visibility = !present ? "Not present" : item.Hidden == true ? "Hidden" : known ? "Visible" : "Unknown";
                item.Why = !present ? "Windows retains a device instance for an adapter that is no longer present." :
                    item.Hidden == true ? "Windows marks this device DN_NO_SHOW_IN_DM. Device Manager hides it by default." :
                    known ? "Listed by Device Manager." : "Windows did not return device status.";
                Guid? interfaceId = null;
                if (path != "")
                {
                    try
                    {
                        using var key = Open(path);
                        if (Guid.TryParse(Value(key, "NetCfgInstanceId"), out var guid)) interfaceId = guid;
                        item.Driver = Value(key, "DriverVersion");
                        item.Flags = key?.GetValue("Characteristics") as int?;
                        if (key != null) Capture(item, key, "Network driver");
                    }
                    catch (UnauthorizedAccessException e) { item.Sources.Add(new("Network driver", path, [("Read error", e.Message)])); }
                }
                item.Pnp = new(DeviceString(node, 0x0e), service, path, interfaceId, known ? problem : null, flags);
                item.Role = item.Pnp.Protocol != "" ? "VPN miniport" :
                    (item.Flags & 4) == 4 ? "Physical" : (item.Flags & 1) == 1 ? "Virtual" : "Network adapter";
                var connection = data.Sorted(Kind.Connection).FirstOrDefault(c => !c.Vpn &&
                    (c.Device == "" ? c.Key.Id == interfaceId : id.Equals(c.Device, StringComparison.OrdinalIgnoreCase)));
                item.Mac = connection?.Mac ?? "";
                item.Rate = connection?.DuplexRate is { Length: > 0 } rate ? rate : connection?.Rate ?? "";
                Optional(item, Sys + @"Enum\" + id, "Plug and Play");
                Optional(item, Sys + @"Enum\" + id + @"\Device Parameters", "Device parameters");
                if (service != "") Optional(item, Sys + @"Services\" + service, "Driver service");
                data.Items[item.Key] = item;
            }
            catch (Exception e) { data.Warnings.Add("Network adapter " + id + ": " + e.Message); }
        }
    }
}
