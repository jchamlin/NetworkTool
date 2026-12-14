using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace NetworkTool;

// Keep category assignments separate from profile state changes. Only the
// former normally carry both GUIDs in a single NetworkProfile event.
record ProfileEvent(int Id, long Record, DateTime Time, Guid Profile, Guid Adapter,
    int? Process, int? Thread, string Name = "", string Category = "", bool Success = true);

record HistoryEntry(ProfileEvent Event, Guid Adapter, string Evidence, string Reason)
{
    public string Action => Event.Id switch
    {
        10000 => "Connected",
        10001 => "Disconnected",
        _ => Event.Category switch { "0" => "Public", "1" => "Private", "2" => "Domain", _ => "Category set" }
    };
    public bool Matches(Item item) => !item.IsDevice && item.Key.Id == (item.IsConnection ? Adapter : Event.Profile);
}

sealed class ProfileHistory(Inventory data)
{
    static readonly Guid Unidentified = new("ffffffff-ffff-ffff-ffff-ffffffffffff");
    readonly Dictionary<Guid, HistoryEntry?> open = new();
    ProfileEvent? identified;
    ProfileEvent? category;

    public void Read()
    {
        var query = new EventLogQuery("Microsoft-Windows-NetworkProfile/Operational", PathType.LogName,
            "*[System[EventID=4002 or EventID=10000 or EventID=10001 or EventID=20002]]");
        using var reader = new EventLogReader(query);
        while (true)
        {
            using var ev = reader.ReadEvent();
            if (ev == null) break;
            if (ev.TimeCreated is not DateTime time || ev.RecordId is not long record) continue;
            var fields = XDocument.Parse(ev.ToXml()).Descendants().Where(v => v.Name.LocalName == "Data").ToArray();
            string Get(string name) => fields.FirstOrDefault(v => (string?)v.Attribute("Name") == name)?.Value ?? "";
            Guid.TryParse(Get(ev.Id == 20002 ? "ProfileGuid" : "Guid"), out var profile);
            Guid.TryParse(Get("InterfaceGuid"), out var adapter);
            bool ok = ev.Id switch
            {
                4002 => Get("CurrentOrNextState") == "1",
                20002 => Get("ErrorCodev4") == "0" || Get("ErrorCodev6") == "0",
                _ => true
            };
            Accept(new(ev.Id, record, time, profile, adapter, ev.ProcessId, ev.ThreadId, Get("Name"), Get("Category"), ok));
        }
    }

    // Consume in record order. Require adjacent records, the same Windows
    // worker and a short interval. Never join on a name or time alone.
    internal void Accept(ProfileEvent e)
    {
        if (e.Id == 4002)
        {
            identified = e.Success && e.Adapter != Guid.Empty ? e : null;
            category = null;
            return;
        }
        if (e.Id == 20002)
        {
            category = e;
            if (e.Success && Valid(e.Profile) && e.Adapter != Guid.Empty)
            {
                data.Link(e.Profile, e.Adapter, e.Time);
                data.History.Add(new(e, e.Adapter, "Both IDs", "Windows recorded both IDs when applying the network category."));
            }
            return;
        }

        var start = identified;
        var assignment = category;
        identified = category = null;
        if (!Valid(e.Profile)) return;
        var adapter = e.Adapter;
        string reason = "Windows recorded both IDs in this event.";
        if (e.Id == 10000 && adapter == Guid.Empty && start != null &&
            start.Thread != null && start.Thread == e.Thread && start.Process != null && start.Process == e.Process &&
            (e.Time - start.Time).TotalMilliseconds is >= 0 and <= 100 &&
            (assignment == null ? e.Record == start.Record + 1 :
                assignment.Success && assignment.Profile == e.Profile && assignment.Adapter == start.Adapter &&
                assignment.Record == start.Record + 1 && e.Record == assignment.Record + 1))
        {
            adapter = start.Adapter;
            reason = $"Identification event 4002 (record {start.Record}) on the same thread preceded this connection by {(e.Time - start.Time).TotalMilliseconds:0.#} ms.";
        }
        if (e.Id == 10001 && open.Remove(e.Profile, out var connection) &&
            adapter == Guid.Empty && connection != null && connection.Event.Time <= e.Time)
        {
            adapter = connection.Adapter;
            reason = $"Paired with connection record {connection.Event.Record} for this profile. " + connection.Reason;
        }

        string evidence = adapter == Guid.Empty ? "Profile only" : e.Adapter == Guid.Empty ? "Inferred" : "Both IDs";
        if (adapter == Guid.Empty) reason = "No unambiguous adapter match in retained events.";
        var row = new HistoryEntry(e, adapter, evidence, reason);
        data.History.Add(row);
        if (e.Id == 10000)
        {
            if (!open.TryAdd(e.Profile, row)) open[e.Profile] = null;
            if (adapter != Guid.Empty) data.Link(e.Profile, adapter, e.Time, inferred: e.Adapter == Guid.Empty);
        }
    }
    static bool Valid(Guid profile) => profile != Guid.Empty && profile != Unidentified;
}
