using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTool;

// Ras.h and RasDlg.h use four-byte packing, including on 64-bit Windows.
internal static class VpnRas
{
    const int BufferTooSmall = 603, InvalidHandle = 6;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct BookEntry
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Name;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 261)] public string Book;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct Session
    {
        public int Size;
        public nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)] public string DeviceType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)] public string Device;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Book;
        public uint SubEntry;
        public Guid Id;
        public uint Flags;
        public long Logon;
        public Guid Correlation;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct DialDialog
    {
        public int Size;
        public nint Owner;
        public int Flags, X, Y, SubEntry, Error;
        public nuint Reserved, Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct Account
    {
        public int Size, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string User;
        // Reserved space for the unrequested password field. Never marshal it as text.
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 514)] public byte[] Unused;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string Domain;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    struct Entry
    {
        public int Size;
        public uint Options, CountryId, CountryCode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 11)] public string Area;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)] public string Server;
        public uint AlternateOffset, Ip, Dns, DnsAlt, Wins, WinsAlt, FrameSize, Protocols, Framing;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Script;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DialDll;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DialFunc;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)] public string DeviceType;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)] public string Device;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = (33 + 201 * 3) * 2)] public byte[] X25;
        public uint Channels, Reserved1, Reserved2, SubEntries, DialMode, ExtraPct, ExtraSeconds, HangupPct, HangupSeconds;
        public uint IdleSeconds, Type, Encryption, AuthType;
        public Guid Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string CustomDial;
        public uint Strategy, Options2, Options3;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Suffix;
        public uint WindowSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FirstBook;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string FirstEntry;
        public uint Redials, Pause;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] Dns6;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] DnsAlt6;
        public uint Metric, Metric6;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] Ip6;
        public uint Prefix, Outage;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string LocalId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string RemoteId;
        public int Ims, LocalIdType, RemoteIdType, DisableFragmentation;
    }

    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    static extern int RasEnumEntriesW(string? reserved, string? book, nint buffer, ref int bytes, out int count);
    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    static extern int RasGetEntryPropertiesW(string book, string name, nint buffer, ref int bytes, nint device, nint deviceBytes);
    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    static extern int RasGetCredentialsW(string book, string name, ref Account account);
    [DllImport("rasapi32.dll")]
    static extern int RasEnumConnectionsW(nint buffer, ref int bytes, out int count);
    [DllImport("rasapi32.dll")]
    static extern int RasHangUpW(nint connection);
    [DllImport("rasapi32.dll")]
    static extern int RasGetConnectStatusW(nint connection, nint buffer);
    [DllImport("rasapi32.dll", CharSet = CharSet.Unicode)]
    static extern int RasGetErrorStringW(int error, StringBuilder text, int length);
    [DllImport("rasdlg.dll", CharSet = CharSet.Unicode)]
    static extern bool RasDialDlgW(string book, string name, string? number, ref DialDialog info);

    static Exception Failure(int error)
    {
        var text = new StringBuilder(1024);
        return new InvalidOperationException($"VPN error {error} · " +
            (RasGetErrorStringW(error, text, text.Capacity) == 0 ? text.ToString() : new Win32Exception(error).Message));
    }

    delegate int ReadBuffer(nint buffer, ref int bytes, out int count);
    static T[] Read<T>(ReadBuffer read) where T : struct
    {
        int size = Marshal.SizeOf<T>(), bytes = size;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int capacity = bytes;
            var buffer = Marshal.AllocHGlobal(capacity);
            try
            {
                Marshal.WriteInt32(buffer, size);
                int error = read(buffer, ref bytes, out int count);
                if (error == BufferTooSmall && bytes > capacity) continue;
                if (error != 0) throw Failure(error);
                if (count < 0 || count > capacity / size) throw new InvalidDataException("Invalid VPN record count.");
                var rows = new T[count];
                for (int i = 0; i < count; i++) rows[i] = Marshal.PtrToStructure<T>(buffer + i * size);
                return rows;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        throw new InvalidOperationException("Windows VPN connections changed. Refresh and try again.");
    }

    static (string Book, Entry Settings) Resolve(Item item)
    {
        if (!item.Vpn || item.Role is not ("Current user" or "All users")) throw new InvalidOperationException("Unknown VPN scope.");
        var entries = Read<BookEntry>((nint p, ref int bytes, out int count) =>
            RasEnumEntriesW(null, null, p, ref bytes, out count));
        foreach (var row in entries)
        {
            if (row.Name != item.Name || ((row.Flags & 1) != 0) != (item.Role == "All users") || row.Book.Length == 0) continue;
            var entry = Read<Entry>((nint p, ref int bytes, out int count) =>
            {
                count = 1;
                return RasGetEntryPropertiesW(row.Book, row.Name, p, ref bytes, 0, 0);
            })[0];
            if (entry.Type == 2 && entry.Id == item.Key.Id && entry.Id != Guid.Empty)
                return (row.Book, entry);
        }
        throw new InvalidOperationException("Windows could not verify this VPN entry. Press F5 to refresh.");
    }

    internal static nint FindSession(Item item)
    {
        var matches = Read<Session>(RasEnumConnectionsW).Where(x => x.Id == item.Key.Id).ToArray();
        if (matches.Length == 0) return 0;
        if (matches.Length != 1 || matches[0].Name != item.Name || !matches[0].DeviceType.Equals("vpn", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Windows did not identify a unique VPN session.");
        return matches[0].Handle;
    }

    public static async Task ChangeAsync(Item item, nint owner, bool connect)
    {
        var book = await Task.Run(() =>
        {
            var (book, _) = Resolve(item);
            nint session = FindSession(item);
            if (connect)
            {
                if (session != 0) throw new InvalidOperationException("This VPN is already active or connecting.");
                return book;
            }
            if (session == 0) return null; // Already disconnected.
            int error = RasHangUpW(session);
            if (error != 0 && error != InvalidHandle) throw Failure(error);
            // RAS finishes tearing down the connection asynchronously.
            const int statusSize = 608; // RASCONNSTATUSW including two RASTUNNELENDPOINTs.
            var status = Marshal.AllocHGlobal(statusSize);
            try
            {
                Marshal.WriteInt32(status, statusSize);
                for (int i = 0; i < 100; i++)
                {
                    int result = RasGetConnectStatusW(session, status);
                    if (result == InvalidHandle) return null;
                    if (result != 0) throw Failure(result);
                    Thread.Sleep(50);
                }
            }
            finally { Marshal.FreeHGlobal(status); }
            throw new TimeoutException("Windows is still disconnecting the VPN. Press F5 to check its status.");
        });
        if (book == null) return;
        // Windows owns authentication, including any necessary sign-in or MFA.
        var dialog = new DialDialog { Size = Marshal.SizeOf<DialDialog>(), Owner = owner };
        if (!RasDialDlgW(book, item.Name, null, ref dialog) && dialog.Error is not (0 or 1223))
            throw Failure(dialog.Error);
    }

    internal readonly record struct SignInInfo(string User, string Domain, bool Otp, bool Machine, uint Eap);

    public static SignInInfo ReadSettings(Item x, List<(string Name, string Value)> options)
    {
        var (book, e) = Resolve(x);
        const int user = 1, domain = 4;
        var account = new Account { Size = Marshal.SizeOf<Account>(), Mask = user | domain, Unused = new byte[514] };
        int code = RasGetCredentialsW(book, x.Name, ref account);
        void Add(string key, string value) => options.Add((key, value));
        void Flag(string label, bool on) => Add(label, on ? "Yes" : "No");
        bool Has(uint bit) => (e.Options & bit) != 0;
        bool Has2(uint bit) => (e.Options2 & bit) != 0;
        string username = code != 0 ? "Unavailable" :
            (account.Mask & user) != 0 && !string.IsNullOrEmpty(account.User) ? account.User : "Not saved";
        string domainName = code == 0 && (account.Mask & domain) != 0 ? account.Domain : "";
        Add("Dial another connection first", e.FirstEntry.Length == 0 ? "No" : e.FirstEntry);
        Add("VPN device", e.Device);
        Flag("Display progress while connecting", Has(0x04000000));
        Flag("Prompt for name and password", Has(0x01000000));
        Flag("Include Windows logon domain", Has(0x02000000));
        Flag("Redial if line is dropped", Has2(0x100));
        Add("Redial attempts", e.Redials.ToString());
        if (e.Redials != 0) Add("Time between attempts", e.Pause + " seconds");
        Flag("Enable LCP extensions", !Has(0x20));
        Flag("Negotiate multi-link", !Has2(4));
        Flag("Enable software compression", Has(0x200));
        Flag("Use VPN credentials for network resources", !Has2(8));
        if (Has(0x20000)) Add("EAP type", e.AuthType switch
        {
            13 => "EAP-TLS", 25 => "PEAP", 26 => "EAP-MSCHAP v2", 55 => "TEAP", _ => e.AuthType.ToString()
        });
        if (x.Type is "IKEV2" or "AUTOMATIC")
        {
            Flag("IKEv2 mobility", !Has2(0x200000));
            if (!Has2(0x200000)) Add("Network outage time", e.Outage + " seconds");
            Flag("IKE name and EKU checks", !Has2(0x40000));
            Flag("IKEv2 fragmentation", e.DisableFragmentation == 0);
            Flag("Use traffic selectors as routes", Has2(0x80000000));
        }
        Flag("Always on", Has2(0x20000000));
        Flag("IPv4 enabled", (e.Protocols & 4) != 0);
        if ((e.Protocols & 4) != 0)
        {
            Add("IPv4 address", Has(2) ? new IPAddress(e.Ip).ToString() : "Automatic");
            Add("IPv4 DNS", Has(4) ? new IPAddress(e.Dns).ToString() : "Automatic");
            if (Has(4) && e.DnsAlt != 0) Add("Alternate IPv4 DNS", new IPAddress(e.DnsAlt).ToString());
            if (e.Wins != 0) Add("WINS server", new IPAddress(e.Wins).ToString());
            if (e.WinsAlt != 0) Add("Alternate WINS server", new IPAddress(e.WinsAlt).ToString());
            Flag("IPv4 remote default gateway", Has(0x10));
            Flag("IPv4 header compression", Has(8));
            Flag("Class-based static route", !Has2(0x80000));
            Flag("NetBIOS over TCP/IP", !Has2(0x40));
            Add("IPv4 interface metric", Has2(0x10000) ? e.Metric.ToString() : "Automatic");
        }
        Flag("IPv6 enabled", (e.Protocols & 8) != 0);
        if ((e.Protocols & 8) != 0)
        {
            Add("IPv6 address", Has2(0x100000) ? new IPAddress(e.Ip6) + "/" + e.Prefix : "Automatic");
            Add("IPv6 DNS", Has2(0x1000) ? new IPAddress(e.Dns6).ToString() : "Automatic");
            if (Has2(0x1000) && e.DnsAlt6.Any(b => b != 0)) Add("Alternate IPv6 DNS", new IPAddress(e.DnsAlt6).ToString());
            Flag("IPv6 remote default gateway", Has2(0x2000));
            Add("IPv6 interface metric", Has2(0x20000) ? e.Metric6.ToString() : "Automatic");
        }
        Flag("Register addresses in DNS", Has2(0x4000));
        Flag("Use suffix for DNS registration", Has2(0x8000));
        return new(username, domainName, Has2(0x10000000), Has2(0x400000), Has(0x20000) ? e.AuthType : 0);
    }
}
