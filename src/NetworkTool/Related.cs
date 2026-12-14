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
    const string DevicePolicy = @"SOFTWARE\Policies\Microsoft\Windows\DeviceInstall\Restrictions";
    static readonly string[] Rules = [DevicePolicy, Policy, NlPolicy, DnsPolicy, Firewall, @"SOFTWARE\Policies\Microsoft\Windows\WcmSvc\GroupPolicy"];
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
    static bool Matches(Item x, string s) => x.IsDevice
        ? (x.Device.Length > 0 && s.Contains(x.Device, StringComparison.OrdinalIgnoreCase)) || (x.Pnp?.InterfaceId is Guid id && s.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
        : s.Contains(x.Key.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
        x.Signatures.Any(sig => s.Contains(Path.GetFileName(sig.Path), StringComparison.OrdinalIgnoreCase));
    // Match one setting at a time. Other entries under the same key may
    // concern entirely different interfaces, or the computer as a whole.
    internal static void RoutePolicy(Inventory data, Source source)
    {
        var groups = new Dictionary<List<Source>, List<(string Name, string Value)>>();
        foreach (var value in source.Values)
        {
            if (value.Name.StartsWith("**", StringComparison.Ordinal)) continue;
            string text = source.Path + " " + value.Name + " " + value.Value;
            bool found = false;
            foreach (var item in data.Items.Values)
            {
                if (!item.IsDevice && source.Path.Contains(@"\DeviceInstall\", StringComparison.OrdinalIgnoreCase)) continue;
                if (!Matches(item, text)) continue;
                Add(item.Sources);
                found = true;
            }
            if (!found) Add(data.MachineSources);
            void Add(List<Source> target)
            {
                if (!groups.TryGetValue(target, out var values)) groups[target] = values = [];
                values.Add(value);
            }
        }
        foreach (var (destination, values) in groups) destination.Add(source with { Values = values });
    }

    // Only attribute a machine registry value to a non-local GPO when the
    // winning Resultant Set of Policy record agrees with its current data.
    static void ReadGroupPolicies(Inventory data, List<Source> registry)
    {
        if (registry.Count == 0) return;
        try
        {
            const string query = "SELECT registryKey,valueName,valueType,value,GPOID FROM RSOP_RegistryPolicySetting WHERE precedence=1 AND deleted=FALSE";
            foreach (object row in QueryWmi(@"root\rsop\computer", query))
            {
                if (row == null) continue;
                string key = Field(row, "registryKey"), name = Field(row, "valueName");
                var source = registry.FirstOrDefault(s => s.Path.Equals(@"HKEY_LOCAL_MACHINE\" + key, StringComparison.OrdinalIgnoreCase));
                if (source == null || Property(row, "value") is not byte[] raw) continue;
                string gpo = Field(row, "GPOID");
                if (gpo.Length == 0 || gpo.StartsWith("Local", StringComparison.OrdinalIgnoreCase)) continue;
                string value = PolicyValue(name, Convert.ToInt32(Property(row, "valueType")), raw);
                if (value == "(hidden)" || !source.Values.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && v.Value == value)) continue;
                RoutePolicy(data, new(source.Title + " · " + name, source.Path + " · GPO " + gpo, [(name, value)], Section.Group));
            }
        }
        catch (Exception e)
        {
            data.MachineSources.Add(new("Group Policy lookup", @"root\rsop\computer", [("Verification unavailable", e.Message)]));
        }
    }

    static string PolicyValue(string name, int type, byte[] raw)
    {
        object value = type switch
        {
            1 or 2 or 7 => Encoding.Unicode.GetString(raw).TrimEnd('\0').Replace("\0", ", "),
            4 when raw.Length == 4 => BitConverter.ToInt32(raw),
            11 when raw.Length == 8 => BitConverter.ToInt64(raw),
            _ => raw
        };
        string text = TextValue(name, value);
        return text.Length == 0 ? "(empty)" : text;
    }
    static void Walk(Inventory data, string path, string title, int depth, List<Source>? registry = null)
    {
        try
        {
            using var k = Open(path); if (k == null) return;
            if (k.ValueCount > 0)
            {
                var source = ReadSource(k, title);
                if (registry != null) registry.Add(source);
                else
                {
                    string text = source.Path + " " + string.Join(' ', source.Values.Select(v => v.Name + " " + v.Value));
                    foreach (var item in data.Items.Values.Where(i => Matches(i, text))) item.Sources.Add(source);
                }
            }
            if (depth > 0) foreach (var sub in k.GetSubKeyNames())
            {
                if (sub is "FirewallRules" or "ConSecRules" or "AuthSets") continue;
                Walk(data, path + @"\" + sub, title + " · " + sub, depth - 1, registry);
            }
        }
        catch (Exception e)
        {
            data.MachineSources.Add(new(title, path, [("Read error", e.Message)]));
        }
    }
    internal static void RelatedRegistry(Inventory data)
    {
        foreach (var x in data.Items.Values)
        {
            if (x.IsDevice) continue;
            var id = x.Key.GuidText;
            if (x.IsConnection)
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
        var registry = new List<Source>();
        foreach (var path in Rules) Walk(data, path, Path.GetFileName(path), path == Firewall || path == DevicePolicy ? 1 : 4, registry);
        foreach (var source in registry)
            RoutePolicy(data, source with { Title = source.Title + " · policy registry values (origin unverified)" });
        ReadGroupPolicies(data, registry);
        string file = Path.Combine(Environment.SystemDirectory, @"GroupPolicy\Machine\Registry.pol");
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            foreach (var s in ParsePolicy(stream, file)) RoutePolicy(data, s);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception e) { data.MachineSources.Add(new("Local computer policy", file, [("Read error", e.Message)])); }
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
            if (name.StartsWith("**", StringComparison.Ordinal) || !Rules.Any(p => key.Equals(p, StringComparison.OrdinalIgnoreCase) || key.StartsWith(p + @"\", StringComparison.OrdinalIgnoreCase)) ||
                key.Contains(@"\FirewallRules", StringComparison.OrdinalIgnoreCase) || size > 1048576)
            {
                stream.Seek(size, SeekOrigin.Current); Expect(']'); continue;
            }
            byte[] raw = r.ReadBytes(size); Expect(']');
            if (!results.TryGetValue(key, out var s)) results[key] = s = new(Path.GetFileName(key), file + "  →  HKLM\\" + key, [], Section.Local);
            s.Values.Add((name, PolicyValue(name, type, raw)));
        }
        return results.Values;
    }
}
