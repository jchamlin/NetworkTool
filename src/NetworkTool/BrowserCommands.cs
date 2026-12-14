namespace NetworkTool;

sealed partial class Browser
{
    readonly ToolStripButton connectionStatus = new(), diagnose = new(), vpnToggle = new();
    ConnectionAction[] actions => Current is { HasProperties: true } x ? x.Menu : [];

    ConnectionAction? Command(string verb) => actions.FirstOrDefault(c => c.Verb == verb);
    bool Available(string verb) => Command(verb)?.Enabled == true;

    void Actions()
    {
        var x = Current;
        back.Enabled = !busy && previous.Count > 0; forward.Enabled = !busy && next.Count > 0;
        rename.Enabled = !busy && x?.CanRename == true && (actions.Length == 0 ? !x.Vpn : Available("rename"));
        edit.Enabled = !busy && (x?.Vpn == true ? Available("properties") : x?.CanRename == true);
        edit.ToolTipText = x?.Vpn == true ? "Edit VPN properties  (Enter)" : "Edit  (Enter)";
        var vpnAction = x?.Vpn == true ? Command("connect") ?? Command("disconnect") : null;
        vpnToggle.Visible = vpnAction != null;
        vpnToggle.Text = vpnAction?.Title ?? "Connect";
        vpnToggle.AccessibleName = vpnToggle.ToolTipText = vpnToggle.Text + " the selected VPN";
        vpnToggle.Enabled = !busy && vpnAction?.Enabled == true;
        Toggle.Visible = x is { IsConnection: true, Vpn: false };
        Toggle.Enabled = !busy && (actions.Length > 0 ? Available("enable") || Available("disable") : x?.CanToggle == true);
        Toggle.Text = Available("enable") || (actions.Length == 0 && x?.Disabled == true) ? "Enable" : "Disable";
        Toggle.ToolTipText = Toggle.Enabled ? Toggle.Text + " this connection" : "Unavailable for this connection";
        bool device = x?.IsDevice == true;
        deviceOptions.Visible = device || selected is Kind.Adapter;
        rename.Visible = edit.Visible = !device;
        remove.Text = device ? "Uninstall" : "Delete";
        remove.ToolTipText = remove.AccessibleName = device ? "Uninstall device  (Del)" : "Delete  (Del)";
        if (device)
        {
            Toggle.Visible = true;
            Toggle.Enabled = !busy && CanChangeDevice(x!);
            Toggle.ToolTipText = Toggle.Text + " this device";
        }
        props.Enabled = !busy && (device || Available("properties"));
        remove.Enabled = !busy && (x is { IsConnection: false } || Available("delete"));
        connectionStatus.Visible = Command("status") != null;
        connectionStatus.Enabled = !busy && Available("status");
        diagnose.Visible = Command("repair") != null;
        diagnose.Enabled = !busy && Available("repair");
    }

    void ShowMenu(Control origin, Point at)
    {
        if (busy) return;
        if (selected is Kind.Adapter)
        {
            while (context.Items.Count > 0) context.Items[0].Dispose();
            context.Items.Add("Scan for hardware changes", null, (_, _) => ScanDevices());
            context.Items.Add(new ToolStripSeparator());
            foreach (var filter in new[] { showHidden, showAbsent })
                context.Items.Add(new ToolStripMenuItem(filter.Text, null, (_, _) => filter.PerformClick()) { Checked = filter.Checked });
        }
        else if (Current is Item item) BuildMenu(item);
        else return;
        context.Show(origin, at);
    }

