namespace NetworkTool;

enum Kind { Connection, Network, Adapter }
record struct Key(Kind Kind, Guid Id)
{
    // Persist a stable tree key without writing hardware instance paths to layout.json.
    // Device Manager operations always use the original instance ID.
    public static Key ForDevice(string instance) => new(Kind.Adapter, new Guid(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(instance.ToUpperInvariant())).AsSpan(0, 16)));
    public string GuidText => Id.ToString("B").ToUpperInvariant();
}
record Signature(string Path, string Gateway, string Suffix, string First);
enum Section { Registry, Local, Group }
record Source(string Title, string Path, List<(string Name, string Value)> Values, Section Section = Section.Registry);
sealed class Item(Key key, string name)
{
    public List<Source> Sources = new();
    public List<string> WifiNotes = new();
    public Key Key { get; } = key;
    public string Name = name;
    public bool Vpn;
    public readonly List<(string Name, string Value)> VpnFields = [];
    public string[] VpnNames = [];
    public string TreeName => VpnNames is [var vpn] ? vpn : Name;
    public string DisplayName => VpnNames is [var vpn] && vpn != Name ? $"{vpn}  ·  profile “{Name}”" : Name;
    public DeviceInfo? Pnp;
    public bool IsDevice => Key.Kind == Kind.Adapter;
    public string KindName => IsDevice ? "Adapter" : IsConnection ? "Connection" : "Profile";
    public bool IsConnection => Key.Kind == Kind.Connection;
    public string Hardware = "", Device = "", Mac = "", Driver = "", Address = "", Gateway = "", Dns = "", Rate = "", State = "", Type = "", Description = "";
    public int Category = -1;
    public DateTime? Created, Last;
    public bool Online, Disabled, Installed, HasAlias;
    public string Manufacturer = "", DuplexRate = "";
    public readonly List<(string Name, string Value)> Connection = new(), AdditionalFields = new();
    public bool Connected => IsConnection && Online && !Disabled;
    public int? WifiSignal;
    public bool ConnectedWifi => Connected && Type == "Wi-Fi";
    public byte[]? ShellIcon;
    public ConnectionAction[] Menu = [];
    public bool UsesFreshMenu;
    public bool AdminKnown, Present;
    public bool CanToggle => IsConnection && !Vpn && HasAlias && AdminKnown && Present;
    public string AdminState => Disabled ? "Disabled" : AdminKnown ? "Enabled" : "Unknown";
    public bool? ShellListed, Hidden, NlmListed;
    public int? Flags;
    public string Visibility = "", Why = "", Role = "";
    public bool HasProperties => IsConnection && ShellListed == true && (Vpn || HasAlias);
    public List<Signature> Signatures = new();
    public string Status => IsDevice ? State : IsConnection && Disabled ? "Disabled" : Online ? "Connected" : IsConnection ? State : "Saved";
    public string CategoryName => Category switch { 0 => "Public", 1 => "Private", 2 => "Domain", _ => "Unknown" };
    public string Detail => IsDevice ? Device : IsConnection ? Hardware : CategoryName + " network";
    public bool CanRename => !IsDevice && (Vpn ? ShellListed == true : !IsConnection || HasAlias);
    public bool CanDelete => !IsDevice && !Vpn && (!IsConnection || Device != "");
}
record Pair(Guid Profile, Guid Adapter);
sealed class Usage
{
    public DateTime? Direct, Inferred;
    public DateTime? Seen => Inferred is DateTime t && (Direct == null || t > Direct) ? t : Direct;
    public string Evidence => Current ? "Live" : Direct == null ? "Inferred" : Inferred == null ? "Both IDs" : "Both IDs + inferred";
    public bool Current;
    public string When => Current ? "Now" : Format(Seen);
    public static string Format(DateTime? date) => date?.ToString("g") ?? "Unknown";
}
sealed partial class Inventory
{
    public Dictionary<Key, Item> Items = new();
    public Dictionary<Pair, Usage> Links = new();
    public List<HistoryEntry> History = new();
    public readonly List<Source> MachineSources = [];
    public List<string> Warnings = new();
    public DateTime ReadTime = DateTime.Now;
    public bool LiveKnown;
    public void Link(Guid profile, Guid adapter, DateTime? seen, bool current = false, bool inferred = false)
    {
        var n = new Key(Kind.Network, profile);
        var a = new Key(Kind.Connection, adapter);
        if (!Items.ContainsKey(n) || !Items.ContainsKey(a)) return;
        var key = new Pair(profile, adapter);
        if (!Links.TryGetValue(key, out var use)) Links[key] = use = new Usage();
        if (seen is DateTime date)
        {
            if (inferred) { if (use.Inferred == null || date > use.Inferred) use.Inferred = date; }
            else if (use.Direct == null || date > use.Direct) use.Direct = date;
        }
        if (current) { use.Current = true; Items[n].Online = true; Items[a].Online = true; }
    }
    public IEnumerable<(Item Target, Usage Use)> Related(Item item)
    {
        if (item.IsDevice) yield break;
        foreach (var (pair, use) in Links)
        {
            if (item.Key.Id != (item.IsConnection ? pair.Adapter : pair.Profile)) continue;
            var target = item.IsConnection ? new Key(Kind.Network, pair.Profile) : new Key(Kind.Connection, pair.Adapter);
            if (Items.TryGetValue(target, out var other)) yield return (other, use);
        }
    }
    public DateTime? Latest(Item item) => item.IsConnection ? Related(item).Select(r => r.Use.Seen).Max() : item.Last;
    public IEnumerable<Item> Sorted(Kind? kind = null) => Items.Values.Where(x => kind == null || x.Key.Kind == kind)
        .OrderByDescending(x => x.Online).ThenByDescending(x => x.Installed).ThenBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase);
    public static string Validate(Item item, string proposed, Inventory current)
    {
        if (item.IsDevice) throw new ArgumentException("Rename the network connection instead.");
        var name = proposed.Trim();
        if (name.Length == 0 || name.Length > (item.IsConnection ? 256 : 128) ||
           name.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c)))
            throw new ArgumentException("Enter a valid name without control characters or \\ / : * ? \" < > |.");
        if (!name.Equals(item.Name, StringComparison.OrdinalIgnoreCase) &&
           current.Items.Values.Any(x => x.Key.Kind == item.Key.Kind && x.Key != item.Key && name.Equals(x.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("That name is already in use. Rename the other entry first.");
        return name;
    }
}
record Change(string Name, string Description, int Category, bool Disabled);
interface IStore
{
    Inventory Read();
    Inventory ReadChanges() => Read();
    void Update(Item old, Change change);
    string Delete(Item item);
}
