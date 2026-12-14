using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTool;

// Read only the active association on the selected interface. No network scan
// or saved credentials are needed. Each query can fail independently.
internal static class WifiDetails
{
    enum Opcode { CurrentConnection = 7, Channel = 8, RealtimeQuality = 19, Rssi = 0x10000102 }

    [DllImport("wlanapi.dll")]
    static extern int WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint client);
    [DllImport("wlanapi.dll")]
    static extern int WlanQueryInterface(nint client, in Guid id, Opcode op, nint reserved,
        out uint size, out nint buffer, nint valueType);
    [DllImport("wlanapi.dll")]
    static extern void WlanFreeMemory(nint buffer);
    [DllImport("wlanapi.dll")]
    static extern int WlanCloseHandle(nint client, nint reserved);

    // Use AutoConfig notifications rather than overall Internet availability.
    // Ethernet can stay online for the entire Wi-Fi connect/disconnect cycle.
    delegate void WlanCallback(nint notification, nint context);
    [DllImport("wlanapi.dll")]
    static extern int WlanRegisterNotification(nint client, uint sources, int ignoreDuplicates,
        WlanCallback callback, nint context, nint reserved, nint previous);

    internal sealed class Watch : IDisposable
    {
        const uint AutoConfig = 8;
        const int ConnectionComplete = 10, Disconnected = 21;
        readonly WlanCallback callback;
        nint client;

        public Watch(Action changed)
        {
            callback = (data, _) =>
            {
                // WLAN_NOTIFICATION_DATA begins with source and notification code.
                if (data != 0 && Marshal.ReadInt32(data) == AutoConfig &&
                    Marshal.ReadInt32(data, sizeof(int)) is ConnectionComplete or Disconnected)
                    changed();
            };
            if (WlanOpenHandle(2, 0, out _, out var handle) != 0) return;
            client = handle;
            if (WlanRegisterNotification(client, AutoConfig, 0, callback, 0, 0, 0) != 0) Dispose();
        }

        internal bool Active => client != 0;

        public void Dispose()
        {
            if (client == 0) return;
            WlanCloseHandle(client, 0);
            client = 0;
            GC.KeepAlive(callback);
        }
    }

    // WLAN_CONNECTION_ATTRIBUTES, including the embedded association and security fields.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Association
    {
        public int State, Mode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Profile;
        public uint SsidLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Ssid;
        public int BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] Bssid;
        public int Phy, PhyIndex;
        public uint Quality, Rx, Tx;
        public int Secured, OneX, Auth, Cipher;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct QualityHeader
    {
        public int Phy;
        public uint Quality, Rx, Tx;
        public int MultiLink;
        public uint Count;
    }

    // WLAN_REALTIME_CONNECTION_QUALITY_LINK_INFO includes a trailing WLAN_RATE_SET.
    [StructLayout(LayoutKind.Sequential, Size = 272)]
    struct RadioLink
    {
        public byte Id;
        public uint Frequency, Bandwidth;
        public int Rssi;
    }

    internal static string Protocol(int phy) => phy switch
    {
        1 => "802.11 FHSS", 2 => "802.11 DSSS", 3 => "802.11 IR", 4 => "802.11a",
        5 => "802.11b", 6 => "802.11g", 7 => "Wi-Fi 4 (802.11n)", 8 => "Wi-Fi 5 (802.11ac)",
        9 => "802.11ad", 10 => "Wi-Fi 6 (802.11ax)", 11 => "Wi-Fi 7 (802.11be)",
        _ => $"Unknown (PHY {phy})"
    };

    internal static string Security(int auth, int cipher) => auth switch
    {
        1 => cipher is 1 or 5 or 0x101 ? "WEP" : "Open", 2 => "WEP (shared key)",
        3 => "WPA-Enterprise", 4 => "WPA-Personal", 5 => "WPA-None",
        6 => "WPA2-Enterprise", 7 => "WPA2-Personal", 8 => "WPA3-Enterprise 192-bit",
        9 => "WPA3-Personal", 10 => "Enhanced Open (OWE)", 11 => "WPA3-Enterprise",
        _ => $"Unknown (authentication {auth})"
    };

    static string Cipher(int value) => value switch
    {
        0 => "None", 1 => "WEP-40", 2 => "TKIP", 4 => "CCMP", 5 => "WEP-104",
        8 => "GCMP", 9 => "GCMP-256", 10 => "CCMP-256", 0x101 => "WEP",
        _ => $"Unknown ({value})"
    };

    internal static (string Band, int Channel) Radio(int mhz) => mhz switch
    {
        2484 => ("2.4 GHz", 14),
        >= 2412 and <= 2472 when (mhz - 2407) % 5 == 0 => ("2.4 GHz", (mhz - 2407) / 5),
        >= 5000 and < 5925 when mhz % 5 == 0 => ("5 GHz", (mhz - 5000) / 5),
        5935 => ("6 GHz", 2),
        >= 5955 and <= 7115 when mhz % 5 == 0 => ("6 GHz", (mhz - 5950) / 5),
        >= 58320 and <= 69120 when (mhz - 56160) % 2160 == 0 => ("60 GHz", (mhz - 56160) / 2160),
        _ => ("", 0)
    };

    public static void Read(Item item)
    {
        if (WlanOpenHandle(2, 0, out _, out var client) != 0)
        {
            item.Connection.Add(("Wi-Fi details", "Windows WLAN service unavailable"));
            return;
        }
        try
        {
            var id = item.Key.Id;
            T? Query<T>(Opcode op, out int error, List<RadioLink>? links = null) where T : struct
            {
                error = WlanQueryInterface(client, in id, op, 0, out var size, out var buffer, 0);
                if (error != 0 || buffer == 0) return null;
                try
                {
                    int offset = Marshal.SizeOf<T>();
                    if (size < offset) return null;
                    var result = Marshal.PtrToStructure<T>(buffer);
                    if (links != null && result is QualityHeader header)
                    {
                        int stride = Marshal.SizeOf<RadioLink>();
                        for (int i = 0; i < header.Count && offset + stride <= size; i++, offset += stride)
                            links.Add(Marshal.PtrToStructure<RadioLink>(buffer + offset));
                    }
                    return result;
                }
                finally { WlanFreeMemory(buffer); }
            }

            var rows = item.Connection;
            var association = Query<Association>(Opcode.CurrentConnection, out int status);
            var links = new List<RadioLink>();
            var quality = Query<QualityHeader>(Opcode.RealtimeQuality, out _, links);
            var channel = Query<int>(Opcode.Channel, out _) ?? 0;
            if (association is { SsidLength: > 0 and <= 32 } a)
                rows.Add(("SSID", Encoding.UTF8.GetString(a.Ssid, 0, (int)a.SsidLength)));
            if ((quality?.Phy ?? association?.Phy) is int phy)
                rows.Add(("Protocol", Protocol(phy)));
            if (association is { } connection)
                rows.Add(("Security type", Security(connection.Auth, connection.Cipher)));
            else if (status == 5)
                rows.Add(("Wi-Fi privacy", "Windows restricted network identification. Check Privacy & security → Location."));
            else if (quality == null)
                rows.Add(("Wi-Fi details", "Current association unavailable. Press F5 to refresh."));

            if ((quality?.Quality ?? association?.Quality) is uint signal && signal <= 100)
            {
                item.WifiSignal = (int)signal;
                rows.Add(("Signal quality", $"{signal}%"));
            }
            foreach (var link in links)
            {
                // Drivers report MHz or kHz depending on the WLAN stack.
                int mhz = (int)(link.Frequency >= 1_000_000 ? link.Frequency / 1000 : link.Frequency);
                var (band, derived) = Radio(mhz);
                int number = links.Count == 1 && channel > 0 ? channel : derived;
                string suffix = links.Count > 1 ? $" · link {link.Id}" : "";
                if (band != "" && number > 0) rows.Add(("Network band (channel)" + suffix, $"{band} ({number})"));
                else if (number > 0) rows.Add(("Channel" + suffix, number.ToString()));
                if (mhz > 0) rows.Add(("Frequency" + suffix, $"{mhz} MHz"));
                if (link.Rssi < 0) rows.Add(("Signal strength (RSSI)" + suffix, $"{link.Rssi} dBm"));
            }
            if (links.Count == 0)
            {
                if (channel > 0) rows.Add(("Channel", channel.ToString()));
                if (Query<int>(Opcode.Rssi, out _) is int rssi && rssi < 0)
                    rows.Add(("Signal strength (RSSI)", $"{rssi} dBm"));
            }
            if (association is { } ap)
            {
                rows.Add(("Access point (BSSID)", BitConverter.ToString(ap.Bssid).Replace('-', ':')));
                rows.Add(("Cipher", Cipher(ap.Cipher)));
            }
            // Both WLAN queries return rates in Kbit/s.
            if ((quality?.Rx ?? association?.Rx) is uint rx && rx > 0 &&
                (quality?.Tx ?? association?.Tx) is uint tx && tx > 0)
                item.DuplexRate = WindowsStore.LinkSpeed(rx * 1000L, tx * 1000L);
        }
        finally { WlanCloseHandle(client, 0); }
    }
}