    internal ContextMenuStrip BuildMenu(Item item)
    {
        Actions();
        while (context.Items.Count > 0) context.Items[0].Dispose();
        void Divide()
        {
            if (context.Items.Count > 0 && context.Items[context.Items.Count - 1] is not ToolStripSeparator)
                context.Items.Add(new ToolStripSeparator());
        }
        void Add(string title, string shortcut, Action click, bool enabled, bool primary = false)
        {
            var option = new ToolStripMenuItem(enabled ? title : title + " (unavailable)", null,
                (_, _) => { if (Current?.Key == item.Key && !busy) click(); })
                { ShortcutKeyDisplayString = shortcut, Enabled = enabled };
            if (primary) option.Font = defaultMenuFont;
            context.Items.Add(option);
        }
        if (item.IsDevice)
        {
            Add("&Update driver…", "", DriverOptions, item.Present);
            Add(item.Disabled ? "&Enable device" : "&Disable device", "", DeviceToggle, CanChangeDevice(item));
            Add("&Uninstall device…", "Del", DeviceUninstall, true);
            Divide();
            Add("&Scan for hardware changes", "", ScanDevices, true);
            Divide();
            Add("&Properties", "Alt+Enter", DeviceProperties, true, true);
            return context;
        }
        foreach (var action in actions)
        {
            if (action.Divider) Divide();
            string shortcut = action.Verb switch { "rename" => "F2", "delete" => "Del", "properties" => "Alt+Enter", _ => "" };
            Add(action.Title, shortcut, () => RunConnection(action.Verb), action.Enabled, action.IsDefault);
        }
        if (actions.Length == 0 && item.IsConnection && !item.Vpn)
            Add(item.Disabled ? "E&nable" : "D&isable", "", ToggleAdapter, Toggle.Enabled);
        Divide();
        Add("&Edit…", "Enter", Edit, edit.Enabled);
        if (actions.Length == 0)
        {
            Add("&Rename", "F2", Rename, rename.Enabled);
            if (!item.IsConnection) Add("&Delete…", "Del", Delete, remove.Enabled);
        }
        if (item.IsConnection && item.CanDelete) Add("&Uninstall device…", "", Uninstall, true);
        return context;
    }

    void DefaultAction()
    {
        if (busy) return;
        Actions();
        if (actions.FirstOrDefault(a => a.IsDefault && a.Enabled) is { } action) RunConnection(action.Verb);
        else Edit();
    }

    async void ChangeVpn(IConnectionCommands shell, Item item, bool connect)
    {
        busy = true;
        Actions();
        foot.Text = (connect ? "Connecting to " : "Disconnecting from ") + item.Name + "…";
        try { await shell.SetVpnConnectionAsync(item, Handle, connect); }
        catch (Exception error) { Error(error); }
        finally
        {
            busy = false;
            Actions();
            foot.Text = "Refreshing VPN state…";
            ConnectionChanged();
        }
    }

    readonly HashSet<(Key, string)> pendingCommands = new();

    async void RunConnection(string verb, string? newName = null)
    {
        if (busy || Current is not Item item || store is not IConnectionCommands shell || !Available(verb)) return;
        if (item.Vpn && verb is "connect" or "disconnect")
        {
            ChangeVpn(shell, item, verb == "connect");
            return;
        }
        if (verb == "rename" && newName == null) { Rename(); return; }
        if (verb == "disable" && !Confirm("Disable " + item.Name + "?", "Connections using this device will be interrupted.")) return;
        if (verb == "delete" && !Confirm("Delete connection “" + item.Name + "”?",
            "Windows will remove this connection. Network Tool does not back up connection settings or credentials.")) return;
        // When the native folder is stale it can still offer the opposite
        // command. Target the verified adapter by ID and wait for completion.
        if (verb is "enable" or "disable" && item.CanToggle)
        {
            var change = new Change(item.Name, item.Description, item.Category, verb == "disable");
            Reload(() => { store.Update(item, change); return ""; }, item.Key, change);
            ConnectionChanged();
            return;
        }
        if (!pendingCommands.Add((item.Key, verb))) return;
        try
        {
            await shell.InvokeAsync(item, Handle, verb, newName);
            if (IsDisposed || Disposing) return;
            // The shell can return before the device or VPN changes state.
            // Queue a settled read even if Windows sends no notification (e.g. no cable).
            if (verb is "enable" or "disable" or "connect" or "disconnect" or "showwirelessdialog" or "connectbluetooth")
                ConnectionChanged();
            else if (verb is "copy" or "delete" or "setdefault" or "cleardefault" or "rename")
                Reload();
            else foot.Text = "Press F5 to refresh after making changes in Windows.";
        }
        catch (Exception error) when (error.HResult == unchecked((int)0x800704C7)) { }
        catch (Exception error) { if (!IsDisposed && !Disposing) Error(error); }
        finally { pendingCommands.Remove((item.Key, verb)); }
    }
}
