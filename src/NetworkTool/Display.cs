namespace NetworkTool;

sealed partial class Browser
{
    int rootTab;
    bool AtRoot => selected is string;
    List<Source> VisibleSources => Current?.Sources ?? (AtRoot ? data.MachineSources : []);
    internal bool HasTab(int index) => views[index].Available;

    void Display()
    {
        var x = Current;
        heading.Text = x?.DisplayName ?? (selected is Kind k ? FolderName(k) : "Network");
        tips.SetToolTip(heading, heading.Text);
        status.Text = x == null ? "" : (x.Online ? "●  " : "") + x.Status;
        status.ForeColor = x?.Online == true ? Style.Green : Style.Faint;
        tabs.Visible = x != null || AtRoot;
        views[1].Available = x != null || AtRoot;
        views[2].Available = VisibleSources.Any(s => s.Section == Section.Local && s.Values.Count != 0);
        views[3].Available = VisibleSources.Any(s => s.Section == Section.Group && s.Values.Count != 0);
        views[ConnectionView].Available = x?.IsConnection == true;
        views[ConnectionView].Enabled = x?.Connected == true;
        views[ConnectionView].ToolTipText = x?.Connected == true ? "Current connection properties" : "Available when connected";
        views[HistoryView].Available = x != null;
        for (int i = 6; i < views.Length; i++) views[i].Available = i != DeviceEvents && x?.IsDevice == true;
        ShowTab(x == null ? (AtRoot ? rootTab : 0) : x.IsDevice ? deviceTab : x.IsConnection ? adapterTab : networkTab);
        Links.BeginUpdate();
        try
        {
            Links.Items.Clear();
            void Add(Relationship link)
            {
                var target = link.Target;
                var row = new ListViewItem([target.DisplayName, link.Status, link.When, link.Evidence, target.KindName], ImageFor(target))
                {
                    Tag = target.Key, ToolTipText = $"Open {target.DisplayName}\n{link.Evidence}\n{link.Hint}"
                };
                row.UseItemStyleForSubItems = false;
                row.SubItems[0].ForeColor = Style.Accent;
                if (link.Status == "Connected") row.SubItems[1].ForeColor = Style.Green;
                Links.Items.Add(row);
            }
            Links.Columns[3].Text = x == null ? "Visibility" : "Evidence";
            if (x != null)
            {
                subheading.Text = x.Key.Kind switch
                {
                    Kind.Adapter => "Related connections and profiles",
                    Kind.Connection => "Related adapters and profiles",
                    _ => "Related connections and adapters"
                };
                foreach (var link in data.Relationships(x)) Add(link);
                empty.Text = "No matching relationships found.";
            }
            else
            {
                subheading.Text = "Inventory";
                foreach (var i in data.Sorted(selected as Kind?).Where(Matches))
                    Add(new(i, i.Status, i.IsDevice ? "—" : i.Online ? "Now" : Usage.Format(data.Latest(i)), i.Visibility, i.Detail));
                empty.Text = "No matching items.";
            }
            count.Text = Links.Items.Count == 1 ? "1 item" : Links.Items.Count + " items";
            Links.Visible = Links.Items.Count > 0; empty.Visible = Links.Items.Count == 0;
        }
        finally { Links.EndUpdate(); }
        clock.Text = "Refreshed " + data.ReadTime.ToString("T");
        foot.Text = data.Warnings.Count == 0 ? $"{data.Sorted(Kind.Adapter).Count()} adapters    ·    {data.Sorted(Kind.Connection).Count()} connections    ·    {data.Sorted(Kind.Network).Count()} profiles" :
            $"⚠  {data.Warnings.Count} read warning(s)   ·   Click to review";
        tips.SetToolTip(foot, data.Warnings.Count == 0 ? "Last seen includes category assignments and inferred connections. History shows the evidence for each event." : string.Join("\n", data.Warnings));
        Fit(); Actions();
    }
    internal void Switch(int index)
    {
        if (index < 0 || index >= views.Length || !views[index].Available || !views[index].Enabled) return;
        if (AtRoot) rootTab = index;
        else if (Current is not Item item) return;
        else if (item.IsDevice) deviceTab = index;
        else if (item.IsConnection) adapterTab = index;
        else networkTab = index;
        ShowTab(index);
    }

