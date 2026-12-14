using System.Xml;

namespace NetworkTool;

sealed partial class WindowsStore
{
    // A Wi-Fi profile has its own identity. Only the folder ID identifies an adapter.
    // For NetworkList, a matching SSID is a hint, never a dated connection.
    internal static (string Name, string Ssid, bool? Hidden) WifiHeader(Stream stream)
    {
        using var r = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1048576
        });
        string name = "", ssid = ""; bool? hidden = null;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            if (r.LocalName is "MSM" or "security" or "sharedKey" or "keyMaterial") break;
            if (r.LocalName == "name" && r.Depth == 1) name = r.ReadString();
            if (r.LocalName == "name" && r.Depth == 3 && ssid == "") ssid = r.ReadString();
            if (r.LocalName == "nonBroadcast" && r.Depth == 2 && bool.TryParse(r.ReadString(), out bool b)) hidden = b;
        }
        return (name, ssid, hidden);
    }
    static void Wireless(Inventory data)
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Wlansvc\Profiles\Interfaces");
        foreach (var a in data.Items.Values.Where(i => i.IsConnection))
        {
            string dir = Path.Combine(root, a.Key.GuidText);
            try
            {
                foreach (string path in Directory.EnumerateFiles(dir, "*.xml"))
                {
                    if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out _)) continue;
                    using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var wifi = WifiHeader(file);
                    if (wifi.Ssid.Length == 0) continue;
                    string state = wifi.Hidden switch { true => "Yes · Windows can connect when the SSID is not broadcast.", false => "No · This profile expects a broadcast SSID.", _ => "Not specified" };
                    var section = new Source("Wi-Fi · " + wifi.Ssid, path, [("Wi-Fi profile", wifi.Name), ("SSID", wifi.Ssid), ("Non-broadcast", state), ("Adapter", a.Name)]);
                    a.Sources.Add(section);
                    foreach (var n in data.Sorted(Kind.Network))
                    {
                        bool same = n.Name == wifi.Ssid;
                        bool related = data.Links.ContainsKey(new Pair(n.Key.Id, a.Key.Id));
                        if (!same && !(related && n.Name.StartsWith(wifi.Ssid + " ", StringComparison.Ordinal) && int.TryParse(n.Name[(wifi.Ssid.Length + 1)..], out _))) continue;
                        n.Sources.Add(new("Possible Wi-Fi match · " + wifi.Ssid, path, [("Match", same ? "Same name only. Different Windows profile stores." : "Similar name and same adapter. SSID association unconfirmed."), .. section.Values]));
                        n.WifiNotes.Add(wifi.Ssid + " · " + (wifi.Hidden switch { true => "configured for a hidden SSID", false => "expects a broadcast SSID", _ => "broadcast setting unspecified" }) + " (possible match)");
                    }
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) { data.Warnings.Add(a.Name + " wireless metadata: " + e.Message); }
        }
    }
}
