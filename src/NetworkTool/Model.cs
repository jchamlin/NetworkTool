namespace NetworkTool;

enum Kind { Adapter, Network }
record struct Key(Kind Kind, Guid Id)
{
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
    public bool Adapter => Key.Kind == Kind.Adapter;
    public string Hardware = "", Device = "", Mac = "", Driver = "", Address = "", Gateway = "", Dns = "", Rate = "", State = "", Type = "", Description = "";
    public int Category = -1;
    public DateTime? Created, Last;
    public bool Online, Disabled, Installed, HasAlias;
    public bool? ShellListed, Hidden, NlmListed;
    public int? Flags;
    public string Visibility = "", Why = "", Role = "";
    public bool HasProperties => Adapter && ShellListed == true && HasAlias;
    public List<Signature> Signatures = new();
    public string Status => Online ? "Connected" : Adapter ? State : "Saved";
    public string CategoryName => Category switch { 0 => "Public", 1 => "Private", 2 => "Domain", _ => "Unknown" };
    public string Detail => Adapter ? Hardware : CategoryName + " network";
    public bool CanRename => !Adapter || HasAlias;
    public bool CanDelete => !Adapter || Device != "";
}
record Pair(Guid Profile, Guid Adapter);
sealed class Usage
{
    public DateTime? Seen;
    public bool Current;
    public string When => Current ? "Now" : Format(Seen);
    public static string Format(DateTime? date) => date?.ToString("g") ?? "Unknown";
}
sealed class Inventory
{
    public Dictionary<Key, Item> Items = new();
    public Dictionary<Pair, Usage> Links = new();
    public List<string> Warnings = new();
    public DateTime ReadTime = DateTime.Now;
    public bool LiveKnown;
    public void Link(Guid profile, Guid adapter, DateTime? seen, bool current = false)
    {
        var n = new Key(Kind.Network, profile);
        var a = new Key(Kind.Adapter, adapter);
        if (!Items.ContainsKey(n) || !Items.ContainsKey(a)) return;
        var key = new Pair(profile, adapter);
        if (!Links.TryGetValue(key, out var use)) Links[key] = use = new Usage();
        if (seen.HasValue && (!use.Seen.HasValue || seen > use.Seen)) use.Seen = seen;
        if (current) { use.Current = true; Items[n].Online = true; Items[a].Online = true; }
    }
    public IEnumerable<(Item Target, Usage Use)> Related(Item item)
    {
        foreach (var (pair, use) in Links)
        {
            if (item.Key.Id != (item.Adapter ? pair.Adapter : pair.Profile)) continue;
            var target = item.Adapter ? new Key(Kind.Network, pair.Profile) : new Key(Kind.Adapter, pair.Adapter);
            if (Items.TryGetValue(target, out var other)) yield return (other, use);
        }
    }
    public DateTime? Latest(Item item) => item.Adapter ? Related(item).Select(r => r.Use.Seen).Max() : item.Last;
    public IEnumerable<Item> Sorted(Kind? kind = null) => Items.Values.Where(x => kind == null || x.Key.Kind == kind)
        .OrderByDescending(x => x.Online).ThenByDescending(x => x.Installed).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase);
    public static string Validate(Item item, string proposed, Inventory current)
    {
        var name = proposed.Trim();
        if (name.Length == 0 || name.Length > (item.Adapter ? 256 : 128) ||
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
    void Update(Item old, Change change);
    string Delete(Item item);
}