    // Visiting folders or falling back to Overview must not replace a user's choice.
    void ShowTab(int index)
    {
        view = index >= 0 && index < views.Length && views[index].Available && views[index].Enabled ? index : 0;
        for (int i = 0; i < views.Length; i++) { views[i].Checked = i == view; views[i].ForeColor = i == view ? SystemColors.HighlightText : Style.Text; }
        // Control.Visible also reflects parent visibility during the first load.
        bool explain = view == 0 && Current is Item q && q.Visibility is not ("Visible" or "Connected");
        explanation.Visible = explain;
        if (explain && Current is Item info)
        {
            explanation.Text = info.Visibility + "  ·  " + info.Why;
            explanation.ForeColor = Style.Accent;
            tips.SetToolTip(explanation, info.Why);
            FitExplanation();
        }
        bool filter = view >= 6 || view == HistoryView;
        historySource.Visible = view == HistoryView && Current?.IsDevice == true;
        deviceFilterPanel.Visible = filter;
        deviceFilter.PlaceholderText = view == HistoryView ? "Filter events" : "Filter properties or values";
        deviceFilter.AccessibleName = deviceFilter.PlaceholderText;
        if (filter) deviceFilterPanel.Parent?.Controls.SetChildIndex(deviceFilterPanel, 1);
        deviceRows = null;
        if (lastDeviceView != view) { lastDeviceView = view; deviceFilter.Clear(); }
        sourcePanel.Visible = view is > 0 and < HistoryView;
        Details.BeginUpdate();
        try
        {
            Details.Items.Clear();
            source.Items.Clear();
            var x = Current;
            if (view == HistoryView && x != null) { ShowHistory(x); return; }
            while (Details.Columns.Count > 2) Details.Columns.RemoveAt(Details.Columns.Count - 1);
            Details.Columns[0].Text = view is 0 or ConnectionView or >= 6 ? "Property" : "Value name";
            Details.Columns[1].Text = "Value";
            if (view >= 6 && x?.Pnp != null) LoadDevicePage(x, view);
            else if (view == ConnectionView && x != null)
            {
                foreach (var (name, value) in x.Connection) Row(name, value);
                Row("Manufacturer", x.Manufacturer);
                Row("Description", x.Hardware);
                Row("Driver version", x.Driver);
                Row("Physical address (MAC)", x.Mac.Replace('-', ':'));
                Row("Interface ID", x.Key.GuidText);
                foreach (var (name, value) in x.AdditionalFields) Row(name, value);
            }
            else if (view == 0)
            {
                if (x != null) Overview(x, explain);
                else
                {
                    Row("Computer", Environment.MachineName);
                    Row("Network adapters", data.Sorted(Kind.Adapter).Count().ToString());
                    Row("Hidden devices", data.Sorted(Kind.Adapter).Count(i => i.Present && i.Hidden == true).ToString());
                    Row("Non-present devices", data.Sorted(Kind.Adapter).Count(i => !i.Present).ToString());
                    Row("Network connections", data.Sorted(Kind.Connection).Count().ToString());
                    Row("Network profiles", data.Sorted(Kind.Network).Count().ToString());
                    Row("Connected networks", string.Join(", ", data.Sorted(Kind.Network).Where(n => n.Online).Select(n => n.DisplayName)));
                    Row("Hidden connections", data.Sorted(Kind.Connection).Count(a => a.Visibility == "Hidden").ToString());
                    Row("History", "Select an adapter, connection or profile and open History to see Windows events.");
                    Row("Refresh", "F5 reads Windows and the registry again.");
                }
            }
            else if (x != null || AtRoot)
            {
                source.DisplayMember = nameof(Source.Title);
                foreach (var s in VisibleSources.Where(v => (int)v.Section == view - 1)) source.Items.Add(s);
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
            if (view == 3) Row("Source", "Windows Resultant Set of Policy");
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
    void Overview(Item x, bool explained)
    {
        if (x.IsDevice) { DeviceOverview(x); return; }
        Row(x.IsConnection ? "Device" : "Category", x.Detail);
        if (x.IsConnection) Row("Manufacturer", x.Manufacturer);
        Row("Windows visibility", x.Visibility);
        if (!explained) Row("Reason", x.Why);
        if (x.Vpn)
        {
            Row("Connection name", x.Name);
            Row("Connection state", x.Status);
            if (!x.VpnFields.Any(r => r.Name == "VPN type")) Row("Tunnel type", x.Type);
            foreach (var (label, value) in x.VpnFields) Row(label, value);
            Row("Scope", x.Role);
            Row("Last seen", x.Online ? "Now" : Usage.Format(data.Latest(x)));
            Row("Interface ID", x.Key.GuidText);
            Row("Network Connections", x.HasProperties ? "Listed · Alt+Enter opens Properties" : "Not listed");
        }
        else if (x.IsConnection)
        {
            Row("Administrative state", x.AdminState);
            Row("Connection state", x.Status);
            if (!x.CanToggle) Row("Enable or disable", "No manageable device with a known administrative state.");
            Row("Network Connections", x.ShellListed switch { true => "Listed · Alt+Enter opens Properties", false => "Not listed", _ => "Unknown" });
            Row("Windows hidden flag", x.Hidden?.ToString() ?? "Unknown");
            if (x.Flags != null) Row("Driver characteristics", $"0x{x.Flags:X}" + ((x.Flags & 8) != 0 ? " · NCF_HIDDEN" : ""));
            if (!x.CanRename) Row("Edit and rename", "Unavailable · no registered connection alias.");
            if (!x.CanDelete) Row("Uninstall", "Unavailable · no matching Plug and Play device instance.");
            Row("Last seen", x.Online ? "Now" : Usage.Format(data.Latest(x)));
            Row("Adapter type", string.Join(" · ", new[] { x.Role, x.Type }.Where(s => s != "")));
            Row("MAC address", x.Mac);
            if (x.ConnectedWifi && x.DuplexRate != "") Row("Link speed (Rx/Tx)", x.DuplexRate);
            else Row("Link speed", x.Rate);
            Row("IP addresses", x.Address); Row("Default gateway", x.Gateway); Row("DNS servers", x.Dns);
            Row("Driver version", x.Driver); Row("Interface ID", x.Key.GuidText); Row("Device instance", x.Device);
        }
        else
        {
            if (x.VpnNames.Length != 0)
            {
                foreach (var vpn in x.VpnNames) Row("VPN connection", vpn);
                Row("Saved profile name", x.Name);
                Row("Rename or delete", "Applies only to the saved profile. Windows keeps the VPN connection.");
            }
            Row("Created", Usage.Format(x.Created)); Row("Last connected", Usage.Format(x.Last));
            foreach (string hint in x.WifiNotes) Row("Wi-Fi visibility", hint);
            foreach (var sig in x.Signatures)
            {
                Row("Gateway MAC", sig.Gateway); Row("DNS suffix", sig.Suffix); Row("Original label", sig.First);
            }
            Row("Description", x.Description); Row("Name source type", x.Type); Row("Profile ID", x.Key.GuidText);
            Row("Network List Manager", x.NlmListed switch { true => "Listed", false => "Not listed", _ => "Unknown" });
        }
        Row("History", "Open History for connection events, category assignments and inferred matches.");
    }
    internal async void Reload(Func<string>? mutation = null, Key? old = null, Change? expected = null)
    {
        if (busy) return;
        busy = true; UseWaitCursor = true; commands.Enabled = false;
        foot.Text = mutation == null ? "Reading Windows network profiles and connections…" : "Applying change…";
        string result = ""; Exception? issue = null;
        try
        {
            // An explicit refresh or edit supersedes any pending notification.
            if (connectionRead is { } pending)
            {
                connectionRead = null;
                await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            }
            if (mutation != null) try { result = await Task.Run(mutation); } catch (Exception e) { issue = e; }
            data = await Task.Run(store.Read);
            devicePages.Clear();
            loaded = true;
            LoadIcons();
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
            Populate();
            PreloadDevices();
        }
        catch (Exception e) { issue = new InvalidOperationException((issue != null ? issue.Message + "\n" : "") + "Could not refresh. " + e.Message); foot.Text = "Refresh failed. Press F5 to retry."; }
        finally { busy = false; UseWaitCursor = false; commands.Enabled = true; Actions(); Tree.Focus(); }
        if (issue != null) Error(issue);
        else if (result != "") AppMessageBox.Show(this, result, "Operation details", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
    void Rename()
    {
        if (busy || !rename.Enabled || Current is not { CanRename: true } x || Tree.SelectedNode is not TreeNode node) return;
        Tree.Focus();
        node.Text = x.Name;
        node.BeginEdit();
        if (!node.IsEditing) node.Text = x.TreeName;
    }
    void Edit()
    {
        if (busy || Current is not Item x) return;
        if (x.IsDevice || x.Vpn) { Properties(); return; }
        if (!x.CanRename) return;
        using var dialog = new Editor(x);
        if (dialog.ShowDialog(this) == DialogResult.OK) Apply(x, dialog.Result);
    }
    void Apply(Item x, Change change)
    {
        try
        {
            change = change with { Name = Inventory.Validate(x, change.Name, data) };
            if (change == new Change(x.Name, x.Description, x.Category, x.Disabled)) return;
            if (x.Vpn)
            {
                if (Current == x) RunConnection("rename", change.Name);
                return;
            }
            if (change.Disabled && !x.Disabled && !Confirm("Disable " + x.Name + "?", "Connections using this adapter will be interrupted.")) return;
            if (change.Category != x.Category)
            {
                var category = change.Category == 1 ? "Private" : "Public";
                var detail = x.Online
                    ? $"Windows will apply the {category} firewall settings to {x.Name}."
                    : $"Save {x.Name} as {category}? Windows will use the {category} firewall settings when this network reconnects.";
                if (!Confirm("Change the network category?", detail)) return;
            }
            Reload(() => { store.Update(x, change); return ""; }, x.Key, change);
        }
        catch (Exception e) { Error(e); }
    }
    static string DeleteText(Item x) => (x.Online ? "This connection is active. You may lose network access.\n\n" : "") +
        (x.VpnNames.Length > 0 ? "The VPN connection will be kept.\n\n" : "") +
        (x.IsConnection ? "Windows will uninstall this device instance.\n" + x.Hardware + "\n" + x.Device +
        "\n\nThe driver package stays installed. Windows may rediscover the adapter. Any custom settings may be lost." :
        "Network Tool will remove this profile" + (x.Signatures.Count switch
        {
            0 => "",
            1 => " and 1 matching signature",
            int count => $" and {count} matching signatures"
        }) + ".\n" + x.Key.GuidText +
        "\n\nA registry backup will be saved in your local Network Tool folder. Wi-Fi credentials are kept. Windows may recreate the profile with default settings.");
    bool Confirm(string question, string detail) => AppMessageBox.Show(this, detail, question, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    void ToggleAdapter()
    {
        if (Current?.IsDevice == true) { DeviceToggle(); return; }
        if (Available("enable")) { RunConnection("enable"); return; }
        if (Available("disable")) { RunConnection("disable"); return; }
        if (!busy && actions.Length == 0 && Current is { CanToggle: true } x)
            Apply(x, new(x.Name, x.Description, x.Category, !x.Disabled));
    }
    void Delete()
    {
        if (Current?.IsDevice == true) { DeviceUninstall(); return; }
        if (Current?.IsConnection == true) { RunConnection("delete"); return; }
        ConfirmRemoval();
    }
    void Uninstall()
    {
        if (Current is { IsConnection: true, Vpn: false }) ConfirmRemoval();
    }
    void ConfirmRemoval()
    {
        if (busy || Current is not Item x || !x.CanDelete) return;
        if (Confirm((x.IsConnection ? "Uninstall adapter “" : x.VpnNames.Length > 0 ? "Delete saved profile “" : "Delete network “") + x.Name + "”?", DeleteText(x)))
            Reload(() => store.Delete(x), x.Key);
    }
    void Properties()
    {
        if (Current?.IsDevice == true) DeviceProperties();
        else RunConnection("properties");
    }
}
