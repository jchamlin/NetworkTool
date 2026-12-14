using System.Text;
using NetworkTool;
using System.Runtime.InteropServices;
using System.Diagnostics;

sealed class Fake : IStore, IConnectionCommands
{
    public Inventory Data = new();
    public List<(Key Key, string Verb, string? Name)> Invocations = new();
    public TaskCompletionSource? HoldCommand;
    public Task InvokeAsync(Item item, nint owner, string verb, string? newName = null)
    {
        if (!item.Menu.Any(a => a.Verb == verb && a.Enabled)) throw new InvalidOperationException("Unexpected action");
        Invocations.Add((item.Key, verb, newName));
        if (verb == "rename") item.Name = newName!;
        return HoldCommand?.Task ?? Task.CompletedTask;
    }
    public int DirectVpnCalls;
    public Task SetVpnConnectionAsync(Item item, nint owner, bool connect)
    {
        DirectVpnCalls++;
        Invocations.Add((item.Key, connect ? "connect" : "disconnect", null));
        return Task.CompletedTask;
    }
    public int Reads;
    public ManualResetEventSlim? HoldRead;
    public Inventory Read() { Interlocked.Increment(ref Reads); HoldRead?.Wait(TimeSpan.FromSeconds(10)); return Data; }
    public Item Add(Kind k, string name)
    {
        var key = new Key(k, Guid.NewGuid());
        return Data.Items[key] = new Item(key, name) { HasAlias = true, Category = 1 };
    }
    public void Update(Item old, Change change) { old.Name = change.Name; old.Disabled = change.Disabled; }
    public string Delete(Item x) { Data.Items.Remove(x.Key); return ""; }
}
sealed class TestNetwork(Guid id, string name, int category) : INet
{
    public bool Online;
    public int Writes;
    public Exception? Failure;
    public Guid GetNetworkId() => id;
    public string GetName() => name;
    public int GetCategory() => category;
    public bool Connected() => Online;
    public void SetCategory(int value)
    {
        Writes++;
        if (Failure != null) throw Failure;
        category = value;
    }
    public string GetDescription() => "";
    public void SetDescription(string value) => throw new NotSupportedException();
    public void SetName(string value) => throw new NotSupportedException();
    public void SkipDomain() => throw new NotSupportedException();
    public void SkipConnections() => throw new NotSupportedException();
    public void SkipTimes() => throw new NotSupportedException();
    public void SkipInternet() => throw new NotSupportedException();
    public void SkipConnectivity() => throw new NotSupportedException();
}
static class Test
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetWindowText(IntPtr h, string text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr h, StringBuilder text, int capacity);
    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    static void Assert(bool ok, string message)
    {
        if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint FindWindow(string className, string title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    static extern bool PostMessage(nint hwnd, uint message, nint wParam, nint lParam);

    static void TestPlacement()
    {
        Rectangle left = new(-1920, -100, 1920, 1040);
        Assert(DialogPlacement.Position(new(-1780, 40, 1000, 700), new(400, 200), left) == new Point(-1480, 290),
            "Center on the owner, including a monitor with negative coordinates");
        Assert(DialogPlacement.Position(new(-360, 680, 540, 380), new(450, 340), left) == new Point(-450, 600),
            "Keep a centered dialog inside the working area");
        Assert(DialogPlacement.Position(left, new(2000, 1100), left) == left.Location,
            "Oversized dialog keeps its title bar visible");

        var fake = new Fake();
        var profile = fake.Add(Kind.Network, "Example profile");
        using var ui = new Browser(fake);
        ui.Show();
        Application.DoEvents();
        var screen = Screen.FromControl(ui).WorkingArea;
        ui.Location = new(screen.Left + 15, screen.Top + 42);
        using var editor = new Editor(profile);
        Point actual = default, expected = default;
        editor.Shown += (_, _) =>
        {
            actual = editor.Location;
            expected = DialogPlacement.Position(ui.Bounds, editor.Size, screen);
            editor.Close();
        };
        editor.ShowDialog(ui);
        Assert(actual == expected, "Edit dialog centers on the offset browser");
        var title = Guid.NewGuid().ToString();
        using var watch = new System.Windows.Forms.Timer { Interval = 100 };
        Point? observed = null;
        watch.Tick += (_, _) =>
        {
            nint hwnd = FindWindow("#32770", title);
            if (hwnd == 0 || GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid != Environment.ProcessId) return;
            if (GetWindowRect(hwnd, out var bounds))
            {
                var size = new Size(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
                observed = new Point(bounds.Left, bounds.Top);
                expected = DialogPlacement.Position(ui.Bounds, size, screen);
            }
            PostMessage(hwnd, 0x10, 0, 0); // WM_CLOSE only for this test's own dialog.
        };
        watch.Start();
        MessageBox.Show(ui, "Sample", title, MessageBoxButtons.OKCancel);
        watch.Stop();
        Assert(observed == expected, $"Native dialog location {observed} matches {expected}");
        ui.Close();
    }

    static Item DemoDevice(Fake f, string name, Item connection, bool disabled = false)
    {
        string id = @"PCI\DEMO\" + connection.Key.Id;
        var device = new Item(Key.ForDevice(id), name)
        {
            Device = id, Present = true, AdminKnown = true, Installed = true, Disabled = disabled,
            State = disabled ? "Disabled" : "Started", Visibility = "Visible", Manufacturer = "Sample",
            Pnp = new("PCI bus 6, device 0, function 0", "Sample", "", connection.Key.Id, disabled ? 22u : 0u, 0x2000)
        };
        connection.Device = id.ToLowerInvariant();
        f.Data.Items.Add(device.Key, device);
        return device;
    }

    static void TestDeviceLinks(string[] args)
    {
        var f = new Fake();
        Assert(WindowsStore.InterruptNumber(-108) == "-108 (0xFFFFFF94)" &&
            WindowsStore.InterruptNumber(4294967188u) == WindowsStore.InterruptNumber(-108) &&
            WindowsStore.InterruptNumber(11) == "11", "Signed and unsigned WMI IRQ values display consistently");
        var profile = f.Add(Kind.Network, "Studio LAN");
        var connection = f.Add(Kind.Connection, "Ethernet");
        var d = DemoDevice(f, "Example network controller", connection);
        var second = f.Add(Kind.Connection, "Ethernet 2");
        var disabled = DemoDevice(f, "Example disabled controller", second, true);
        var mini = DemoDevice(f, "Tunnel miniport", f.Add(Kind.Connection, "Tunnel interface"));
        mini.Pnp = mini.Pnp! with { Service = "Rasl2tp" };
        var vpn = f.Add(Kind.Connection, "Work VPN");
        vpn.Vpn = true;
        vpn.Type = "L2TP";
        f.Data.Link(profile.Key.Id, connection.Key.Id, null, true);
        f.Data.Link(profile.Key.Id, second.Key.Id, DateTime.Today, inferred: true);
        f.Data.Link(profile.Key.Id, vpn.Key.Id, DateTime.Today);
        Assert(!d.CanRename && !d.CanDelete && Key.ForDevice(connection.Device) == d.Key, "Device IDs are case independent and distinct from profile edits");
        Assert(f.Data.Relationships(profile).Count() == 5 && f.Data.Relationships(profile).All(r => r.Target != mini), "Three connections, two adapters, no invented VPN hardware history");
        Assert(f.Data.Relationships(disabled).Single(r => r.Target == profile).Evidence.Contains("Inferred"), "Indirect profile evidence retains uncertainty");
        Assert(f.Data.Relationships(vpn).Single(r => r.Target == mini) is { When: "—", Evidence: "L2TP capable" }, "VPN protocol is capability only");
        Assert(f.Data.Relationships(mini).Any(r => r.Target == vpn), "Reverse VPN capability link");
        second.Device = "different";
        Assert(!f.Data.Relationships(disabled).Any(), "Stale GUID does not override a conflicting device ID");
        second.Device = "";
        Assert(f.Data.Relationships(second).Any(r => r.Target == disabled && r.Evidence == "Interface ID"), "Missing device ID falls back to exact interface ID");
        mini.Hidden = true;
        var ghost = DemoDevice(f, "Absent controller", f.Add(Kind.Connection, "Old USB"));
        ghost.Present = false; ghost.State = "Not present";
        var stamp = DateTime.Today.AddHours(9).AddTicks(1234567);
        f.Data.History.Add(new(new(10000, 2, stamp.AddTicks(1), profile.Key.Id, default, 2, 3),
            connection.Key.Id, "Inferred", "Matched by related events"));
        f.Data.History.Add(new(new(20002, 3, stamp, profile.Key.Id, vpn.Key.Id, 2, 3),
            vpn.Key.Id, "Both IDs", "Direct"));
        WindowsStore.RoutePolicy(f.Data, new("Network Connections", @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Network Connections",
            [("NC_PersonalFirewallConfig", "0"), ("Interface", second.Key.GuidText)]));
        Assert(f.Data.MachineSources.Single().Values.Single().Name == "NC_PersonalFirewallConfig" &&
            second.Sources.Any(s => s.Values.Single().Name == "Interface") &&
            f.Data.Items.Values.All(i => i.Sources.All(s => s.Values.All(v => v.Name != "NC_PersonalFirewallConfig"))),
            "Machine setting stays on Network even when a sibling value names an interface");
        WindowsStore.RoutePolicy(f.Data, new("Local", @"HKLM\DeviceInstall\Restrictions", [("Device", d.Device)], Section.Local));
        WindowsStore.RoutePolicy(f.Data, new("Domain", @"HKLM\Network", [("Profile", profile.Key.GuidText)], Section.Group));
        int pageReads = 0;
        using var hold = new ManualResetEventSlim(false);
        using var ui = new Browser(f) { ReadPageOverride = (device, index) =>
        {
            Interlocked.Increment(ref pageReads);
            hold.Wait(TimeSpan.FromSeconds(5));
            if (index == 7) return [
                new("Driver file 1 of 2", "one.sys", DriverFile: "one.sys"),
                new("File version", "1.2.3", DriverFile: "one.sys"),
                new("Driver file 2 of 2", "two.sys", DriverFile: "two.sys"),
                new("Provider", "Example Corp", DriverFile: "two.sys"),
                new("File version", "4.5.6", DriverFile: "two.sys")];
            if (index == 9) return [new("Kernel-PnP", "Device started.", Event: new(stamp, 410, 22))];
            return [new("Sample", device.Name + index)];
        }};
        ui.Show();
        WaitFor(() => Volatile.Read(ref pageReads) == 2);
        Assert(!ui.Busy && ui.Current == profile && ui.Links.Items.Count == 5,
            "Overview and relationships work while background device reads are blocked");
        Assert(ui.HasTab(3) && !ui.HasTab(2), "Only the matching profile policy tab appears");
        ui.Tree.SelectedNode = ui.Tree.Nodes[0];
        ui.Switch(1);
        Assert(!ui.HasTab(2) && !ui.HasTab(3) && ui.Details.Items[0].Text == "NC_PersonalFirewallConfig",
            "Unattributed registry value is visible on Network without a policy tab");
        hold.Set();
        WaitFor(() => !ui.LoadingDevices);
        Assert(pageReads == 24 && ui.CachedPageCount == 24, "All device tabs preloaded without opening any adapter");
        ui.Tree.ExpandAll();
        var group = ui.Tree.Nodes[0].Nodes[0];
        Assert(group.Text == "Network Adapters" && group.Nodes.Count == 2 &&
            ui.Tree.Nodes[0].Nodes[2].Text == "Network Profiles", "Device Manager hidden filter and three category labels");
        void SelectDevice(Item item) => ui.Tree.SelectedNode = group.Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, item.Key));
        SelectDevice(disabled);
        int disabledIcon = ui.Tree.SelectedNode!.ImageIndex;
        Assert(ui.Details.Items.Cast<ListViewItem>().Any(r => r.SubItems[1].Text.Contains("Code 22")) &&
            ui.BuildMenu(disabled).Items[1].Text!.Contains("Enable"), "Code 22 and Enable device for disabled adapters");
        SelectDevice(d);
        Assert(ui.Tree.SelectedNode!.ImageIndex != disabledIcon && ui.BuildMenu(d).Items[1].Text!.Contains("Disable"), "Distinct device icons and context commands");
        Assert(ui.Links.Items.Count == 2 && ui.Links.Items[1].SubItems[4].Text == "Profile", "Device shows connection and profile together");
        var rect = ui.Links.Items[0].Bounds;
        typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(ui.Links, [new MouseEventArgs(MouseButtons.Left, 1, rect.Left + 10, rect.Top + 4, 0)]);
        Assert(ui.Current == connection && ui.Links.Items.Count == 2, "Click through to connection with both profile and adapter visible");
        ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, vpn.Key));
        rect = ui.Links.Items.Cast<ListViewItem>().Single(r => Equals(r.Tag, mini.Key)).Bounds;
        typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(ui.Links, [new MouseEventArgs(MouseButtons.Left, 1, rect.Left + 10, rect.Top + 4, 0)]);
        group = ui.Tree.Nodes[0].Nodes[0];
        Assert(ui.Current == mini && group.Nodes.Count == 3, "Following a hidden device reveals it independently of non-present devices");
        ui.Switch(4);
        Assert(ui.Details.Items.Count == 1 && ui.Details.Items[0].SubItems[2].Text == "Kernel-PnP",
            "Miniport History excludes VPN capability matches");
        SelectDevice(d);
        Assert(ui.HasTab(2) && !ui.HasTab(3) && !ui.HasTab(9), "Device has only applicable policy and no duplicate Events tab");
        Assert(ui.Details.Items.Count == 2 && ui.Details.Items[0].SubItems[2].Text == "NetworkProfile" &&
            ui.Details.Items[0].SubItems[5].Text == "Inferred" && ui.Details.Items[1].SubItems[1].Text == "410" &&
            ui.Details.Items[1].Text.EndsWith("09:00:00.123") && ui.Details.Items[1].ToolTipText.Contains(".1234567"),
            "Device and network events sort at full precision with separate source, ID, and evidence");
        ui.historySource.SelectedIndex = 1;
        Assert(ui.Details.Items.Count == 1 && ui.Details.Items[0].SubItems[1].Text == "410", "Device-only filter isolates configuration events");
        ui.historySource.SelectedIndex = 2;
        Assert(ui.Details.Items.Count == 1 && ui.Details.Items[0].SubItems[1].Text == "10000", "Network filter isolates connection events");
        ui.historySource.SelectedIndex = 0;
        ui.Switch(2);
        Assert(ui.Details.Items[0].SubItems[1].Text == d.Device, "Device-specific local policy is readable");
        SelectDevice(disabled);
        Assert(!ui.HasTab(2) && ui.Details.Columns[0].Text == "Property", "Missing policy falls back to Overview");
        SelectDevice(d);
        Assert(ui.Details.Items[0].Text == "Device", "Returning restores the applicable policy tab");
        Assert(string.Equals(WindowsStore.InstalledPath(@"\SystemRoot\System32\drivers\demo.sys"),
            Path.Combine(Environment.SystemDirectory, @"drivers\demo.sys"), StringComparison.OrdinalIgnoreCase), "Service driver path resolves under Windows");
        Assert(WindowsStore.InstalledPath(@".\demo.sys", @"C:\Example") == @"C:\Example\demo.sys" &&
            WindowsStore.InstalledPath(@".\..\demo.sys", @"C:\Example") == null &&
            WindowsStore.InstalledPath(@".\demo.sys") == null && WindowsStore.InstalledPath(@"\\host\demo.sys") == null,
            "Relative driver files stay within the selected driver package");
        ui.Switch(7);
        ui.deviceFilter.Text = "two.sys";
        Assert(ui.Details.Items.Count == 3 && ui.Details.Items[1].SubItems[1].Text == "Example Corp" &&
            ui.Details.Items[2].Text == "File version", "Filtering by file keeps the correct provider and version together");
        ui.deviceFilter.Text = "1.2.3";
        Assert(ui.Details.Items.Count == 2 && ui.Details.Items[0].SubItems[1].Text == "one.sys",
            "Filtering by version retains the file identity");
        ui.deviceFilter.Clear();
        ui.Switch(6);
        Assert(ui.Details.Columns.Count == 4 && ui.Details.Items[0].SubItems[1].Text == d.Name + "6" && pageReads == 24,
            "Switching tabs renders cached data immediately without starting another read");
        ui.Switch(1);
        Assert(ui.Details.Columns.Count == 2, "Leaving Advanced restores ordinary property columns");
        ui.Reload();
        WaitFor(() => !ui.Busy && !ui.LoadingDevices);
        Assert(pageReads == 48 && ui.CachedPageCount == 24, "Explicit refresh replaces the background device page cache");
        ui.Close();
    }

    static void TestSelections(string[] args)
    {
        var f = new Fake();
        var n = f.Add(Kind.Network, "Studio LAN");
        var a = f.Add(Kind.Connection, "Ethernet 2.5G");
        a.Hardware = "Example Ethernet Controller";
        a.Manufacturer = "Example Devices";
        a.Address = "192.0.2.10, 2001:db8::1";
        a.ShellListed = a.AdminKnown = a.Present = true;
        f.Data.Link(n.Key.Id, a.Key.Id, null, true);
        WindowsStore.Describe(a, true);
        using var ui = new Browser(f);
        ui.Show(); Application.DoEvents(); ui.Tree.ExpandAll();
        ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes[0];
        var row = ui.Details.Items.Cast<ListViewItem>().Single(r => r.Text == "IP addresses");
        (int Property, int Value) TextPositions()
        {
            var list = ui.Details;
            using var bitmap = new Bitmap(list.Width, list.Height);
            list.DrawToBitmap(bitmap, list.ClientRectangle);
            var bounds = row.Bounds;
            // Ignore antialiasing on the value's leading digit. The property uses dimmer text.
            int FirstInk(int start, bool value = false)
            {
                for (int x = start; x < Math.Min(start + list.LogicalToDeviceUnits(30), bitmap.Width); x++)
                    for (int y = bounds.Top + 3; y < bounds.Bottom - 3; y++)
                    {
                        int green = bitmap.GetPixel(x, y).G;
                        if (Style.Dark ? green > (value ? 180 : 128) : green < (value ? 95 : 155)) return x;
                    }
                throw new Exception("No text found in the test row");
            }
            return (FirstInk(list.SmallImageList!.ImageSize.Width + 1), FirstInk(row.SubItems[1].Bounds.Left + 1, value: true));
        }
        var normal = SystemInformation.HighContrast ? default : TextPositions();
        row.Selected = row.Focused = true;
        ui.Links.Items[0].Selected = ui.Links.Items[0].Focused = true;
        // Request keyboard focus cues for this test window only.
        SendMessage(ui.Handle, 0x0127, (1 << 16) | 2, 0); // WM_CHANGEUISTATE, UIS_CLEAR, UISF_HIDEFOCUS
        ui.Details.Focus();
        Application.DoEvents();
        if (args.Contains("--native-preview"))
        {
            ui.Tree.DrawMode = TreeViewDrawMode.Normal;
            ui.Details.OwnerDraw = ui.Links.OwnerDraw = false;
            ui.Details.Focus(); Application.DoEvents();
            Capture(ui, "native-" + Application.ColorMode);
            ui.Close();
            return;
        }
        if (args.Contains("--dialog-images")) Capture(ui, "selection-" + Application.ColorMode);
        ui.Tree.Focus();
        Application.DoEvents();
        if (args.Contains("--dialog-images")) Capture(ui, "selection-tree-" + Application.ColorMode);
        ui.Links.Focus(); Application.DoEvents();
        if (args.Contains("--dialog-images")) Capture(ui, "selection-links-" + Application.ColorMode);
        static void CheckRow(Control control, Rectangle text, string label, bool anchor = false)
        {
            using var bitmap = new Bitmap(control.Width, control.Height);
            control.DrawToBitmap(bitmap, control.ClientRectangle);
            var area = Rectangle.Intersect(control.ClientRectangle, text);
            int ink = 0, background = 0;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int lineInk = 0;
                for (int x = area.Left; x < area.Right; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (Style.Dark ? pixel.G > 200 : pixel.G < 65) lineInk++;
                    if (Style.Dark ? pixel.G < 100 : pixel.G > 190) background++;
                }
                // Detect both a solid themed border and the alternating pixels of a dotted focus rectangle.
                bool nearEdge = y < area.Top + 3 || y >= area.Bottom - 3;
                if (lineInk > area.Width * (anchor && nearEdge ? 0.35 : 0.9))
                    throw new Exception("Unexpected selection outline on " + label);
                ink += lineInk;
            }
            if (anchor)
                Assert(background > area.Width * area.Height / 2, label + " has no native outline");
            else
                Assert(ink > 10 && background > area.Width * area.Height / 2, label + " uses contrasting selection text");
        }
        void CheckSelections()
        {
            var node = ui.Tree.SelectedNode!;
            CheckRow(ui.Tree, node.Bounds, "Tree");
            var first = row.Bounds;
            first.X += ui.Details.LogicalToDeviceUnits(26);
            first.Width = ui.Details.Columns[0].Width - first.X;
            CheckRow(ui.Details, first, "Details label");
            CheckRow(ui.Details, row.SubItems[1].Bounds, "Details value");
            var bounds = ui.Links.Items[0].Bounds;
            int left = ui.Links.LogicalToDeviceUnits(26);
            CheckRow(ui.Links, new Rectangle(left, bounds.Y, ui.Links.Columns[0].Width - left, bounds.Height), "Related item");
        }
        if (!SystemInformation.HighContrast)
        {
            CheckSelections();
            var inactivePosition = TextPositions();
            ui.Details.Focus(); Application.DoEvents();
            CheckSelections();
            var activePosition = TextPositions();
            Assert(normal == inactivePosition && normal == activePosition,
                $"Property and Value columns stay aligned at {ui.Details.DeviceDpi} DPI (normal {normal}, inactive {inactivePosition}, active {activePosition})");
            var original = Application.ColorMode;
            Application.SetColorMode(Style.Dark ? SystemColorMode.Classic : SystemColorMode.Dark);
            WaitFor(() => ui.Tree.BackColor == Style.Paper);
            Assert(row.Selected && ui.Links.Items[0].Selected, "Selection survives a live theme change");
            CheckSelections();
            Application.SetColorMode(original);
            WaitFor(() => ui.Tree.BackColor == Style.Paper);
            ui.Tree.Focus(); Application.DoEvents();
            CheckSelections();
            // A click in blank space or Ctrl+click can remove the selection
            // while Windows retains the row as its keyboard navigation anchor.
            var related = ui.Links.Items[0];
            void CheckAnchor(ListView list, ListViewItem item, string label)
            {
                Color[] RowColors()
                {
                    using var bitmap = new Bitmap(list.Width, list.Height);
                    list.DrawToBitmap(bitmap, list.ClientRectangle);
                    int y = item.Bounds.Top + item.Bounds.Height / 2;
                    // Include the former blue bar and the padding before the second column's text.
                    return [bitmap.GetPixel(1, y), bitmap.GetPixel(item.SubItems[1].Bounds.Left + 2, y)];
                }
                var inactive = RowColors();
                list.Focus();
                item.Focused = true;
                item.Selected = false;
                Application.DoEvents();
                Assert(!item.Selected && item.Focused, label + " keeps the unselected keyboard anchor");
                if (args.Contains("--dialog-images")) Capture(ui, "anchor-" + label + "-" + Application.ColorMode);
                Assert(inactive[0] == inactive[1] && inactive[0].ToArgb() != list.BackColor.ToArgb() &&
                    inactive.SequenceEqual(RowColors()), label + " keyboard anchor matches the inactive highlight without a bar");
                CheckRow(list, item.SubItems[1].Bounds, label + " keyboard anchor", anchor: true);
                ui.Tree.Focus(); Application.DoEvents();
                CheckRow(list, item.SubItems[1].Bounds, label + " after leaving the list", anchor: true);
                item.Selected = true;
            }
            CheckAnchor(ui.Details, row, "Details");
            CheckAnchor(ui.Links, related, "Related");
        }
        ui.Close();
    }

    static void TestConnectionChanges()
    {
        var f = new Fake();
        var lan = f.Add(Kind.Connection, "Ethernet");
        lan.ShellListed = lan.AdminKnown = lan.Present = lan.Disabled = true;
        lan.State = "Disabled";
        lan.Menu = [new("enable", "Enable"), new("status", "Status", false)];
        var vpn = f.Add(Kind.Connection, "Office VPN");
        vpn.Vpn = true;
        vpn.ShellListed = true;
        vpn.State = "Disconnected";
        vpn.Menu = [new("connect", "Connect / Disconnect"), new("status", "Status", false)];
        WindowsStore.PrepareVpnMenu(vpn);
        using var ui = new Browser(f);
        ui.Show(); Application.DoEvents();
        var toolbar = ui.Controls.OfType<ToolStrip>().Single();
        var status = toolbar.Items.OfType<ToolStripButton>().Single(b => b.Text == "Status");
        var tab = (ToolStripButton)ui.Details.Parent!.Controls.OfType<ToolStrip>().Single().Items[1];
        void Select(Item x) => ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, x.Key));
        ToolStripMenuItem Option(string title) => ui.BuildMenu(ui.Current!).Items.OfType<ToolStripMenuItem>()
            .Single(i => i.Text!.StartsWith(title, StringComparison.Ordinal));
        void RefreshAfter(Action trigger)
        {
            int before = f.Reads;
            trigger();
            WaitFor(() => f.Reads > before && !ui.Busy);
        }
        void Check(Item x, string action, string label)
        {
            bool connected = x.Connected;
            Assert(ui.Current == x && tab.Enabled == connected && status.Enabled == connected &&
                (x.Vpn ? !ui.Toggle.Visible && toolbar.Items.OfType<ToolStripButton>().Any(b => b.Visible && b.Enabled && b.Text == action)
                    : ui.Toggle.Text == action && ui.Toggle.Enabled) &&
                Option(action).Enabled && Option("Status").Enabled == connected, label + " updates tab, toolbar and menu");
        }

        Select(lan);
        Check(lan, "Enable", "Disabled Ethernet");
        using (var gate = new ManualResetEventSlim())
        {
            f.HoldRead = gate;
            int before = f.Reads;
            ui.ConnectionChanged();
            WaitFor(() => f.Reads > before);
            var popup = ui.BuildMenu(lan);
            var rightClick = typeof(TreeView).GetMethod("OnNodeMouseClick",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            void OpenMenu()
            {
                var node = ui.Tree.SelectedNode!;
                rightClick.Invoke(ui.Tree, [new TreeNodeMouseClickEventArgs(node, MouseButtons.Right, 1, node.Bounds.X, node.Bounds.Y)]);
                Application.DoEvents();
            }
            for (int i = 0; i < 5; i++)
            {
                OpenMenu();
                Assert(popup.Visible && ui.Busy, $"Right-click {i + 1} opens the menu during background refresh");
                popup.Close();
            }
            Select(vpn);
            Assert(ui.Current == vpn && ui.Busy, "Selection leaves Ethernet without waiting on a read");
            Select(lan);
            OpenMenu();
            f.HoldRead = null;
            gate.Set();
            WaitFor(() => !ui.Busy);
            Assert(popup.Visible, "Finishing a background read leaves the open menu in place");
            popup.Close();
            OpenMenu();
            var replacement = new Item(lan.Key, lan.Name)
            {
                HasAlias = true, ShellListed = true, AdminKnown = true, Present = true,
                Disabled = true, State = "Disabled", Menu = [.. lan.Menu, new("properties", "Properties")]
            };
            f.Data = new Inventory();
            f.Data.Items[lan.Key] = replacement;
            f.Data.Items[vpn.Key] = vpn;
            RefreshAfter(ui.ConnectionChanged);
            Assert(!popup.Visible && Option("Properties").Enabled, "Changed commands invalidate only the outdated popup");
            lan = replacement;
        }
        Assert(WindowsStore.MenuOutOfDate(lan, [new("disable", "Disable")]) &&
            !WindowsStore.MenuOutOfDate(lan, lan.Menu), "Detects stale Disable for a disabled adapter");
        lan.State = "Disconnected";
        var enable = Option("Enable");
        RefreshAfter(() =>
        {
            enable.PerformClick();
            lan.Menu = [new("disable", "Disable"), new("status", "Status", false)];
        });
        Assert(!lan.Disabled, "Enable targets the selected adapter");
        Check(lan, "Disable", "Enabled Ethernet awaiting link");
        Assert(WindowsStore.MenuOutOfDate(lan, [new("enable", "Enable")]) &&
            !WindowsStore.MenuOutOfDate(lan, lan.Menu), "Enabled and disconnected is distinct from disabled");
        lan.Online = true;
        lan.State = "Connected";
        lan.Menu = [new("disable", "Disable"), new("status", "Status")];
        RefreshAfter(ui.ConnectionChanged);
        Check(lan, "Disable", "Ethernet link up");
        lan.Online = false;
        lan.State = "Disconnected";
        lan.Menu = [new("disable", "Disable"), new("status", "Status", false)];
        RefreshAfter(ui.ConnectionChanged);
        Check(lan, "Disable", "Ethernet link down");
        Select(vpn);
        Check(vpn, "Connect", "VPN offline");
        Assert(Option("Connect").Text == "Connect", "VPN menu uses a single action label");
        RefreshAfter(() =>
        {
            Option("Connect").PerformClick();
            vpn.Online = true;
            vpn.State = "Connected";
            vpn.Menu = [new("connect", "Connect / Disconnect"), new("status", "Status")];
            WindowsStore.PrepareVpnMenu(vpn);
        });
        Check(vpn, "Disconnect", "VPN connected");
        Assert(f.DirectVpnCalls == 1 && f.Invocations.Last().Verb == "connect", "VPN Connect bypasses the Windows network picker");
        toolbar.Items.OfType<ToolStripButton>().Single(b => b.Text == "Disconnect").PerformClick();
        Assert(f.DirectVpnCalls == 2 && f.Invocations.Last().Verb == "disconnect", "Toolbar disconnects the selected session directly");
        Assert(WindowsStore.MenuOutOfDate(vpn, [new("status", "Status", false)]) &&
            !WindowsStore.MenuOutOfDate(vpn, vpn.Menu), "Detects stale VPN Status regardless of the connect verb");
        vpn.Online = false;
        vpn.State = "Disconnected";
        vpn.Menu = [new("connect", "Connect / Disconnect"), new("status", "Status", false)];
        WindowsStore.PrepareVpnMenu(vpn);
        RefreshAfter(ui.ConnectionChanged);
        Check(vpn, "Connect", "VPN disconnected outside the app");
        ui.Close();
    }

    static void TestWirelessCommand()
    {
        var f = new Fake { HoldCommand = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var wifi = f.Add(Kind.Connection, "Wi-Fi");
        wifi.ShellListed = wifi.Online = true;
        wifi.Menu = [new("showwirelessdialog", "Connect / Disconnect", true, true)];
        var lan = f.Add(Kind.Connection, "Ethernet");
        lan.ShellListed = lan.Online = true;
        using var ui = new Browser(f);
        ui.Show();
        ui.Tree.ExpandAll();
        Application.DoEvents();
        void Select(Item x) => ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, x.Key));
        Select(wifi);
        void OpenWifi() => ui.BuildMenu(wifi).Items.OfType<ToolStripMenuItem>().First().PerformClick();
        OpenWifi();
        OpenWifi();
        Assert(f.Invocations.Count == 1 && f.Invocations[0].Verb == "showwirelessdialog",
            "Repeated Wi-Fi clicks do not queue multiple pickers");
        Select(lan);
        int before = f.Reads;
        ui.ConnectionChanged();
        WaitFor(() => f.Reads > before && !ui.Busy);
        Assert(ui.Current == lan && !f.HoldCommand.Task.IsCompleted,
            "Selection and link changes work while the Wi-Fi command is pending");
        before = f.Reads;
        f.HoldCommand.SetResult();
        WaitFor(() => f.Reads > before && !ui.Busy);
        Assert(ui.Current == lan, "Wi-Fi completion preserves the new selection");
        ui.Close();

        // Use only a child instance of the tests. No native command or real adapter.
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--stall-menu-test")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        })!;
        bool timedOut = false;
        try { WindowsStore.ReadMenuReply(child, TimeSpan.FromMilliseconds(300)); }
        catch (TimeoutException) { timedOut = true; }
        Assert(timedOut && child.WaitForExit(3000), "Timed-out menu helper exits without a lingering process");
    }

    static void TestConnectionMenu()
    {
        var f = new Fake();
        var lan = f.Add(Kind.Connection, "Ethernet");
        lan.ShellListed = true; lan.Device = @"PCI\SAMPLE";
        lan.Menu = [new("status", "Status", true, true), new("repair", "Diagnose"),
            new("delete", "Delete", false), new("properties", "Properties")];
        var vpn = f.Add(Kind.Connection, "Work VPN");
        vpn.Vpn = true; vpn.ShellListed = true; vpn.HasAlias = false; vpn.State = "Disconnected";
        vpn.Menu = [new("connect", "Connect / Disconnect", true, true), new("status", "Status", false),
            new("setdefault", "Set as Default Connection"), new("copy", "Create Copy"), new("link", "Create Shortcut"),
            new("delete", "Delete"), new("rename", "Rename"), new("properties", "Properties")];

        WindowsStore.PrepareVpnMenu(vpn);
        using var ui = new Browser(f);
        ui.Show(); Application.DoEvents();
        var group = ui.Tree.Nodes[0].Nodes[1];
        Assert(group.Text == "Network Connections", "Connection folder uses Windows name");
        group.Expand();
        var toolbar = ui.Controls.OfType<ToolStrip>().Single();
        ToolStripButton Button(string name) => toolbar.Items.OfType<ToolStripButton>().Single(b => b.Text == name);
        ToolStripMenuItem Option(ContextMenuStrip menu, string title) => menu.Items.OfType<ToolStripMenuItem>()
            .Single(m => m.Text?.Replace("&", "").StartsWith(title, StringComparison.Ordinal) == true);
        void Select(Item x) => ui.Tree.SelectedNode = group.Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, x.Key));
        Select(lan);
        var menu = ui.BuildMenu(lan);
        Assert(!Button("Delete").Enabled && !Option(menu, "Delete").Enabled && Option(menu, "Uninstall").Enabled,
            "Disabled shell Delete is separate from device uninstall");
        Button("Delete").PerformClick();
        Assert(f.Invocations.Count == 0 && f.Data.Items.ContainsKey(lan.Key), "Disabled Delete cannot remove a device");
        Button("Status").PerformClick();
        Option(menu, "Diagnose").PerformClick();
        Assert(f.Invocations.Select(c => c.Verb).SequenceEqual(["status", "repair"]), "Status and Diagnose use native verbs");
        Select(vpn);
        menu = ui.BuildMenu(vpn);
        Assert(!Button("Status").Enabled && !Option(menu, "Status").Enabled && Button("Delete").Enabled &&
            !Button("Diagnose").Available, "Disconnected VPN exposes only its own actions");
        Assert(Option(menu, "Connect").Font.Bold && Option(menu, "Create Copy").Enabled &&
            Option(menu, "Set as Default").Enabled, "VPN default, copy and default-connection commands");
        Button("Edit").PerformClick();
        Option(menu, "Properties").PerformClick();
        Option(menu, "Edit").PerformClick();
        Button("Properties").PerformClick();
        Assert(f.Invocations.Count == 6 && f.Invocations.Skip(2).All(c => c.Key == vpn.Key && c.Verb == "properties"),
            "VPN Edit and Properties both open the selected connection sheet");
        Option(menu, "Create Shortcut").PerformClick();
        Assert(f.Invocations.Last().Verb == "link", "Shortcut uses the shell link command");
        foreach (string verb in new[] { "connect", "copy", "setdefault" })
        {
            var title = vpn.Menu.Single(command => command.Verb == verb).Title;
            Option(ui.BuildMenu(vpn), title).PerformClick();
            WaitFor(() => !ui.Busy);
            Assert(f.Invocations.Last() == (vpn.Key, verb, null), "VPN menu routes " + title);
        }
        Option(ui.BuildMenu(vpn), "Rename").PerformClick();
        Application.DoEvents();
        var box = SendMessage(ui.Tree.Handle, 0x110f, 0, 0);
        Assert(box != 0 && SetWindowText(box, "Renamed VPN"), "VPN rename uses the inline editor");
        ui.Tree.SelectedNode!.EndEdit(false);
        WaitFor(() => !ui.Busy && vpn.Name == "Renamed VPN");
        Assert(f.Invocations.Last() == (vpn.Key, "rename", "Renamed VPN"), "VPN rename targets the phonebook entry");
        ui.Close();
    }

    static void TestWifi()
    {
        Assert(WifiDetails.Radio(5745) == ("5 GHz", 149) && WifiDetails.Radio(2412) == ("2.4 GHz", 1) &&
            WifiDetails.Radio(5955) == ("6 GHz", 1) && WifiDetails.Radio(2484).Channel == 14 &&
            WifiDetails.Radio(5935).Channel == 2 && WifiDetails.Radio(0).Channel == 0, "Channel numbers need the band");
        Assert(WifiDetails.Protocol(10) == "Wi-Fi 6 (802.11ax)" && WifiDetails.Protocol(11).Contains("802.11be") &&
            WifiDetails.Security(9, 4) == "WPA3-Personal" && WifiDetails.Security(7, 4) == "WPA2-Personal" &&
            WifiDetails.Security(1, 0) == "Open" && WifiDetails.Security(1, 0x101).Contains("WEP"), "WLAN protocol and security");

        var f = new Fake();
        var wifi = f.Add(Kind.Connection, "Renamed wireless");
        wifi.Type = "Wi-Fi";
        wifi.State = "Disconnected";
        wifi.ShellListed = true;
        static byte[] ShellIcon(Color color)
        {
            using var image = new Bitmap(18, 18);
            using (var g = Graphics.FromImage(image)) g.Clear(color);
            using var stream = new MemoryStream();
            image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        }
        wifi.ShellIcon = ShellIcon(Color.Green);
        using var ui = new Browser(f);
        ui.Show(); Application.DoEvents();
        bool ShowsRed()
        {
            var node = ui.Tree.Nodes[0].Nodes[1].Nodes[0];
            using var icon = (Bitmap)ui.Tree.ImageList!.Images[node.ImageIndex];
            for (int y = icon.Height / 2; y < icon.Height; y++)
                for (int x = 0; x < icon.Width / 2; x++)
                    if (icon.GetPixel(x, y) is { A: > 100, R: > 150, G: < 130, B: < 130 }) return true;
            return false;
        }
        Assert(ShowsRed(), "Disconnected Wi-Fi shows a red X even with a stale connected shell icon");
        wifi.ShellIcon = ShellIcon(Color.Red);
        wifi.Online = true;
        wifi.WifiSignal = 72;
        wifi.Connection.AddRange([("Protocol", "Wi-Fi 6 (802.11ax)"), ("Signal quality", "72%")]);
        ui.Reload(); WaitFor(() => !ui.Busy);
        ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes[0];
        ui.Switch(Browser.ConnectionView);
        Assert(!ShowsRed() && ui.Details.Items[0].SubItems[1].Text == "Wi-Fi 6 (802.11ax)", "F5 replaces a stale wireless icon and displays the protocol");
        wifi.WifiSignal = null;
        ui.Reload(); WaitFor(() => !ui.Busy);
        Assert(!ShowsRed(), "Unavailable signal data still shows a connected Wi-Fi icon");
        var tabs = ui.Details.Parent!.Controls.OfType<ToolStrip>().Single();
        var connection = (ToolStripButton)tabs.Items[1];
        void Notify()
        {
            var reads = f.Reads;
            Task.Run(() => { ui.ConnectionChanged(); ui.ConnectionChanged(); }).GetAwaiter().GetResult();
            WaitFor(() => f.Reads > reads && !ui.Busy);
            Assert(f.Reads == reads + 1, "Wi-Fi notification burst triggers one refresh");
        }
        wifi.Online = false;
        wifi.ShellIcon = ShellIcon(Color.Green);
        Notify();
        Assert(ShowsRed() && !connection.Enabled && Equals(ui.Tree.SelectedNode?.Tag, wifi.Key),
            "Automatic disconnect restores the red X and disables Connection without losing selection");
        wifi.Online = true;
        wifi.State = "Connected";
        wifi.ShellIcon = ShellIcon(Color.Red);
        Notify();
        Assert(!ShowsRed() && connection.Checked, "Automatic reconnect restores Connection and clears the red X");
        ui.Close();
    }

    static void TestConnectionDetails(string[] args)
    {
        Assert(WindowsStore.LinkSpeed(10_000_000_000, 10_000_000_000) == "10/10 Gbps" &&
            WindowsStore.LinkSpeed(2_500_000_000, 2_500_000_000) == "2500/2500 Mbps" &&
            WindowsStore.LinkSpeed(866_700_000, 433_300_000) == $"{866.7:0.###}/{433.3:0.###} Mbps",
            "Receive and transmit link speeds preserve both rates");
        Assert(WindowsStore.LeaseTime(0) == "" && WindowsStore.LeaseTime(-1) == "" && WindowsStore.LeaseTime(null) == "" &&
            WindowsStore.LeaseTime(1797216112) == DateTimeOffset.FromUnixTimeSeconds(1797216112).LocalDateTime.ToString("G"),
            "Current lease timestamps use local time and skip missing or infinite values");
        (string, string)[] extras = [("DHCP Server", "192.0.2.1"), ("Current lease start", WindowsStore.LeaseTime(1797216112))];
        var f = new Fake();
        var active = f.Add(Kind.Connection, "LAN");
        var other = f.Add(Kind.Connection, "Work VPN");
        var offline = f.Add(Kind.Connection, "Spare");
        var profile = f.Add(Kind.Network, "Studio LAN");
        active.Hardware = "Example 10GbE Controller"; active.Manufacturer = "Example Devices";
        active.Mac = "02-00-00-00-00-01"; active.Driver = "1.2.3.4";
        offline.Manufacturer = "Example Devices"; offline.State = "Disconnected";
        f.Data.Link(profile.Key.Id, active.Key.Id, null, true);
        other.Vpn = other.Online = true;
        other.Connection.Add(("IPv4 address", "192.0.2.30"));
        active.Connection.AddRange([("IP assignment", "Automatic (DHCP)"), ("DNS server assignment", "Automatic (DHCP)"),
            ("Link speed (receive/transmit)", "10/10 Gbps"), ("IPv4 address", "192.0.2.10/24 (Preferred)"),
            ("IPv4 DNS server", "192.0.2.1 (Unencrypted)")]);
        active.AdditionalFields.AddRange(extras);
        var dir = Directory.CreateTempSubdirectory("NetworkTool-Connection-");
        string path = Path.Combine(dir.FullName, "layout.json");
        try
        {
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                ui.Tree.ExpandAll();
                var tabs = ui.Details.Parent!.Controls.OfType<ToolStrip>().Single();
                var tab = (ToolStripButton)tabs.Items[1];
                Assert(tab.Text == "Connection" && !tab.Available, "Saved network profiles keep their existing tabs");
                void Select(Item item) => ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, item.Key));
                bool Has(string name, string value) => ui.Details.Items.Cast<ListViewItem>().Any(r => r.Text == name && r.SubItems[1].Text == value);
                Select(offline);
                Assert(tab.Available && !tab.Enabled && Has("Manufacturer", offline.Manufacturer), "Disconnected device shows manufacturer with Connection disabled");
                Select(active);
                tab.PerformClick();
                Assert(tab.Checked && Has("DHCP Server", "192.0.2.1") && Has("Physical address (MAC)", "02:00:00:00:00:01") &&
                    Has("Manufacturer", active.Manufacturer) && Has("Driver version", active.Driver), "Connection tab shows device and DHCP properties");
                if (args.Contains("--dialog-images")) Capture(ui, "connection-" + Application.ColorMode);
                Select(offline);
                Assert(!tab.Enabled && !tab.Checked && !Has("DHCP Server", "192.0.2.1"), "Disconnect hides previous details");
                Select(other);
                Assert(tab.Checked && Has("IPv4 address", "192.0.2.30"), "Connection preference follows active connections");
                Select(active);
                active.Disabled = true;
                ui.Reload(); WaitFor(() => !ui.Busy);
                Assert(!tab.Enabled && !tab.Checked, "Refresh disables Connection even with stale online flag");
                ui.Close();
            }
            active.Disabled = false;
            using var again = new Browser(f, path);
            again.Show(); Application.DoEvents();
            Assert(again.Details.Items.Cast<ListViewItem>().Any(row => row.Text == "DHCP Server"), "Connection preference survives disabled fallback and restart");
            again.Close();
        }
        finally { File.Delete(path); dir.Delete(); }
    }

    static void TestTabPreferences()
    {
        var dir = Directory.CreateTempSubdirectory("NetworkTool-Tabs-");
        var path = Path.Combine(dir.FullName, "layout.json");
        try
        {
            var f = new Fake();
            foreach (string name in new[] { "A", "B" })
            {
                var network = f.Add(Kind.Network, name);
                network.Sources.Add(new("Profile", "Profile path", [("ProfileName", name)]));
                f.Add(Kind.Connection, "Adapter " + name);
            }
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                ui.Tree.ExpandAll();
                var folders = ui.Tree.Nodes[0].Nodes;
                ui.Tree.SelectedNode = folders[2].Nodes[0];
                ui.Switch(1);
                ui.Tree.SelectedNode = folders[2].Nodes[1];
                Assert(ui.Details.Items[0].Text == "ProfileName" && ui.Details.Items[0].SubItems[1].Text == "B",
                    "Registry remains selected and shows the second network's values");
                ui.Tree.SelectedNode = folders[1].Nodes[0];
                Assert(ui.Details.Columns[0].Text == "Property", "Adapters start independently on Overview");
                ui.Switch(4);
                ui.Tree.SelectedNode = folders[1].Nodes[1];
                Assert(ui.Details.Columns.Count == 6, "History follows adapter selections");
                ui.Tree.SelectedNode = folders[2].Nodes[0];
                Assert(ui.Details.Items[0].Text == "ProfileName" && ui.Details.Items[0].SubItems[1].Text == "A",
                    "Returning to Networks restores its own Registry tab");
                ui.Tree.SelectedNode = folders[1];
                ui.Close();
            }
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                var folders = ui.Tree.Nodes[0].Nodes;
                ui.Tree.SelectedNode = folders[2].Nodes[1];
                Assert(ui.Details.Items[0].Text == "ProfileName", "Network tab survives closing on a folder");
                ui.Tree.SelectedNode = folders[1].Nodes[0];
                Assert(ui.Details.Columns.Count == 6, "Adapter tab survives closing on a folder");
                ui.Close();
            }
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            json.Remove("NetworkTab"); json.Remove("AdapterTab");
            json["Tab"] = 4;
            File.WriteAllText(path, json.ToJsonString());
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                Assert(ui.Details.Columns.Count == 6, "Older layout restores the selected adapter's tab");
                ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[2].Nodes[0];
                Assert(ui.Details.Columns[0].Text == "Property", "Legacy adapter tab does not leak into Networks");
                ui.Close();
            }
            var saved = BrowserLayout.Read(path)!;
            (saved with { NetworkTab = 99 }).Save(path);
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                Assert(ui.Details.Columns[0].Text == "Property", "Unavailable saved tab falls back to Overview");
                ui.Close();
            }
        }
        finally { File.Delete(path); dir.Delete(); }
    }

    static void TestLayout(string[] args)
    {
        var dir = Directory.CreateTempSubdirectory("NetworkTool-");
        var path = Path.Combine(dir.FullName, "layout.json");
        try
        {
            var f = new Fake();
            var network = f.Add(Kind.Network, "Fictional LAN");
            network.Visibility = "Disconnected"; network.Why = "This saved profile is offline.";
            for (int i = 0; i < 100; i++) f.Add(Kind.Connection, $"Test adapter {i:000}");
            var adapter = f.Data.Sorted(Kind.Connection).First();
            f.Data.Link(network.Key.Id, adapter.Key.Id, DateTime.Now);
            File.WriteAllText(path, "{");
            Rectangle bounds;
            object first;
            using (var ui = new Browser(f, path))
            {
                bool ready = false;
                ui.VisibleChanged += (_, _) =>
                {
                    if (ui.Visible) ready = ui.Tree.SelectedNode?.Text == network.Name &&
                        ui.Details.Items.Count > 0 && ui.Links.Items.Count == 1 && ui.Links.Visible &&
                        ui.Details.Enabled && ui.Links.Enabled && ui.Details.BackColor == Style.Paper &&
                        ui.Links.BackColor == Style.Paper;
                };
                ui.Show(); Application.DoEvents();
                Assert(ready && f.Reads == 1, "First frame has themed, populated lists even with corrupt settings");
                if (args.Contains("--dialog-images")) Capture(ui, "startup-" + Application.ColorMode);
                var area = Screen.FromControl(ui).WorkingArea;
                ui.Bounds = new Rectangle(area.X + 15, area.Y + 18, Math.Min(area.Width - 35, 935), Math.Min(area.Height - 40, 605));
                bounds = ui.Bounds;
                var split = ui.Controls.OfType<SplitContainer>().Single();
                split.SplitterDistance = 263;
                split.Panel2.Controls.OfType<SplitContainer>().Single().SplitterDistance = 295;
                var groups = ui.Tree.Nodes[0].Nodes;
                groups[1].Expand(); groups[2].Collapse();
                ui.Tree.SelectedNode = groups[1].Nodes[0];
                ui.Switch(4);
                ui.Tree.TopNode = groups[1].Nodes[13];
                first = ui.Tree.TopNode!.Tag!;
                Assert(!ui.Tree.SelectedNode.IsVisible, "Selection and tree scroll are independent");
                ui.Close();
            }
            var saved = BrowserLayout.Read(path)!;
            Assert(!File.ReadAllText(path).Contains(adapter.Name), "Layout omits device names");
            var lost = saved with { X = -900000, Y = -900000 };
            var safe = lost.Placement(new Size(830, 550), saved.Dpi);
            Assert(Screen.FromRectangle(safe).WorkingArea.Contains(safe), "Missing monitor falls back to visible working area");
            adapter.Name = "Renamed adapter";
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                Assert(ui.Bounds == bounds, $"Restored position and size {ui.Bounds}, expected {bounds}");
                var split = ui.Controls.OfType<SplitContainer>().Single();
                Assert(split.SplitterDistance == saved.LeftWidth &&
                    split.Panel2.Controls.OfType<SplitContainer>().Single().SplitterDistance == saved.TopHeight, "Restored pane dividers");
                var root = ui.Tree.Nodes[0];
                Assert(root.IsExpanded && root.Nodes[1].IsExpanded && !root.Nodes[2].IsExpanded, "Restored both folder states");
                Assert(Equals(ui.Tree.SelectedNode?.Tag, adapter.Key) && ui.Details.Columns.Count == 6, "Restored renamed adapter by ID and History tab");
                Assert(Equals(ui.Tree.TopNode?.Tag, first), $"Restored independent first visible row {ui.Tree.TopNode?.Text}");
                ui.Reload();
                Assert(ui.Details.Enabled && ui.Links.Enabled, "Refresh keeps native lists enabled");
                WaitFor(() => !ui.Busy);
                Assert(Equals(ui.Tree.TopNode?.Tag, first), "Refresh keeps tree scroll position");
                ui.WindowState = FormWindowState.Maximized;
                Application.DoEvents();
                ui.Close();
            }
            var maximized = BrowserLayout.Read(path)!;
            f.Data.Items.Remove(adapter.Key);
            f.Data.Link(network.Key.Id, f.Data.Sorted(Kind.Connection).First().Key.Id, DateTime.Now);
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                Assert(ui.WindowState == FormWindowState.Maximized, "Restored maximized window");
                var topHeight = ui.Controls.OfType<SplitContainer>().Single().Panel2.Controls.OfType<SplitContainer>().Single().SplitterDistance;
                Assert(topHeight == maximized.TopHeight, $"Maximized divider at {topHeight}, expected {maximized.TopHeight}");
                Assert(Equals(ui.Tree.SelectedNode?.Tag, Kind.Connection), "Missing device falls back to its folder");
                ui.WindowState = FormWindowState.Normal;
                Application.DoEvents();
                Assert(ui.Bounds == bounds, $"Restored normal bounds after maximizing {ui.Bounds}, expected {bounds}");
                ui.Tree.Nodes[0].Collapse(true);
                Application.DoEvents();
                Assert(!ui.Tree.Nodes[0].IsExpanded, "Root can be collapsed before closing");
                ui.Close();
            }
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                Assert(!ui.Tree.Nodes[0].IsExpanded && ui.Tree.SelectedNode == ui.Tree.Nodes[0], $"Collapsed root is distinct from Networks folder (open={ui.Tree.Nodes[0].IsExpanded}, selected={ui.Tree.SelectedNode?.Text}, saved={BrowserLayout.Read(path)?.RootOpen})");
                ui.Tree.Nodes[0].Expand();
                var networks = ui.Tree.Nodes[0].Nodes[2];
                networks.Expand();
                ui.Tree.SelectedNode = networks.Nodes[0];
                ui.WindowState = FormWindowState.Minimized;
                Application.DoEvents();
                ui.Close();
            }
            using (var ui = new Browser(f, path))
            {
                ui.Show(); Application.DoEvents();
                Assert(ui.WindowState == FormWindowState.Normal && ui.Bounds == bounds, "Closing minimized restores usable normal window");
                Assert(Equals(ui.Tree.SelectedNode?.Tag, network.Key) && ui.Links.Visible, "Reopened saved network with its associated list");
                ui.Close();
            }
        }
        finally { File.Delete(path); dir.Delete(); }
    }
    static void TestProfileCategory()
    {
        var id = Guid.NewGuid();
        var profile = new Item(new Key(Kind.Network, id), "Sample hotspot") { Category = 0 };
        var change = new Change(profile.Name, "", 1, false);
        var missing = new COMException("Connection unavailable", unchecked((int)0x800708CA));
        var original = new TestNetwork(id, profile.Name, 0) { Failure = missing };
        var saved = new TestNetwork(id, profile.Name, 1);
        bool Accepted(Func<INet> fresh)
        {
            int reads = 0;
            try
            {
                WindowsStore.UpdateProfile(profile, change, key =>
                    key != id ? throw new Exception("Unexpected profile ID") : ++reads == 1 ? original : fresh());
                return true;
            }
            catch (Exception e) when (ReferenceEquals(e, original.Failure)) { return false; }
        }
        Assert(Accepted(() => saved) && original.Writes == 1, "Offline category verified on a fresh profile without retrying");
        Assert(!Accepted(() => original), "A category that stayed public still reports failure");
        Assert(!Accepted(() => new TestNetwork(Guid.NewGuid(), profile.Name, 1)), "Wrong profile ID cannot confirm the change");
        Assert(!Accepted(() => new TestNetwork(id, profile.Name, 1) { Online = true }), "Connected profile does not mask a category error");
        Assert(!Accepted(() => throw new InvalidOperationException()), "Failed verification preserves the original error");
        original.Failure = new UnauthorizedAccessException();
        Assert(!Accepted(() => saved), "Access errors are never treated as successful edits");
        original.Failure = null;
        Assert(Accepted(() => throw new Exception("Unexpected recheck")) && original.GetCategory() == 1,
            "Successful category edits use the normal refresh");
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--stall-menu-test"]) { Thread.Sleep(10000); return 0; }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args is [WindowsStore.MenuMode]) { WindowsStore.RunMenuRequest(false); return 0; }
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetColorMode(args.Contains("--light") ? SystemColorMode.Classic :
            args.Contains("--dark") ? SystemColorMode.Dark : SystemColorMode.System);
        Control.CheckForIllegalCrossThreadCalls = true;
        int result = 1;
        void Run(object? sender, EventArgs e)
        {
            Application.Idle -= Run;
            try { result = Execute(args); } finally { Application.ExitThread(); }
        }
        Application.Idle += Run;
        Application.Run();
        return result;
    }
    static int Execute(string[] args)
    {
        if (args.Contains("--placement")) { TestPlacement(); return 0; }
        if (args.Contains("--inspect-devices"))
        {
            var inventory = new Inventory();
            var timer = Stopwatch.StartNew();
            WindowsStore.ReadDevices(inventory);
            Console.WriteLine($"Devices: {inventory.Items.Count} in {timer.ElapsedMilliseconds} ms");
            foreach (var warning in inventory.Warnings) Console.WriteLine(warning);
            foreach (var device in inventory.Sorted(Kind.Adapter))
                Console.WriteLine($"{device.Name} | {device.Status} | {device.Visibility} | {device.Pnp?.Location} | {device.Pnp?.Service} | {device.Driver}");
            foreach (var device in inventory.Sorted(Kind.Adapter).Where(d => d.Name.Contains("10GbE")))
                for (int view = 6; view <= 11; view++)
                {
                    var page = new WindowsStore.DeviceReader().Read(device, view);
                    Console.WriteLine($"Page {view} ({page.Count}) " + string.Join(", ", page.Where((r,i) => i < 1 || r.Name is "Unavailable" or "Digital signer" or "Package file" or "Allow wake from this device" or "Allow power off to save energy").Select(r => $"{r.Name} = {r.Value}")));
                }
            return inventory.Items.Count == 0 || inventory.Warnings.Count != 0 ? 1 : 0;
        }
        if (args.Contains("--time-inventory"))
        {
            var report = new List<string>();
            try
            {
                using var watch = new ConnectionWatch(() => { });
                report.Add($"Interface notifications: {watch.InterfacesActive}, Wi-Fi: {watch.WifiActive}, VPN: {watch.VpnActive}");
                Task.Run(() =>
                {
                    var timer = new Stopwatch();
                    var store = new WindowsStore { ReadStep = label =>
                    {
                        report.Add($"{label,-20} {timer.Elapsed.TotalMilliseconds,7:F1} ms");
                        timer.Restart();
                    }};
                    for (int i = 0; i < 4; i++)
                    {
                        timer.Restart();
                        var total = Stopwatch.StartNew();
                        var data = store.Read();
                        report.Add($"Read {i+1}: {total.Elapsed.TotalMilliseconds:F1} ms, {data.Items.Count} items, {data.Items.Values.Count(x => x.Hidden == true)} hidden, {data.History.Count} history, {data.Warnings.Count} warnings");
                    }
                }).GetAwaiter().GetResult();
            }
            catch (Exception e) { report.Add(e.GetType().Name + ": " + e.Message); return 1; }
            finally
            {
                foreach (var line in report) Console.WriteLine(line);
                if (args.Contains("--save-timing"))
                    File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "inventory-timing.txt"), report);
            }
            return 0;
        }
        if (args.Contains("--selection")) { TestSelections(args); return 0; }
        if (args.Contains("--menus"))
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            foreach (dynamic entry in shell.NameSpace(49).Items())
            {
                var item = new Item(new Key(Kind.Connection, Guid.NewGuid()), (string)entry.Name) { ShellListed = true };
                var actions = WindowsStore.NativeActions(item, 0);
                Assert(actions.Length != 0 && actions.All(a => a.Verb != "createbridge"),
                    item.Name + " " + string.Join(", ", actions.Select(a => a.Verb + (a.Enabled ? "" : " (disabled)"))));
            }
            return 0;
        }
        // Generate the README preview entirely from fictional records.
        if (args.Contains("--preview"))
        {
            var demo = new Fake();
            var lan = demo.Add(Kind.Network, "Studio LAN");
            lan.Description = "Office network";
            lan.NlmListed = true;
            lan.Created = new DateTime(2026, 3, 5, 9, 15, 0);
            lan.Last = new DateTime(2026, 12, 12, 10, 32, 0);
            lan.Type = "Ethernet";
            lan.Signatures.Add(new Signature("Example", "02-00-00-00-00-01", "studio.example", "Network 2"));
            var wired = demo.Add(Kind.Connection, "Ethernet 10G");
            var wifi = demo.Add(Kind.Connection, "Wi-Fi");
            var usb = demo.Add(Kind.Connection, "USB Ethernet");
            wifi.Type = "Wi-Fi";
            wifi.State = usb.State = "Disconnected";
            foreach (var item in new[] { wired, wifi, usb })
            {
                item.ShellListed = true;
                item.Installed = true;
            }
            demo.Data.Link(lan.Key.Id, wired.Key.Id, null, true);
            demo.Data.Link(lan.Key.Id, wifi.Key.Id, lan.Last.Value.AddHours(-2));
            demo.Data.Link(lan.Key.Id, usb.Key.Id, lan.Last.Value.AddDays(-3));
            demo.Data.Link(demo.Add(Kind.Network, "Guest Wi-Fi").Key.Id, wifi.Key.Id, lan.Created);
            demo.Data.Link(demo.Add(Kind.Network, "Workshop").Key.Id, usb.Key.Id, lan.Created);
            demo.Add(Kind.Network, "Phone hotspot");
            foreach (var item in demo.Data.Items.Values) WindowsStore.Describe(item, true);
            DemoDevice(demo, "Studio 10GbE Controller", wired);
            DemoDevice(demo, "Wireless LAN Controller", wifi);
            DemoDevice(demo, "USB Ethernet Controller", usb, true);
            usb.Disabled = true;
            using var view = new Browser(demo) { ReadPageOverride = (_, _) => [] };
            view.ClientSize = new Size(1240, 855);
            foreach (var bar in view.Controls.OfType<ToolStrip>())
                foreach (var label in bar.Items.OfType<ToolStripLabel>()) label.Text = "DESKTOP";
            view.Show();
            WaitFor(() => view.Tree.Nodes.Count != 0 && view.Tree.Enabled);
            view.Tree.ExpandAll();
            view.Tree.SelectedNode = view.Tree.Nodes[0].Nodes[2].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, lan.Key));
            Capture(view, "sample-view");
            view.Close();
            return 0;
        }
        if (args.Contains("--inspect-vpn-settings"))
        {
            var snapshot = new Inventory();
            Task.Run(() =>
            {
                WindowsStore.ReadVpnConnections(snapshot);
                WindowsStore.Visibility(snapshot);
                new WindowsStore().RefreshStaleMenus(snapshot);
            }).GetAwaiter().GetResult();
            using var view = new Browser(new Fake { Data = snapshot });
            view.Show();
            view.Tree.ExpandAll();
            foreach (var x in snapshot.Items.Values.Where(x => x.Vpn))
            {
                view.Tree.SelectedNode = view.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, x.Key));
                Application.DoEvents();
                var displayed = view.Details.Items.Cast<ListViewItem>()
                    .Select(row => (row.Text, row.SubItems[1].Text)).ToArray();
                Assert(x.VpnFields.Where(f => f.Value.Length != 0).All(f => displayed.Contains(f)),
                    $"{x.Type} Overview renders all VPN fields ({displayed.Length} rows)");
                if (x.HasProperties && x.State is "Connected" or "Disconnected")
                {
                    string command = x.Connected ? "Disconnect" : "Connect";
                    Assert(view.BuildMenu(x).Items.OfType<ToolStripMenuItem>().Any(b => b.Text == command && b.Enabled),
                        "VPN menu offers " + command);
                }
                Console.WriteLine($"{x.Type} {x.Status}, session={VpnRas.FindSession(x) != 0}, verbs={string.Join(",", x.Menu.Select(a => a.Verb))}");
                foreach (var (label, value) in x.VpnFields)
                    if (label is "VPN type" or "Type of sign-in info" or "Internet Connection Sharing" or
                        "IPv4 enabled" or "IPv6 enabled" or "Split tunneling" or "IPv4 remote default gateway")
                        Console.WriteLine($"  {label}: {value}");
                Assert(x.VpnFields.All(p => p.Name != "Password" || p.Value == "Managed by Windows (hidden)"),
                    "VPN password row only contains a fixed placeholder");
                Assert(!x.VpnFields.Any(p => p.Name is "VPN details" or "Windows dial-up settings"), "No profile read errors");
                Assert(x.VpnFields.Any(p => p.Name == "VPN device") && x.VpnFields.Any(p => p.Name == "Server name or address"), "Provider and native VPN fields");
            }
            view.Close();
            foreach (var warning in snapshot.Warnings) Console.WriteLine(warning);
            return snapshot.Warnings.Count == 0 ? 0 : 1;
        }
        if (args.Contains("--inspect-adapters"))
        {
            var snapshot = new Inventory();
            using var interfaces = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}")!;
            foreach (string id in interfaces.GetSubKeyNames())
            {
                if (!Guid.TryParse(id, out var guid)) continue;
                using var connection = interfaces.OpenSubKey(id + @"\Connection");
                if (connection?.GetValue("Name") is not string name) continue;
                var key = new Key(Kind.Connection, guid);
                snapshot.Items[key] = new Item(key, name) { HasAlias = true, Device = connection.GetValue("PnpInstanceId") as string ?? "" };
            }
            Task.Run(() => WindowsStore.Visibility(snapshot)).GetAwaiter().GetResult();
            if (args.Contains("--with-devices"))
            {
                WindowsStore.ReadVpnConnections(snapshot, details: false);
                var networks = WindowsStore.Manager().GetNetworks(3);
                while (true)
                {
                    Marshal.ThrowExceptionForHR(networks.Next(1, out var network, out var fetched));
                    if (fetched == 0) break;
                    var profileKey = new Key(Kind.Network, network.GetNetworkId());
                    snapshot.Items[profileKey] = new Item(profileKey, network.GetName());
                }
                WindowsStore.ReadConnections(snapshot);
                WindowsStore.ReadDevices(snapshot);
                WindowsStore.RelatedRegistry(snapshot);
                Console.WriteLine($"Root: {snapshot.MachineSources.Count} sources, machine values: " +
                    string.Join(", ", snapshot.MachineSources.SelectMany(s => s.Values.Select(v => v.Name))));
                Console.WriteLine($"Items with policies: {snapshot.Items.Values.Count(i => i.Sources.Any(s => s.Section != Section.Registry))}");
                var devices = snapshot.Sorted(Kind.Adapter).ToArray();
                foreach (var device in devices)
                    Console.WriteLine(device.Name + " → " + string.Join(", ", snapshot.Relationships(device).Select(r => r.Target.Name)));
                if (args.Contains("--images"))
                {
                    using var ui = new Browser(new Fake { Data = snapshot });
                    ui.Show();
                    var group = ui.Tree.Nodes[0].Nodes[0];
                    group.Expand();
                    ui.Tree.SelectedNode = group.Nodes.Cast<TreeNode>().First(n => n.Text.Contains("10GbE"));
                    Capture(ui, "sample-device");
                    ui.Switch(6);
                    WaitFor(() => ui.Details.Columns.Count == 4);
                    Capture(ui, "sample-advanced");
                    ui.Switch(8);
                    WaitFor(() => ui.Details.Items.Count > 1);
                    Capture(ui, "sample-details");
                    WaitFor(() => !ui.LoadingDevices);
                    ui.Switch(4);
                    Capture(ui, "sample-history");
                    ui.historySource.SelectedIndex = 1;
                    Capture(ui, "sample-pnp");
                    Console.WriteLine($"Device events: {ui.Details.Items.Count}");
                    ui.historySource.SelectedIndex = 0;
                    Console.WriteLine($"Live history: {ui.Details.Items.Count} events, {ui.Details.Columns.Count} columns");
                    Assert(ui.Details.Columns.Count == 6, "Adapter History has separate ID and source columns");
                    Console.WriteLine($"Preloaded {ui.CachedPageCount} pages, {ui.DeviceReadErrors.Count()} provider errors");
                    foreach (var message in ui.DeviceReadErrors) Console.WriteLine(message);
                    Assert(ui.CachedPageCount == devices.Length * 6, "All six pages per device are cached");
                    ui.Switch(7);
                    foreach (TreeNode node in group.Nodes)
                    {
                        ui.Tree.SelectedNode = node;
                        var rows = ui.Details.Items.Cast<ListViewItem>().ToArray();
                        var files = rows.Where(r => r.Text.StartsWith("Driver file")).ToArray();
                        Console.WriteLine($"Driver files: {node.Text} → " + string.Join(", ", files.Select(r => Path.GetFileName(r.SubItems[1].Text))));
                        if (node.Text.Contains("Bluetooth") || node.Text.Contains("Wi-Fi 6") || node.Text.Contains("10GbE"))
                        {
                            foreach (var row in rows.Where(r => r.Text is "File version" or "Copyright" or "Digital signer" or "Provider" or "Catalog file"))
                                Console.WriteLine($"File field {row.Text} = {row.SubItems[1].Text}");
                            Capture(ui, node.Text.Contains("Bluetooth") ? "driver-bt" : node.Text.Contains("10GbE") ? "driver-ethernet" : "driver-wifi");
                        }
                    }
                    ui.Close();
                }
                return 0;
            }
            int targetIndex = Array.IndexOf(args, "--time-selection");
            if (targetIndex >= 0 && targetIndex + 1 < args.Length)
            {
                var target = snapshot.Sorted(Kind.Connection).Single(a => a.Name == args[targetIndex + 1]);
                Assert(target.Menu.Length > 0, "Background inventory reads shell commands");
                var other = snapshot.Sorted(Kind.Connection).First(a => a != target && a.HasProperties);
                if (args.Contains("--stale"))
                    target.Menu = [new(target.Disabled ? "disable" : "enable", "Outdated command")];
                var reader = new WindowsStore();
                Task.Run(() => reader.RefreshStaleMenus(snapshot)).GetAwaiter().GetResult();
                Assert(target.Menu.Length > 0 && !WindowsStore.MenuOutOfDate(target, target.Menu), "Menu matches live adapter");
                using var view = new Browser(new Fake { Data = snapshot });
                view.Show();
                view.Tree.ExpandAll();
                Application.DoEvents();
                foreach (var entry in new[] { other, target, other, target, other })
                {
                    var node = view.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, entry.Key));
                    var clock = Stopwatch.StartNew();
                    view.Tree.SelectedNode = node;
                    view.Refresh();
                    Application.DoEvents();
                    long selection = clock.ElapsedMilliseconds;
                    var timings = new List<long>();
                    for (int i = 0; i < (entry == target ? 5 : 1); i++)
                    {
                        clock.Restart();
                        var menu = view.BuildMenu(entry);
                        menu.Show(view.Tree, node.Bounds.Location);
                        Application.DoEvents();
                        timings.Add(clock.ElapsedMilliseconds);
                        if (!menu.Visible || menu.Items.Count == 0) throw new InvalidOperationException("Menu failed to open.");
                        menu.Close();
                    }
                    Console.WriteLine($"{entry.Name} selection={selection}ms menu(ms)={string.Join(",", timings)} state={entry.Status}");
                }
                view.Close();
                return 0;
            }
            if (args.Contains("--connection"))
            {
                foreach (var a in snapshot.Sorted(Kind.Connection).Where(a => a.ShellListed == true))
                {
                    Console.WriteLine($"{a.Name} | {a.Manufacturer} | {a.Driver} | {a.Status}");
                    foreach (var (label, value) in a.Connection.Concat(a.AdditionalFields)) Console.WriteLine($"  {label}: {value}");
                }
                foreach (var warning in snapshot.Warnings) Console.WriteLine(warning);
                return snapshot.Warnings.Count == 0 ? 0 : 1;
            }
            foreach (var a in snapshot.Sorted(Kind.Connection).Where(a => a.ShellListed == true))
                Console.WriteLine($"{a.Name}  {a.AdminState} / {a.Status}  toggle={a.CanToggle}  icon={a.ShellIcon?.Length}");
            foreach (var warning in snapshot.Warnings) Console.WriteLine(warning);
            if (args.Contains("--images"))
            {
                using var preview = new Browser(new Fake { Data = snapshot });
                preview.Show();
                WaitFor(() => preview.Tree.Nodes.Count != 0 && preview.Tree.Enabled);
                preview.Tree.Nodes[0].Nodes[1].Expand();
                preview.Tree.SelectedNode = preview.Tree.Nodes[0].Nodes[1];
                Capture(preview, "adapter-states");
                if (snapshot.Items.Values.FirstOrDefault(i => i.ConnectedWifi) is { } wifiItem)
                {
                    preview.Tree.SelectedNode = preview.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(n => Equals(n.Tag, wifiItem.Key));
                    preview.Switch(Browser.ConnectionView);
                    Capture(preview, "connected-wifi-" + Application.ColorMode);
                }
                preview.Close();
            }
            return snapshot.Warnings.Count == 0 ? 0 : 1;
        }
        if (args.Contains("--inspect-vpn") || args.Contains("--inspect-history"))
        {
            // Only saved connection names, IDs and successful associations. No admin registry reads.
            var snapshot = new Inventory();
            WindowsStore.ReadVpnConnections(snapshot, details: false);
            var manager = WindowsStore.Manager();
            var list = manager.GetNetworks(3);
            while (true)
            {
                Marshal.ThrowExceptionForHR(list.Next(1, out var net, out var fetched));
                if (fetched == 0) break;
                var key = new Key(Kind.Network, net.GetNetworkId());
                snapshot.Items[key] = new Item(key, net.GetName());
            }
            if (args.Contains("--inspect-history"))
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    if (Guid.TryParse(nic.Id, out var id))
                    {
                        var key = new Key(Kind.Connection, id);
                        snapshot.Items.TryAdd(key, new Item(key, nic.Name));
                    }
                WindowsStore.ReadConnections(snapshot);
                foreach (var profile in snapshot.Sorted(Kind.Network))
                {
                    var rows = snapshot.History.Where(h => h.Matches(profile)).ToArray();
                    var saved = WindowsStore.Manager().GetNetwork(profile.Key.Id);
                    if (saved.GetNetworkId() != profile.Key.Id || saved.GetName() != profile.Name)
                        throw new InvalidOperationException("The profile changed during inspection.");
                    profile.Category = saved.GetCategory();
                    Console.WriteLine($"{profile.Name} ({profile.CategoryName}, online={saved.Connected()}): {rows.Count(h => h.Event.Id == 10000)} connected, {rows.Count(h => h.Event.Id == 10001)} disconnected, {rows.Count(h => h.Event.Id == 20002)} category");
                    foreach (var (target, usage) in snapshot.Related(profile))
                        Console.WriteLine($"  {target.Name}: {usage.Evidence} {usage.Seen:G}");
                }
                foreach (var warning in snapshot.Warnings) Console.WriteLine(warning);
                return snapshot.Warnings.Count == 0 ? 0 : 1;
            }
            WindowsStore.ReadConnections(snapshot);
            foreach (var warning in snapshot.Warnings) Console.WriteLine(warning);
            foreach (var vpn in snapshot.Sorted(Kind.Connection))
                Console.WriteLine($"{vpn.Name} [{vpn.Type}] => {string.Join(", ", snapshot.Related(vpn).Select(r => r.Target.DisplayName))}");
            return snapshot.Warnings.Count == 0 ? 0 : 1;
        }
        if (args.Contains("--inspect"))
        {
            // The integration test only reads live data. The form receives an in-memory copy.
            try
            {
                var data = new WindowsStore().Read();
                Console.WriteLine("Live network inventory:");
                Console.WriteLine(string.Join("\n", data.Warnings));
                foreach (var x in data.Sorted())
                {
                    Console.WriteLine($"{x.Name} | {x.Status} | {x.Visibility} | properties {x.HasProperties} | {x.Sources.Count} sources | {x.Last} | {x.Hidden}");
                    if (!x.IsConnection) foreach (var row in data.Related(x)) Console.WriteLine("  " + row.Target.Name + " " + row.Use.When);
                }
                var memory = new Fake { Data = data };
                using var view = new Browser(memory);
                view.Show();
                WaitFor(() => view.Tree.Nodes.Count != 0);
                Assert(view.Tree.Nodes.Count > 0 && data.LiveKnown, "Loaded live data");
                Assert(data.Warnings.Count == 0, "No data source warnings");
                if (args.Contains("--images"))
                {
                    Capture(view, "network");
                    view.Tree.SelectedNode = view.Tree.Nodes[0].Nodes[1].Nodes[0];
                    Capture(view, "adapter");
                    view.Switch(1); Capture(view, "registry");
                    var hidden = view.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().FirstOrDefault(t => data.Items[(Key)t.Tag!].Visibility == "Hidden");
                    if (hidden != null) { view.Tree.SelectedNode = hidden; Capture(view, "hidden"); }
                }
                view.Close();
                return 0;
            }
            catch (Exception e) { Console.WriteLine(e); return 1; }
        }
        try
        {
            TestPlacement();
            TestDeviceLinks(args);
            TestProfileCategory();
            TestLayout(args);
            TestTabPreferences();
            TestConnectionDetails(args);
            TestWifi();
            TestSelections(args);
            TestConnectionMenu();
            TestConnectionChanges();
            TestWirelessCommand();
            Assert(WindowsStore.SignIn("MsChapv2", false, false, false, 0) == "Username and password" &&
                WindowsStore.SignIn("Eap", false, false, false, 13) == "Smart card or certificate" &&
                WindowsStore.SignIn("", false, true, false, 0) == "One-time password" &&
                WindowsStore.SignIn("", false, false, true, 0) == "Machine certificate", "VPN sign-in varies by authentication type");
            var f = new Fake(); var n = f.Add(Kind.Network, "Office LAN");
            var a = f.Add(Kind.Connection, "Ethernet 10G");
            var w = f.Add(Kind.Connection, "Wi-Fi");
            a.Hardware = "Realtek PCIe 10GbE Family Controller"; a.Device = "PCI\\SAMPLE"; a.ShellListed = true;
            w.Flags = 9; w.Hardware = "Microsoft Wi-Fi Direct Virtual Adapter";
            n.Signatures.Add(new("Example", "01-02-03-04-05-06", "office.example", "Network 4"));
            n.Sources.Add(new("Profile", "Profile path", [("ProfileName", "Office LAN")]));
            n.Last = DateTime.Now; n.Created = DateTime.Now.AddYears(-1);
            var date = DateTime.Now.AddDays(-1);
            f.Data.Link(n.Key.Id, w.Key.Id, date);
            f.Data.Link(n.Key.Id, w.Key.Id, date.AddDays(-1));
            f.Data.Link(n.Key.Id, Guid.NewGuid(), date);
            f.Data.Link(n.Key.Id, a.Key.Id, null, true);
            foreach (var item in f.Data.Items.Values) WindowsStore.Describe(item, true);
            Assert(f.Data.Links.Count == 2 && f.Data.Latest(w) == date, "Most recent matching pair and orphan handling");
            Assert(f.Data.Related(n).Count() == 2 && f.Data.Related(a).Single().Target == n, "Two-way navigation data");
            Assert(a.HasProperties && w.Visibility == "Hidden" && w.Why.Contains("NCF_HIDDEN"), "Driver hidden flags and native Properties availability");
            Assert(WindowsStore.DeletePaths(n).Count == 2 && WindowsStore.DeletePaths(n)[1].EndsWith(n.Key.GuidText), "Only matching signatures and selected profile in delete plan");
            Assert(WindowsStore.Date(new byte[16]) == null, "Invalid registry timestamp");
            var winter = WindowsStore.Date(Convert.FromHexString("EA070C0006000C0005001C0031000F00"));
            Assert(winter == new DateTime(2026, 12, 12, 5, 28, 49, 15) && winter.Value.Kind == DateTimeKind.Unspecified,
                "Profile time before dawn keeps the local date, time and milliseconds");
            var summer = WindowsStore.Date(Convert.FromHexString("EA070700030001000000010002000300"));
            Assert(summer == new DateTime(2026, 7, 1, 0, 1, 2, 3) && summer.Value.Kind == DateTimeKind.Unspecified,
                "Summer profile time stays on the recorded day without a daylight saving offset");
            using var wifi = new MemoryStream(Encoding.UTF8.GetBytes("<WLANProfile><name>Office</name><SSIDConfig><SSID><name>Test</name></SSID><nonBroadcast>true</nonBroadcast></SSIDConfig><MSM/></WLANProfile>"));
            Assert(WindowsStore.WifiHeader(wifi) == ("Office", "Test", true), "Wireless broadcast setting");
            bool invalid = false;
            try { Inventory.Validate(a, "Wi-Fi", f.Data); } catch (ArgumentException) { invalid = true; }
            Assert(invalid, "Duplicate name rejected");
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.Unicode, true))
            {
                writer.Write(0x67655250); writer.Write(1);
                writer.Write(Encoding.Unicode.GetBytes("[SOFTWARE\\Policies\\Microsoft\\Windows NT\\CurrentVersion\\NetworkList\0;Test\0;"));
                writer.Write(4); writer.Write((ushort)';'); writer.Write(4); writer.Write((ushort)';'); writer.Write(123); writer.Write((ushort)']');
            }
            stream.Position = 0;
            Assert(WindowsStore.ParsePolicy(stream, "test").Single().Values.Single().Value == "123", "Local policy record parsing");
            var history = new ProfileHistory(f.Data);
            var stamp = DateTime.Today.AddHours(8);
            ProfileEvent E(int id, int record, Guid profile, Guid adapter, int thread = 20) =>
                new(id, record, stamp.AddMilliseconds(record), profile, adapter, 10, thread, "Office LAN", "0");
            history.Accept(E(4002, 1, default, a.Key.Id));
            history.Accept(E(20002, 2, n.Key.Id, a.Key.Id));
            history.Accept(E(10000, 3, n.Key.Id, default));
            history.Accept(E(10001, 4, n.Key.Id, default));
            Assert(f.Data.History.Count == 3 && f.Data.History[0].Evidence == "Both IDs" &&
                f.Data.History[1].Evidence == "Inferred" && f.Data.History[2].Adapter == a.Key.Id,
                "Category, connection and paired disconnect retain independent evidence");
            history.Accept(E(4002, 5, default, w.Key.Id));
            history.Accept(E(10000, 6, n.Key.Id, default));
            Assert(f.Data.History.Last().Adapter == w.Key.Id, "Identification directly before connect provides an inferred adapter");
            history.Accept(E(10001, 7, n.Key.Id, default));
            history.Accept(E(4002, 8, default, a.Key.Id));
            history.Accept(E(10000, 9, n.Key.Id, default, 21));
            history.Accept(E(4002, 10, default, a.Key.Id));
            history.Accept(E(10000, 12, n.Key.Id, default));
            history.Accept(E(4002, 13, default, a.Key.Id));
            history.Accept(E(10000, 14, n.Key.Id, default) with { Time = stamp.AddSeconds(2) });
            Assert(f.Data.History.TakeLast(3).All(h => h.Evidence == "Profile only"),
                "Different thread, missing record and stale identification stay unassigned");
            using var ui = new Browser(f);
            ui.Show(); WaitFor(() => ui.Tree.Nodes.Count != 0 && !ui.Busy);
            Assert(ui.Tree.Nodes[0].Nodes.Count == 3 && ui.Links.Items.Count == 2, "Network tree & associations");
            ui.Switch(4);
            Assert(ui.Details.Items.Count == 8 && ui.Details.Columns.Count == 6 &&
                ui.Details.Items[0].SubItems[5].Text == "Profile only" && ui.Details.Items[0].SubItems[1].Text == "10000", "History tab lists individual events newest first");
            if (args.Contains("--dialog-images")) Capture(ui, "history-" + Application.ColorMode);
            ui.Switch(1); Assert(ui.Details.Items[0].SubItems[1].Text == n.Name, "Registry section");
            ui.Switch(2); ui.Switch(3);
            Assert(!ui.HasTab(2) && !ui.HasTab(3) && ui.Details.Items[0].Text == "ProfileName", "Empty policy tabs are omitted and cannot be activated");
            ui.Switch(0);
            var rect = ui.Links.Items[0].Bounds;
            typeof(Control).GetMethod("OnMouseClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(ui.Links, [new MouseEventArgs(MouseButtons.Left, 1, rect.Left + 10, rect.Top + 4, 0)]);
            Assert(ui.Links.Items.Count == 1 && ui.Links.Items[0].Text == n.Name, "Adapter to profile");
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var key = typeof(Browser).GetMethod("ProcessCmdKey", flags)!;
            void Press(Keys code) => key.Invoke(ui, [new Message(), code]);
            ui.Switch(4);
            Assert(ui.Details.Items.Count == 3 && ui.Details.Items[0].SubItems[4].Text == n.Name, "Adapter history excludes unassigned profile events");
            Press(Keys.Alt | Keys.Left);
            Assert(ui.Tree.SelectedNode!.Text == n.Name, "Back navigation");
            Press(Keys.F2); Application.DoEvents();
            Assert(ui.Tree.SelectedNode.IsEditing, "F2 starts in-place rename");
            var box = SendMessage(ui.Tree.Handle, 0x110f, IntPtr.Zero, IntPtr.Zero);
            Assert(box != IntPtr.Zero && SetWindowText(box, "New LAN"), "Explorer label editor accepted a name");
            ui.Tree.SelectedNode.EndEdit(false);
            WaitFor(() => !ui.Busy && ui.Tree.SelectedNode?.Text == "New LAN");
            Console.WriteLine($"Selected {ui.Tree.SelectedNode?.Text} / Stored {n.Name} / Reads {f.Reads}");
            Assert(n.Name == "New LAN" && ui.Tree.SelectedNode?.Text == n.Name, "In-memory rename");
            int before = f.Reads; Press(Keys.F5); WaitFor(() => f.Reads > before && !ui.Busy);
            Assert(ui.Tree.SelectedNode!.Text == "New LAN", "F5 reread and retained selection");
            // Interact only with dialogs owned by this test process. Never send
            // keyboard input to the foreground window or touch the live store.
            void Respond(Action show, Action<AppMessageBox> respond)
            {
                Exception? failure = null;
                bool seen = false;
                using var timer = new System.Windows.Forms.Timer { Interval = 60 };
                timer.Tick += (_, _) =>
                {
                    var dialog = Application.OpenForms.OfType<AppMessageBox>().FirstOrDefault();
                    if (dialog is null || !dialog.Visible) return;
                    timer.Stop();
                    seen = true;
                    try
                    {
                        respond(dialog);
                        if (dialog.Visible && dialog.DialogResult == DialogResult.None)
                            throw new Exception("The dialog did not respond to the dismissal action.");
                    }
                    catch (Exception e) { failure = e; }
                    finally { if (dialog.Visible) dialog.Close(); }
                };
                timer.Start();
                show();
                if (failure != null) throw failure;
                if (!seen) throw new Exception("Expected a themed message dialog.");
            }
            void DialogKey(AppMessageBox dialog, Keys code)
            {
                var msg = Message.Create(dialog.Handle, 0x100, (IntPtr)code, IntPtr.Zero);
                if (!dialog.PreProcessMessage(ref msg)) throw new Exception("Unhandled key " + code);
            }
            void ConfirmDelete(Action<AppMessageBox> respond) => Respond(() => Press(Keys.Delete), respond);
            ConfirmDelete(d =>
            {
                Assert(d.Location == DialogPlacement.Position(ui.Bounds, d.Size, Screen.FromControl(ui).WorkingArea), "Message box centers after sizing its contents");
                Assert(d.Owner == ui && d.Modal && d.AccessibleName == "Delete network “New LAN”?", "Owned delete confirmation names the profile");
                Assert(d.AcceptButton is Button { DialogResult: DialogResult.No } safe &&
                    d.CancelButton == safe && d.ActiveControl == safe, "No has focus and is the default and cancel button");
                Assert(d.BackColor == Style.Paper && d.Controls.OfType<Panel>().Any(p => p.BackColor == Style.Bar),
                    "Dialog follows the application palette");
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && !SystemInformation.HighContrast)
                {
                    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
                    Assert(DwmGetWindowAttribute(d.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, out int dark, sizeof(int)) == 0 &&
                        (dark != 0) == Style.Dark, "Windows title bar theme matches the dialog");
                }
                if (args.Contains("--dialog-images")) Capture(d, "delete-" + Application.ColorMode);
                if (!SystemInformation.HighContrast)
                {
                    var original = Application.ColorMode;
                    bool startedDark = Style.Dark;
                    int reads = f.Reads;
                    var selection = ui.Tree.SelectedNode;
                    void ChangeTheme(SystemColorMode mode, bool dark)
                    {
                        // Change only this test process, leaving the desktop untouched.
                        Application.SetColorMode(mode);
                        SendMessage(ui.Handle, 0x001A, IntPtr.Zero, IntPtr.Zero);
                        SendMessage(d.Handle, 0x001A, IntPtr.Zero, IntPtr.Zero);
                        Application.DoEvents();
                        Assert(Style.Dark == dark && d.BackColor == Style.Paper && ui.Tree.BackColor == Style.Paper &&
                            ui.Details.BackColor == Style.Paper && ui.Links.ForeColor == Style.Text &&
                            ui.Details.Items[0].SubItems[0].ForeColor == Style.Faint &&
                            ui.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(t => t.Text == w.Name).ForeColor == Style.Faint,
                            "Open dialog, tree, hidden nodes and lists update to " + mode);
                        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                            Assert(new Form[] { ui, d }.All(window => DwmGetWindowAttribute(window.Handle, 20, out int value,
                                sizeof(int)) == 0 && (value != 0) == dark), "Both open title bars update to " + mode);
                        if (args.Contains("--dialog-images"))
                        {
                            Capture(ui, "live-main-" + mode);
                            Capture(d, "live-confirm-" + mode);
                        }
                    }
                    ChangeTheme(startedDark ? SystemColorMode.Classic : SystemColorMode.Dark, !startedDark);
                    ChangeTheme(original, startedDark);
                    Assert(ui.Tree.SelectedNode == selection && f.Reads == reads && d.ActiveControl == d.CancelButton,
                        "Theme transitions retain selection, focus and inventory");
                }
                DialogKey(d, Keys.Enter);
            });
            Assert(f.Data.Items.ContainsKey(n.Key), "Enter preserves the selected item");
            ConfirmDelete(d => DialogKey(d, Keys.Escape));
            Assert(f.Data.Items.ContainsKey(n.Key), "Escape preserves the selected item");
            ConfirmDelete(d => d.Close());
            Assert(f.Data.Items.ContainsKey(n.Key), "Closing the window preserves the selected item");
            ConfirmDelete(d => ((Button)d.CancelButton!).PerformClick());
            Assert(f.Data.Items.ContainsKey(n.Key), "No preserves the selected item");
            DialogResult answer = DialogResult.None;
            Respond(() => answer = AppMessageBox.Show(ui, string.Join("\n", Enumerable.Repeat("Read warning & details", 100)),
                "Read warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning), d =>
            {
                var panel = d.Controls.OfType<Panel>().Single(p => p.AutoScroll);
                Assert(panel.VerticalScroll.Visible && !panel.HorizontalScroll.Visible &&
                    d.Height <= Screen.FromControl(d).WorkingArea.Height, "Long messages scroll within the work area");
                DialogKey(d, Keys.End);
                Assert(panel.AutoScrollPosition.Y < 0, "End scrolls through warnings");
                DialogKey(d, Keys.Enter);
            });
            Assert(answer == DialogResult.OK, "Enter dismisses an informational dialog");
            var path = @"HKEY_LOCAL_MACHINE\SOFTWARE\" + new string('X', 512);
            Respond(() => answer = AppMessageBox.Show(ui, path, "Delete network “" + new string('W', 100) + "”?",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning), d =>
            {
                var panel = d.Controls.OfType<Panel>().Single(p => p.AutoScroll);
                var buttons = d.Controls.OfType<FlowLayoutPanel>().Single();
                Assert(!panel.HorizontalScroll.Visible && panel.Controls.OfType<Label>().All(l =>
                    l.Right <= panel.ClientSize.Width && l.Height > l.Font.Height) &&
                    buttons.Controls.Cast<Button>().All(b => buttons.ClientRectangle.Contains(b.Bounds)),
                    "Long names and registry paths wrap with both choices visible");
                DialogKey(d, Keys.Escape);
            });
            Assert(answer == DialogResult.No, "Escape returns No on a confirmation");
            Respond(() => answer = AppMessageBox.Show(null, "A && B", "Startup error", MessageBoxButtons.OK, MessageBoxIcon.Error),
                d => DialogKey(d, Keys.Escape));
            Assert(answer == DialogResult.OK, "Escape dismisses an ownerless error");
            if (!SystemInformation.HighContrast)
            {
                ui.Switch(1);
                using var editor = new Editor(n);
                editor.Show(ui);
                var original = Application.ColorMode;
                var field = editor.Controls.OfType<TextBox>().First();
                field.Text = "Unsaved edit";
                Application.SetColorMode(Style.Dark ? SystemColorMode.Classic : SystemColorMode.Dark);
                WaitFor(() => ui.Tree.BackColor == Style.Paper && field.BackColor == Style.Paper);
                Assert(field.Text == "Unsaved edit" && ui.Details.Items[0].Text == "ProfileName",
                    "Preference polling preserves an unsaved edit and registry view");
                Application.SetColorMode(original);
                WaitFor(() => ui.Tree.BackColor == Style.Paper && field.BackColor == Style.Paper);
                editor.Close();
                ui.Switch(0);
            }
            ConfirmDelete(d => d.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>()
                .Single(b => b.DialogResult == DialogResult.Yes).PerformClick());
            WaitFor(() => !ui.Busy && !f.Data.Items.ContainsKey(n.Key));
            Assert(ui.Tree.Nodes[0].Nodes[2].Nodes.Count == 0, "In-memory profile removal");
            var profile = f.Add(Kind.Network, "Office VPN");
            profile.NlmListed = true;
            WindowsStore.Describe(profile, true);
            var vpn = Guid.NewGuid();
            var other = Guid.NewGuid();
            WindowsStore.AddVpn(f.Data, vpn, "Office VPN (PPTP)", "Pptp", "Current user", false);
            WindowsStore.AddVpn(f.Data, other, "Office VPN (L2TP)", "L2tp", "All users", false);
            f.Data.Link(profile.Key.Id, vpn, date);
            WindowsStore.MatchVpns(f.Data);
            var linked = f.Data.Related(profile).Single();
            Assert(linked.Target.Name == "Office VPN (PPTP)" && linked.Use.Seen == date &&
                !linked.Target.CanDelete && !linked.Target.CanRename, "Unlisted VPN matched by ID without enabling shell edits");
            Press(Keys.F5);
            WaitFor(() => !ui.Busy && ui.Tree.Nodes[0].Nodes[2].Nodes.Count == 1);
            var node = ui.Tree.Nodes[0].Nodes[2].Nodes[0];
            ui.Tree.SelectedNode = node;
            Assert(node.Text.Contains("Office VPN (PPTP)") && ui.Links.Items[0].Text == linked.Target.Name &&
                ui.Details.Items.Cast<ListViewItem>().Any(i => i.Text == "Saved profile name" && i.SubItems[1].Text == profile.Name),
                "Saved name and current VPN appear together");
            Press(Keys.F2); Application.DoEvents();
            box = SendMessage(ui.Tree.Handle, 0x110f, IntPtr.Zero, IntPtr.Zero);
            var buffer = new StringBuilder(256);
            GetWindowText(box, buffer, buffer.Capacity);
            Assert(buffer.ToString() == profile.Name, "In-place rename starts with only the saved profile name");
            node.EndEdit(true);
            Assert(node.Text == "Office VPN (PPTP)" && profile.Name == "Office VPN", "Cancel restores the VPN display label");
            if (args.Contains("--dialog-images")) Capture(ui, "vpn-" + Application.ColorMode);
            Press(Keys.F2); Application.DoEvents();
            box = SendMessage(ui.Tree.Handle, 0x110f, IntPtr.Zero, IntPtr.Zero);
            Assert(SetWindowText(box, linked.Target.Name), "Enter matching VPN name for the saved profile");
            node.EndEdit(false);
            WaitFor(() => !ui.Busy && profile.Name == "Office VPN (PPTP)");
            Assert(ui.Tree.SelectedNode?.Text == "Office VPN (PPTP)" && linked.Target.Name == "Office VPN (PPTP)" &&
                ui.Links.Items[0].Text == profile.Name, "Matching names collapse to one label and retain the VPN association");
            f.Data.Link(profile.Key.Id, other, date);
            WindowsStore.MatchVpns(f.Data);
            Assert(profile.VpnNames.Length == 2 && profile.DisplayName == profile.Name, "A shared profile never guesses a single VPN");
            Assert(!ui.Toggle.Visible, "Profile has no adapter switch");
            a.AdminKnown = a.Present = a.Installed = true;
            a.Online = false;
            a.State = "Disconnected";
            ui.Tree.SelectedNode = ui.Tree.Nodes[0].Nodes[1].Nodes.Cast<TreeNode>().Single(t => t.Text == a.Name);
            Assert(ui.Toggle.Visible && ui.Toggle.Enabled && ui.Toggle.Text == "Disable" &&
                a.Status == "Disconnected" && a.AdminState == "Enabled", "Unplugged adapter is enabled, with Disable available");
            Respond(ui.Toggle.PerformClick, d => DialogKey(d, Keys.Escape));
            Assert(!a.Disabled && ui.Toggle.Text == "Disable", "Cancel leaves the adapter enabled");
            Respond(ui.Toggle.PerformClick, d => d.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>()
                .Single(b => b.DialogResult == DialogResult.Yes).PerformClick());
            WaitFor(() => !ui.Busy && a.Disabled);
            Assert(ui.Toggle.Text == "Enable" && a.Status == "Disabled", "Disabling changes the adapter action to Enable");
            ui.Toggle.PerformClick();
            WaitFor(() => !ui.Busy && !a.Disabled);
            Assert(ui.Toggle.Text == "Disable" && a.Status == "Disconnected", "Re-enable restores disconnected state");
            Assert(!linked.Target.CanToggle && !w.CanToggle, "VPN and absent devices cannot be toggled");
            ui.Close();
            return 0;
        }
        catch (Exception e) { Console.WriteLine(e); return 1; }
    }
    static void WaitFor(Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(20); if (sw.Elapsed.TotalSeconds > 15) throw new TimeoutException(); } while (!done());
    }
    static void Capture(Form form, string name)
    {
        Application.DoEvents(); form.Refresh(); Application.DoEvents();
        using var img = new Bitmap(form.Width, form.Height); form.DrawToBitmap(img, new Rectangle(Point.Empty, img.Size));
        img.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"));
    }
}
