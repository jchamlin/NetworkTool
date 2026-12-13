namespace NetworkTool;

sealed partial class Browser
{
    void Display()
    {
        var x = Current;
        heading.Text = x?.Name ?? (selected is Kind k ? k == Kind.Network ? "Networks" : "Network Adapters" : "Network");
        tips.SetToolTip(heading, heading.Text);
        status.Text = x == null ? "" : (x.Online ? "●  " : "") + x.Status;
        status.ForeColor = x?.Online == true ? Style.Green : Style.Faint;
        tabs.Visible = x != null;
        Switch(x == null ? 0 : view);
        Links.BeginUpdate();
        try
        {
            Links.Items.Clear();
            void Add(Item target, string date, string origin, string hint)
            {
                var row = new ListViewItem([target.Name, target.Status, date, origin], ImageFor(target)) { Tag = target.Key, ToolTipText = hint };
                row.UseItemStyleForSubItems = false; row.SubItems[0].ForeColor = Style.Accent;
                if (target.Online) row.SubItems[1].ForeColor = Style.Green;
                Links.Items.Add(row);
            }
            if (x != null)
            {
                subheading.Text = x.Adapter ? "Networks used by this adapter" : "Network adapters used on this network";
                Links.Columns[0].Text = x.Adapter ? "Network" : "Network adapter";
                Links.Columns[3].Text = "Source";
                foreach (var (item, use) in data.Related(x).OrderByDescending(r => r.Use.Current).ThenByDescending(r => r.Use.Seen))
                {
                    Add(item, use.When, use.Current ? "Live connection" : "Windows log",
                        "Open " + item.Name + "\n" + (use.Current ? "Currently connected\n" : "") + "Latest profile event: " + (use.Seen?.ToString("G") ?? "Unavailable"));
                    var row = Links.Items[Links.Items.Count - 1]; row.SubItems[1].Text = use.Current ? "Connected" : "Previous";
                    row.SubItems[1].ForeColor = use.Current ? Style.Green : Style.Text;
                }
                empty.Text = "No matching adapter and network IDs in the current connections or retained Windows events.";
            }
            else
            {
                subheading.Text = "Inventory"; Links.Columns[0].Text = "Name"; Links.Columns[3].Text = "Visibility";
                foreach (var i in data.Sorted(selected as Kind?).Where(Matches))
                    Add(i, i.Online ? "Now" : Usage.Format(data.Latest(i)), i.Visibility, i.Detail);
                empty.Text = "No matching items.";
            }
            count.Text = Links.Items.Count == 1 ? "1 item" : Links.Items.Count + " items";
            Links.Visible = Links.Items.Count > 0; empty.Visible = !Links.Visible;
        }
        finally { Links.EndUpdate(); }
        clock.Text = "Refreshed " + data.ReadTime.ToString("T");
        foot.Text = data.Warnings.Count == 0 ? $"{data.Sorted(Kind.Adapter).Count()} adapters    ·    {data.Sorted(Kind.Network).Count()} networks    ·    {data.Links.Count} associations" :
            $"⚠  {data.Warnings.Count} read warning(s)   ·   Click to review";
        tips.SetToolTip(foot, data.Warnings.Count == 0 ? "Last used is the latest observed association. Older Windows events may have expired." : string.Join("\n", data.Warnings));
        Fit(); Actions();
    }
    internal void Switch(int index)
    {
        view = index;
        for (int i = 0; i < views.Length; i++) { views[i].Checked = i == view; views[i].ForeColor = i == view ? SystemColors.HighlightText : Style.Text; }
        explanation.Visible = view == 0 && Current is Item q && q.Visibility is not ("Visible" or "Connected");
        if (explanation.Visible && Current is Item info)
        {
            explanation.Text = info.Visibility + "  ·  " + info.Why;
            explanation.ForeColor = Style.Accent;
            tips.SetToolTip(explanation, info.Why);
            FitExplanation();
        }
        sourcePanel.Visible = view != 0;
        Details.BeginUpdate();
        try
        {
            Details.Items.Clear(); Details.Columns[0].Text = view == 0 ? "Property" : "Value name";
            source.Items.Clear();
            var x = Current;
            if (view == 0)
            {
                if (x != null) Overview(x);
                else
                {
                    Row("Computer", Environment.MachineName);
                    Row("Network adapters", data.Sorted(Kind.Adapter).Count().ToString());
                    Row("Saved networks", data.Sorted(Kind.Network).Count().ToString());
                    Row("Connected networks", string.Join(", ", data.Sorted(Kind.Network).Where(n => n.Online).Select(n => n.Name)));
                    Row("Hidden adapters", data.Sorted(Kind.Adapter).Count(a => a.Visibility == "Hidden").ToString());
                    Row("History", "Latest observed network and adapter pair in Windows event 20002.");
                    Row("Refresh", "F5 reads Windows and the registry again.");
                }
            }
            else if (x != null)
            {
                source.DisplayMember = nameof(Source.Title);
                foreach (var s in x.Sources.Where(v => (int)v.Section == view - 1)) source.Items.Add(s);
                source.Enabled = source.Items.Count != 0;
                if (source.Enabled) source.SelectedIndex = 0;
                else
                {
                    path.Text = view switch { 2 => "Local computer · Machine\\Registry.pol", 3 => @"Computer · HKLM\SOFTWARE\Policies", _ => "Registry" };
                    tips.SetToolTip(path, path.Text);
                    Row("Result", "No matching settings found in the sources checked.");
                }
            }
        }
        finally { Details.EndUpdate(); Fit(); }
    }
    void ShowSource(Source s)
    {
        Details.BeginUpdate();
        try
        {
            Details.Items.Clear(); path.Text = s.Path;
            tips.SetToolTip(path, s.Path + "\nClick to copy the path.");
            if (view == 3) Row("Scope", "Applied machine policy. Local and domain settings may be combined.");
            foreach (var (name, value) in s.Values) Row(name, value);
        }
        finally { Details.EndUpdate(); Fit(); }
    }
    void Row(string name, string value)
    {
        if (value.Length == 0) return;
        var row = new ListViewItem([name, value]) { UseItemStyleForSubItems = false, ToolTipText = name + "\n" + value };
        row.SubItems[0].ForeColor = Style.Faint;
        Details.Items.Add(row);
    }
    void Overview(Item x)
    {
        Row(x.Adapter ? "Device" : "Category", x.Detail);
        Row("Windows visibility", x.Visibility);
        if (!explanation.Visible) Row("Reason", x.Why);
        if (x.Adapter)
        {
            Row("Network Connections", x.ShellListed switch { true => "Listed · Alt+Enter opens Properties", false => "Not listed", _ => "Unknown" });
            Row("Windows hidden flag", x.Hidden?.ToString() ?? "Unknown");
            if (x.Flags != null) Row("Driver characteristics", $"0x{x.Flags:X}" + ((x.Flags & 8) != 0 ? " · NCF_HIDDEN" : ""));
            if (!x.CanRename) Row("Edit and rename", "Unavailable · no registered connection alias.");
            if (!x.CanDelete) Row("Uninstall", "Unavailable · no matching Plug and Play device instance.");
            Row("Last used", x.Online ? "Now" : Usage.Format(data.Latest(x)));
            Row("Adapter type", string.Join(" · ", new[] { x.Role, x.Type }.Where(s => s != "")));
            Row("MAC address", x.Mac); Row("Link speed", x.Rate);
            Row("IP addresses", x.Address); Row("Default gateway", x.Gateway); Row("DNS servers", x.Dns);
            Row("Driver version", x.Driver); Row("Interface ID", x.Key.GuidText); Row("Device instance", x.Device);
        }
        else
        {
            Row("Created", Usage.Format(x.Created)); Row("Last connected", Usage.Format(x.Last));
            foreach (string hint in x.WifiNotes) Row("Wi-Fi visibility", hint);
            foreach (var sig in x.Signatures)
            {
                Row("Gateway MAC", sig.Gateway); Row("DNS suffix", sig.Suffix); Row("Original label", sig.First);
            }
            Row("Description", x.Description); Row("Name source type", x.Type); Row("Profile ID", x.Key.GuidText);
            Row("Network List Manager", x.NlmListed switch { true => "Listed", false => "Not listed", _ => "Unknown" });
        }
        Row("History", "Current links and retained Windows network profile events.");
    }
    internal async void Reload(Func<string>? mutation = null, Key? old = null, Change? expected = null)
    {
        if (busy) return;
        busy = true; UseWaitCursor = true; commands.Enabled = columns.Enabled = false;
        foot.Text = mutation == null ? "Reading Windows network profiles and adapters…" : "Applying change…";
        string result = ""; Exception? issue = null;
        try
        {
            if (mutation != null) try { result = await Task.Run(mutation); } catch (Exception e) { issue = e; }
            var fresh = await Task.Run(store.Read);
            var target = selected;
            if (nodes.Count == 0) target = fresh.Sorted(Kind.Network).FirstOrDefault()?.Key as object ?? "Network";
            if (target is Key key && !fresh.Items.ContainsKey(key)) target = key.Kind;
            data = fresh;
            if (old is Key check && issue == null)
            {
                if (expected == null && data.Items.ContainsKey(check)) result += "\n\nWindows still lists the item. Recheck after a refresh or restart.";
                if (expected != null)
                {
                    if (!data.Items.TryGetValue(check, out var actual) || actual.Name != expected.Name || actual.Description != expected.Description ||
                        actual.Category != expected.Category || actual.Disabled != expected.Disabled)
                        issue = new InvalidOperationException("The refreshed record differs from the requested change. Check the current details and any applied policy.");
                    if (actual != null && !Matches(actual)) { building = true; search.Clear(); building = false; }
                }
            }
            columns.Enabled = true;
            Build(target);
        }
        catch (Exception e) { issue = new InvalidOperationException((issue != null ? issue.Message + "\n" : "") + "Could not refresh. " + e.Message); foot.Text = "Refresh failed. Press F5 to retry."; }
        finally { busy = false; UseWaitCursor = false; commands.Enabled = columns.Enabled = true; Actions(); Tree.Focus(); }
        if (issue != null) Error(issue);
        else if (result != "") MessageBox.Show(this, result, "Network Tool", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
    void Rename()
    {
        if (busy || Current?.CanRename != true) return; Tree.Focus(); Tree.SelectedNode!.BeginEdit();
    }
    void Edit()
    {
        if (busy || Current is not Item x || !x.CanRename) return;
        using var dialog = new Editor(x);
        if (dialog.ShowDialog(this) == DialogResult.OK) Apply(x, dialog.Result);
    }
    void Apply(Item x, Change change)
    {
        try
        {
            change = change with { Name = Inventory.Validate(x, change.Name, data) };
            if (change == new Change(x.Name, x.Description, x.Category, x.Disabled)) return;
            if (change.Disabled && !x.Disabled && !Confirm("Disable " + x.Name + "?", "Connections using this adapter will be interrupted.")) return;
            if (change.Category != x.Category && !Confirm("Change the network category?", "Windows will apply the " + (change.Category == 1 ? "Private" : "Public") + " firewall settings to " + x.Name + ".")) return;
            Reload(() => { store.Update(x, change); return ""; }, x.Key, change);
        }
        catch (Exception e) { Error(e); }
    }
    static string DeleteText(Item x) => (x.Online ? "This item is connected. Connectivity may be interrupted.\n\n" : "") +
        (x.Adapter ? "Windows will uninstall this device instance:\n" + x.Hardware + "\n" + x.Device +
        "\n\nThe driver package stays installed. Windows may rediscover the adapter. Any custom settings may be lost." :
        "Remove this Windows network profile and " + x.Signatures.Count + " matching signature(s)?\n" + x.Key.GuidText +
        "\n\nA registry backup will be saved in your local Network Tool folder. Wi-Fi credentials are kept. Windows may recreate the profile with default settings.");
    bool Confirm(string question, string detail) => MessageBox.Show(this, detail, question, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
        MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    void Delete()
    {
        if (busy || Current is not Item x || !x.CanDelete) return;
        if (Confirm((x.Adapter ? "Uninstall adapter “" : "Delete network “") + x.Name + "”?", DeleteText(x)))
            Reload(() => store.Delete(x), x.Key);
    }
    void Properties()
    {
        if (busy || Current is not Item x || !x.HasProperties || store is not WindowsStore) return;
        try { WindowsStore.Properties(x); foot.Text = "Press F5 after closing Windows Properties to see changes."; }
        catch (Exception e) { Error(e); }
    }
}
