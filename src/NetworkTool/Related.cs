using Microsoft.Win32;
using System.Text;
using System.Text.RegularExpressions;

namespace NetworkTool;

sealed partial class WindowsStore
{
    const string Policy = @"SOFTWARE\Policies\Microsoft\Windows NT\CurrentVersion\NetworkList";
    const string NlPolicy = @"SOFTWARE\Policies\Microsoft\Windows\Network Connections";
    const string DnsPolicy = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient";
    const string Firewall = @"SOFTWARE\Policies\Microsoft\WindowsFirewall";
    static readonly string[] Rules = [Policy, NlPolicy, DnsPolicy, Firewall, @"SOFTWARE\Policies\Microsoft\Windows\WcmSvc\GroupPolicy"];
    static string TextValue(string key, object? v)
    {
        if (Regex.IsMatch(key, "password|passphrase|secret|keymaterial|credentials|privatekey|psk|^MSMUserData", RegexOptions.IgnoreCase)) return "(hidden)";
        return v switch
        {
            byte[] bytes when (key is "DateCreated" or "DateLastConnected") && Date(bytes) is DateTime date => date.ToString("G"),
            byte[] bytes when bytes.Length > 128 => BitConverter.ToString(bytes, 0, 128) + $" … ({bytes.Length:N0} bytes)",
            byte[] bytes => Mac(bytes),
            string[] a => string.Join(", ", a),
            int i when key.StartsWith("Lease", StringComparison.OrdinalIgnoreCase) && i > 1000000000 => DateTimeOffset.FromUnixTimeSeconds(i).LocalDateTime.ToString("G"),
            _ => v?.ToString() ?? ""
        };
    }
    static Source ReadSource(RegistryKey k, string title, Section area = Section.Registry)
    {
        var s = new Source(title, k.Name, [], area);
        foreach (string n in k.GetValueNames().OrderBy(n => n))
        {
            var value = TextValue(n, k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            s.Values.Add((n == "" ? "(Default)" : n, value.Length == 0 ? "(empty)" : value));
        }
        return s;
    }
    static void Capture(Item x, RegistryKey k, string title) => x.Sources.Add(ReadSource(k, title));
    static void Optional(Item x, string path, string title, int depth = 0)
    {
        try
        {
            using var k = Open(path); if (k == null) return;
            if (k.ValueCount > 0) Capture(x, k, title);
            if (depth > 0) foreach (var name in k.GetSubKeyNames())
                Optional(x, path + @"\" + name, title + " · " + name, depth - 1);
        }
        catch (Exception e) { x.Sources.Add(new(title, path, [("Read error", e.Message)])); }
    }
    static bool Matches(Item x, string s) => s.Contains(x.Key.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
        x.Signatures.Any(sig => s.Contains(Path.GetFileName(sig.Path), StringComparison.OrdinalIgnoreCase));
    static void Relate(Inventory data, Source source, bool global)
    {
        var key = source.Path + " " + string.Join(' ', source.Values.Select(v => v.Name + " " + v.Value));
        bool specific = Regex.IsMatch(key, @"[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}|[a-f0-9]{64,}", RegexOptions.IgnoreCase);
        foreach (var x in data.Items.Values)
        {
            if (Matches(x, key)) x.Sources.Add(source);
            else if (global && !specific)
            {
                if (source.Path.Contains(@"\WindowsFirewall\", StringComparison.OrdinalIgnoreCase) &&
                   new[] { "DomainProfile", "PrivateProfile", "PublicProfile" }.Any(p => source.Path.EndsWith(p, StringComparison.OrdinalIgnoreCase))
                   && (x.Adapter || !source.Path.EndsWith(x.CategoryName + "Profile", StringComparison.OrdinalIgnoreCase))) continue;
                x.Sources.Add(source with { Title = source.Title + " (shared)" });
            }
        }
    }
    static void Walk(Inventory data, string path, string title, int depth, Section section = Section.Registry)
    {
        try
        {
            using var k = Open(path); if (k == null) return;
            if (k.ValueCount > 0) Relate(data, ReadSource(k, title, section), section == Section.Group);
            if (depth > 0) foreach (var sub in k.GetSubKeyNames())
            {
                if (sub is "FirewallRules" or "ConSecRules" or "AuthSets") continue;
                Walk(data, path + @"\" + sub, title + " · " + sub, depth - 1, section);
            }
        }
        catch (Exception e)
        {
            foreach (var i in data.Items.Values) i.Sources.Add(new(title, path, [("Read error", e.Message)], section));
        }
    }
    static void RelatedRegistry(Inventory data)
    {
        foreach (var x in data.Items.Values)
        {
            var id = x.Key.GuidText;
            if (x.Adapter)
            {
                Optional(x, Tcp + @"\" + id, "IPv4 & DHCP", 1);
                Optional(x, Sys + @"Services\Tcpip6\Parameters\Interfaces\" + id, "IPv6", 1);
                Optional(x, Sys + @"Services\NetBT\Parameters\Interfaces\Tcpip_" + id, "NetBIOS");
                Optional(x, Sys + @"Services\Dnscache\InterfaceSpecificParameters\" + id, "DNS client");
                Optional(x, Sys + @"Control\NetworkSetup2\Interfaces\" + id, "Network setup", 1);
                Optional(x, @"SOFTWARE\Microsoft\WlanSvc\Interfaces\" + id, "Wireless interface");
                Optional(x, @"SOFTWARE\Microsoft\WcmSvc\Interfaces\" + id, "Connection manager");
                if (x.Device != "") Optional(x, Sys + @"Enum\" + x.Device + @"\Device Parameters", "Device parameters");
            }
            else
            {
                Optional(x, NL + @"\Nla\Cache\Intranet\" + id, "Network awareness");
                Optional(x, @"SOFTWARE\Microsoft\WcmSvc\Profiles\" + id, "Connection manager");
                if (x.Category >= 0 && x.Category <= 2)
                {
                    var fw = x.Category == 1 ? "StandardProfile" : x.CategoryName + "Profile";
                    Optional(x, Sys + @"Services\SharedAccess\Parameters\FirewallPolicy\" + fw, "Firewall · " + x.CategoryName + " (shared)");
                }
            }
        }
        Walk(data, NL + @"\Nla\Cache", "Network cache", 3);
        Walk(data, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Nla\Cache", "Location awareness", 3);
        Walk(data, Sys + @"Services\Tcpip\Parameters\Interfaces", "IPv4 reference", 1);
        foreach (var x in data.Items.Values)
        {
            var distinct = x.Sources.DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToArray();
            x.Sources.Clear(); x.Sources.AddRange(distinct);
        }
        foreach (var path in Rules) Walk(data, path, Path.GetFileName(path), path == Firewall ? 1 : 4, Section.Group);
        string file = Path.Combine(Environment.SystemDirectory, @"GroupPolicy\Machine\Registry.pol");
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            foreach (var s in ParsePolicy(stream, file)) Relate(data, s, true);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception e) { foreach (var x in data.Items.Values) x.Sources.Add(new("Local computer policy", file, [("Read error", e.Message)], Section.Local)); }
    }
    // Registry.pol stores UTF-16 delimiters around binary length-prefixed data (MS-GPREG).
    internal static IEnumerable<Source> ParsePolicy(Stream stream, string file)
    {
        using var r = new BinaryReader(stream, Encoding.Unicode, true);
        if (r.ReadUInt32() != 0x67655250 || r.ReadUInt32() != 1) throw new InvalidDataException("Unknown Registry.pol format.");
        void Expect(char c) { if (r.ReadUInt16() != c) throw new InvalidDataException("Invalid policy record."); }
        string Field()
        {
            var b = new StringBuilder();
            while (b.Length < 65536) { char c = (char)r.ReadUInt16(); if (c == 0) return b.ToString(); b.Append(c); }
            throw new InvalidDataException("Policy field too long.");
        }
        var results = new Dictionary<string, Source>(StringComparer.OrdinalIgnoreCase);
        while (stream.Position < stream.Length)
        {
            Expect('['); string key = Field(); Expect(';'); string name = Field(); Expect(';');
            int type = r.ReadInt32(); Expect(';'); int size = r.ReadInt32(); Expect(';');
            if (size < 0 || size > stream.Length - stream.Position) throw new InvalidDataException("Invalid policy length.");
            if (!Rules.Any(p => key.Equals(p, StringComparison.OrdinalIgnoreCase) || key.StartsWith(p + @"\", StringComparison.OrdinalIgnoreCase)) ||
                key.Contains(@"\FirewallRules", StringComparison.OrdinalIgnoreCase) || size > 1048576)
            {
                stream.Seek(size, SeekOrigin.Current); Expect(']'); continue;
            }
            byte[] raw = r.ReadBytes(size); Expect(']');
            if (!results.TryGetValue(key, out var s)) results[key] = s = new(Path.GetFileName(key), file + "  →  HKLM\\" + key, [], Section.Local);
            object value = type switch { 1 or 2 or 7 => Encoding.Unicode.GetString(raw).TrimEnd('\0').Replace("\0", ", "), 4 when size == 4 => BitConverter.ToInt32(raw), _ => raw };
            s.Values.Add((name, TextValue(name, value)));
        }
        return results.Values;
    }
}
