using System.Globalization;

namespace NetworkTool;

sealed partial class Browser
{
    internal readonly ComboBox historySource = new ThemeCombo
    {
        Dock = DockStyle.Right, Width = 153, DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = "Event source", Visible = false
    };
    bool DeviceEventsOnly => Current?.IsDevice == true && historySource.SelectedIndex == 1;

    record HistoryRow(DateTime Time, int Id, long Record, string Source, string Action,
        string Target, string Evidence, string Detail);

    void ShowHistory(Item item)
    {
        string[] headers = ["Local time", "Event ID", "Source", "Event",
            item.IsDevice ? "Connection / profile" : item.IsConnection ? "Profile" : "Connection", "Evidence"];
        while (Details.Columns.Count < headers.Length) Details.Columns.Add("");
        for (int i = 0; i < headers.Length; i++) Details.Columns[i].Text = headers[i];

        var rows = new List<HistoryRow>();
        string note = "";
        int deviceCount = 0;
        HashSet<Guid>? connections = null;
        if (item.IsDevice)
        {
            // A compatible VPN miniport isn't evidence of a session.
            connections = data.Relationships(item).Where(r => r.Target.IsConnection && !r.Target.Vpn)
                .Select(r => r.Target.Key.Id).ToHashSet();
            if (!devicePages.TryGetValue((item.Key, DeviceEvents), out var events))
                note = "Reading Plug and Play events…";
            else foreach (var entry in events)
            {
                if (entry.Event is not DeviceEvent e)
                {
                    if (entry.Name == "Unavailable") note = "Plug and Play events unavailable · " + entry.Value;
                    continue;
                }
                string message = item.Device.Length == 0 ? entry.Value :
                    entry.Value.Replace(item.Device, "", StringComparison.OrdinalIgnoreCase);
                string action = message.Replace("  ", " ").Split(". ", 2)[0].TrimEnd('.');
                rows.Add(new(e.Time, e.Id, e.Record, entry.Name, action, "—", "Device ID",
                    $"Adapter: {item.Name}\nDevice ID: {item.Device}\n{entry.Value}"));
            }
            deviceCount = rows.Count;
        }

        int connected = 0, disconnected = 0, category = 0;
        foreach (var h in data.History)
        {
            if (!(connections?.Contains(h.Adapter) ?? h.Matches(item))) continue;
            var e = h.Event;
            if (e.Id == 10000) connected++;
            if (e.Id == 10001) disconnected++;
            if (e.Id == 20002) category++;
            string profile = data.Items.GetValueOrDefault(new(Kind.Network, e.Profile))?.Name ?? e.Name;
            string connection = data.Items.GetValueOrDefault(new(Kind.Connection, h.Adapter))?.Name ??
                (h.Adapter == Guid.Empty ? "Unknown" : h.Adapter.ToString("B"));
            string target = item.IsDevice ? connection + " → " + profile : item.IsConnection ? profile : connection;
            string detail = $"Profile: {profile} {e.Profile:B}\n" +
                (e.Name.Length != 0 && e.Name != profile ? $"Name at the time: {e.Name}\n" : "") +
                $"Connection: {connection}" + (h.Adapter != Guid.Empty ? $" {h.Adapter:B}" : "") +
                $"\n{h.Evidence} · {h.Reason}";
            rows.Add(new(e.Time, e.Id, e.Record, "NetworkProfile", h.Action, target, h.Evidence, detail));
        }

        string filter = deviceFilter.Text.Trim();
        bool bySource = item.IsDevice && historySource.SelectedIndex > 0;
        foreach (var row in rows.OrderByDescending(r => r.Time).ThenByDescending(r => r.Record))
        {
            if (bySource && row.Source != historySource.Text) continue;
            string time = row.Time.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
            string hint = $"{time}   {row.Source} · {row.Id}   Record {row.Record}\n{row.Action}\n{row.Detail}";
            if (!hint.Contains(filter, StringComparison.CurrentCultureIgnoreCase) &&
                !row.Target.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
            var line = new ListViewItem([time[..23], row.Id.ToString(CultureInfo.InvariantCulture),
                row.Source, row.Action, row.Target, row.Evidence])
                { ToolTipText = hint, UseItemStyleForSubItems = false };
            line.SubItems[0].ForeColor = Style.Faint;
            Details.Items.Add(line);
        }
        string summary = rows.Count == 0 ? "No matching events found." :
            (item.IsDevice ? $"Device events {deviceCount}  ·  " : "") +
            $"Connected {connected}  ·  Disconnected {disconnected}  ·  Category set {category}";
        if (filter.Length != 0 || bySource) summary = $"Showing {Details.Items.Count} of {rows.Count} events";
        explanation.Text = rows.Count == 0 && note != "" ? note : summary + (note != "" ? "\n" + note : "");
        explanation.Visible = true;
        explanation.ForeColor = Style.Accent;
        tips.SetToolTip(explanation, "Both IDs means Windows recorded the connection and profile together. Inferred matches use related records. Hover or press Ctrl+C for the full timestamp and evidence.");
        FitExplanation();
    }
}
