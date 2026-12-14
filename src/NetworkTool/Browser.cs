namespace NetworkTool;

sealed partial class Browser : ThemedForm
{
    internal readonly ToolStripButton Toggle = new();
    readonly Dictionary<Key, int> shellImages = new();
    readonly IStore store;
    Inventory data = new();
    readonly SplitContainer columns = new() { Dock = DockStyle.Fill, Size = new(1120, 680), SplitterDistance = 314, Panel1MinSize = 170, Panel2MinSize = 365, SplitterWidth = 4, FixedPanel = FixedPanel.Panel1 };
    readonly SplitContainer right = new() { Dock = DockStyle.Fill, Size = new(780, 680), Orientation = Orientation.Horizontal, SplitterDistance = 458, Panel1MinSize = 200, Panel2MinSize = 115, SplitterWidth = 4 };
    internal readonly TreeView Tree = new ThemeTree() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HideSelection = false, FullRowSelect = true, ShowLines = false, ShowNodeToolTips = true, LabelEdit = true, AccessibleName = "Network inventory" };
    readonly TextBox search = new ThemeText() { Dock = DockStyle.Fill, PlaceholderText = "Find by name, MAC or ID", AccessibleName = "Find item" };
    readonly ToolStrip commands = Bar(), tabs = Bar();
    readonly ToolStripButton back = new(), forward = new(), edit = new(), rename = new(), remove = new(), props = new();
    // These IDs are persisted. Display order is independent of the saved values.
    const int HistoryView = 4;
    const int DeviceEvents = 9; // Former Events tab, now a background source for History.
    internal const int ConnectionView = 5;
    readonly ToolStripButton[] views = Enumerable.Range(0, 12).Select(_ => new ToolStripButton()).ToArray();
    readonly Label heading = LabelOf(15, true), status = LabelOf(10, true), subheading = LabelOf(10, true), count = LabelOf(9, false);
    readonly Label foot = LabelOf(9, false), clock = LabelOf(9, false), path = LabelOf(9, false);
    readonly ComboBox source = new ThemeCombo() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Record source", IntegralHeight = false, DropDownHeight = 305 };
    readonly Panel sourcePanel = new() { Dock = DockStyle.Top, Height = 65, Padding = new(14, 6, 14, 2) };
    internal readonly ListView Details = List("Item details"), Links = List("Related items");
    readonly Label empty = LabelOf(10, false);
    readonly Label explanation = new() { Dock = DockStyle.Top, AutoEllipsis = true, Padding = new(14, 5, 14, 5), UseMnemonic = false };
    readonly ContextMenuStrip context = new();
    readonly Font defaultMenuFont = new(SystemFonts.MenuFont!, FontStyle.Bold);
    readonly ToolTip tips = new() { AutoPopDelay = 17000 };
    readonly ImageList images = new() { ColorDepth = ColorDepth.Depth32Bit };
    readonly Stack<object> previous = new(), next = new();
    readonly Dictionary<object, TreeNode> nodes = new();
    bool busy, building, editing, moving;
    int view, networkTab, adapterTab, deviceTab;
    object selected = "Network";
    internal Item? Current => selected is Key k ? data.Items.GetValueOrDefault(k) : null;
    int D(int n) => (int)Math.Round(n * DeviceDpi / 96d);
    static ToolStrip Bar() => new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, AutoSize = false, Height = 39, Padding = new(5, 0, 4, 0), RenderMode = ToolStripRenderMode.System };
    static Label LabelOf(float size, bool bold) => new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
    static ListView List(string name) => new ThemeList() { View = View.Details, Dock = DockStyle.Fill, MultiSelect = false, FullRowSelect = true, BorderStyle = BorderStyle.None, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true, AccessibleName = name };
    static Panel Band(int height, Label left, Label side, int sideWidth, DockStyle dock = DockStyle.Top)
    {
        Panel panel = new() { Height = height, Dock = dock, Padding = new(15, 0, 15, 0) };
        left.Dock = DockStyle.Fill; side.Dock = DockStyle.Right; side.Width = sideWidth; side.TextAlign = ContentAlignment.MiddleRight;
        panel.Controls.AddRange([left, side]); return panel;
    }
    Task<Inventory>? connectionRead;
    internal bool Busy => busy || connectionRead != null;

    readonly System.Windows.Forms.Timer connectionRefresh = new() { Interval = 600 };
    ConnectionWatch? connectionWatch;

    internal void ConnectionChanged()
    {
        // Do not block a network callback on the UI thread during shutdown.
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || Disposing) return;
                connectionRefresh.Stop();
                connectionRefresh.Start();
            });
        }
        catch (InvalidOperationException) { } // Window closed while the notification was in flight.
    }

    bool DeferRefresh => busy || editing || !Enabled || deviceOptions.DropDown.Visible ||
        Details.ContextMenuStrip!.Visible || source.DroppedDown;

    async void RefreshConnections(object? sender, EventArgs e)
    {
        // Leave navigation and commands available while reading. A DHCP update
        // on another connection should not dismiss the user's menu.
        if (connectionRead != null || DeferRefresh) return;
        connectionRefresh.Stop();
        var read = connectionRead = Task.Run(store.ReadChanges);
        try
        {
            var snapshot = await read;
            if (IsDisposed || Disposing || read != connectionRead) return;
            if (DeferRefresh) { connectionRefresh.Start(); return; }
            if (context.Visible && (Current is not Item current ||
                !snapshot.Items.TryGetValue(current.Key, out var replacement) ||
                current.Name != replacement.Name || current.Device != replacement.Device ||
                current.Disabled != replacement.Disabled || current.Connected != replacement.Connected ||
                current.CanToggle != replacement.CanToggle || current.CanDelete != replacement.CanDelete ||
                current.CanRename != replacement.CanRename || !current.Menu.SequenceEqual(replacement.Menu)))
                context.Close();
            bool inventoryChanged = !snapshot.Sorted(Kind.Adapter).Select(i => (i.Key, i.Pnp, i.Driver, i.State))
                .SequenceEqual(data.Sorted(Kind.Adapter).Select(i => (i.Key, i.Pnp, i.Driver, i.State)));
            data = snapshot;
            loaded = true;
            LoadIcons();
            Populate();
            if (inventoryChanged) PreloadDevices();
        }
        catch (Exception)
        {
            if (!IsDisposed && read == connectionRead)
                foot.Text = "Connection refresh failed. Press F5 to retry.";
        }
        finally { if (read == connectionRead) connectionRead = null; }
    }

    public Browser(IStore db, string? layoutPath = null)
    {
        this.layoutPath = layoutPath;
        layout = BrowserLayout.Read(layoutPath);
        var firstRead = Task.Run(db.Read);
        store = db; Text = "Network Tool"; Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        AutoScaleDimensions = new(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen; MinimumSize = new(830, 550); ClientSize = new(1140, 760);
        Rectangle area = Screen.PrimaryScreen!.WorkingArea;
        ClientSize = new(Math.Min(ClientSize.Width, area.Width - 60), Math.Min(ClientSize.Height, area.Height - 90));
        SuspendLayout();
        void Button(ToolStripButton b, string label, int glyph, string tip, Action action)
        {
            b.Text = label; b.ToolTipText = tip; b.AccessibleName = tip; b.Tag = glyph; b.Padding = new Padding(5, 0, 5, 0);
            b.Click += (_, _) => action(); commands.Items.Add(b);
        }
        Button(back, "", 0xe72b, "Back  (Alt+Left)", () => Travel(previous, next));
        Button(forward, "", 0xe72a, "Forward  (Alt+Right)", () => Travel(next, previous));
        Button(new(), "Refresh", 0xe72c, "Refresh  (F5)", () => Reload());
        commands.Items.Add(new ToolStripSeparator());
        Button(edit, "Edit", 0xe70f, "Edit  (Enter)", Edit);
        Button(rename, "Rename", 0xe8ac, "Rename  (F2)", Rename);
        Button(remove, "Delete", 0xe74d, "Delete  (Del)", Delete);
        Button(Toggle, "Disable", 0xe7e8, "Disable adapter", ToggleAdapter);
        Toggle.Visible = false;
        Button(vpnToggle, "Connect", 0xe71b, "Connect the selected VPN",
            () => RunConnection(Current?.Connected == true ? "disconnect" : "connect"));
        vpnToggle.Visible = false;
        Button(connectionStatus, "Status", 0xe9d9, "Windows connection status", () => RunConnection("status"));
        Button(diagnose, "Diagnose", 0xe90f, "Diagnose this connection", () => RunConnection("repair"));
        Button(props, "Properties", 0xe946, "Windows properties  (Alt+Enter)", Properties);
        commands.Items.Add(new ToolStripLabel(Environment.MachineName) { Alignment = ToolStripItemAlignment.Right, Margin = new(0, 0, 12, 0) });
        SetupDeviceControls();
        string[] names = ["Overview", "Registry", "Local Policy", "Group Policy", "History", "Connection",
            "Advanced", "Driver", "Details", "Events", "Resources", "Power Management"];
        tabs.Height = 35;
        tabs.LayoutStyle = ToolStripLayoutStyle.Flow;
        tabs.AutoSize = true;
        foreach (int index in new[] { 0, ConnectionView, 6, 7, 8, 10, 11, 1, HistoryView, 2, 3 })
        {
            var b = views[index]; b.Text = names[index]; b.Padding = new(7, 5, 7, 5);
            b.Click += (_, _) => Switch(index); tabs.Items.Add(b);
        }
        var filter = new Panel { Dock = DockStyle.Top, Height = 47, Padding = new(11, 10, 11, 7) };
        filter.Controls.Add(search);
        columns.Panel1.Padding = new(4, 0, 1, 5);
        columns.Panel1.Controls.AddRange([Tree, filter]);
        columns.Panel2.Controls.Add(right);
        var top = Band(48, heading, status, 135);
        var middle = Band(38, subheading, count, 135);
        var bottom = Band(29, foot, clock, 180, DockStyle.Bottom);
        sourcePanel.Controls.AddRange([path, source]); path.Dock = DockStyle.Fill;
        path.Cursor = Cursors.Hand; path.Click += (_, _) => Copy(path.Text);
        Details.Columns.Add("Property"); Details.Columns.Add("Value");
        Links.Columns.Add("Name"); Links.Columns.Add("Status"); Links.Columns.Add("Last seen"); Links.Columns.Add("Evidence"); Links.Columns.Add("Type");
        Links.Columns[4].DisplayIndex = 1;
        empty.Dock = DockStyle.Fill; empty.Padding = new Padding(16, 12, 0, 0); empty.TextAlign = ContentAlignment.TopLeft;
        right.Panel1.Controls.AddRange([Details, explanation, sourcePanel, deviceFilterPanel, tabs, top]);
        explanation.Resize += (_, _) => FitExplanation();
        right.Panel2.Controls.AddRange([Links, empty, middle]);
        Controls.AddRange([columns, bottom, commands]);
        Tree.ImageList = images; Links.SmallImageList = images; Details.SmallImageList = images;
        Tree.AfterSelect += (_, e) => { if (!building && e.Node?.Tag is object o && !o.Equals(selected)) SelectItem(o); };
        Tree.BeforeLabelEdit += (_, e) =>
        {
            e.CancelEdit = busy || e.Node?.Tag is not Key || !rename.Enabled;
            editing = !e.CancelEdit;
            if (editing && Current is Item x && e.Node!.Text != x.Name)
            {
                // A slow click can enter the native editor directly. Start it
                // again on the profile name so matching the VPN is a real edit.
                e.CancelEdit = true;
                editing = false;
                BeginInvoke(() => { if (Current == x) Rename(); });
            }
        };
        Tree.AfterLabelEdit += (_, e) =>
        {
            editing = false; e.CancelEdit = true;
            if (Current is Item item && e.Node?.Tag is Key key && item.Key == key) e.Node.Text = item.TreeName;
            if (e.Label != null && Current is Item x && e.Label != x.Name)
                BeginInvoke(() => Apply(x, new(e.Label, x.Description, x.Category, x.Disabled)));
        };
        Tree.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right && Tree.GetNodeAt(e.Location) is TreeNode n) Tree.SelectedNode = n; };
        Tree.NodeMouseClick += (_, e) => { if (e.Button == MouseButtons.Right && e.Node?.Tag is Key or Kind.Adapter) ShowMenu(Tree, e.Location); };
        Tree.NodeMouseDoubleClick += (_, e) => { if (e.Node?.Tag is Key && e.Button == MouseButtons.Left) DefaultAction(); };
        search.TextChanged += (_, _) => { if (loaded && !building) Build(selected); };
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { search.Clear(); Tree.Focus(); e.SuppressKeyPress = true; }
            if (e.KeyCode == Keys.Enter) { if (nodes.Values.FirstOrDefault(n => n.Tag is Key) is TreeNode n) Tree.SelectedNode = n; Tree.Focus(); e.SuppressKeyPress = true; }
        };
        source.SelectedIndexChanged += (_, _) => { if (view > 0 && source.SelectedItem is Source s) ShowSource(s); };
        Links.MouseClick += (_, e) =>
        {
            if (Links.GetItemAt(e.X, e.Y)?.Tag is Key key)
            {
                Go(key); if (e.Button == MouseButtons.Right) ShowMenu(Tree, Tree.SelectedNode!.Bounds.Location);
            }
        };
        Links.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && Links.SelectedItems.Count == 1 && Links.SelectedItems[0].Tag is Key k) { Go(k); e.SuppressKeyPress = true; } };
        Links.MouseMove += (_, e) => Links.Cursor = Links.GetItemAt(e.X, e.Y) != null ? Cursors.Hand : Cursors.Default;
        Details.DoubleClick += (_, _) => CopyValue();
        var copy = new ContextMenuStrip();
        copy.Items.Add("Copy value", null, (_, _) => CopyValue());
        copy.Opening += (_, _) => copy.Items[0].Text = view == HistoryView ? "Copy event details" : "Copy value";
        copy.Items.Add("Copy all rows", null, (_, _) => Copy(string.Join(Environment.NewLine, Details.Items.Cast<ListViewItem>().Select(r => string.Join("\t", r.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(c => c.Text))))));
        Details.ContextMenuStrip = copy;
        Details.Resize += (_, _) => Fit(); Links.Resize += (_, _) => Fit();
        foot.Click += (_, _) => { if (data.Warnings.Count > 0) AppMessageBox.Show(this, string.Join("\n\n", data.Warnings), "Read warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning); else Copy(foot.Text); };
        RestoreWindow();
        // Finish the MTA inventory read before the form has a visible window.
        try { data = firstRead.GetAwaiter().GetResult(); loaded = true; }
        catch (Exception error) { Shown += (_, _) => Error(error); }
        connectionRefresh.Tick += RefreshConnections;
        DialogPlacement? placement = null;
        Shown += (_, _) =>
        {
            placement = new(Handle);
            Tree.Focus();
            RestoreTopNode(layout?.Top);
            PreloadDevices();
            if (store is WindowsStore) connectionWatch = new ConnectionWatch(ConnectionChanged);
        };
        Disposed += (_, _) => { placement?.Dispose(); connectionWatch?.Dispose(); connectionRefresh.Dispose(); };
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        FormClosed += (_, _) => { images.Dispose(); tips.Dispose(); context.Dispose(); defaultMenuFont.Dispose(); copy.Dispose(); };
        ResumeLayout(true);
    }
    protected override void ApplyTheme(bool initial)
    {
        foreach (Control c in new Control[] { Tree, Details, Links, empty, historySource, deviceFilter, deviceFilterPanel, search, search.Parent!, source, sourcePanel, columns.Panel1, right.Panel1, right.Panel2, heading.Parent!, subheading.Parent!, explanation })
        {
            c.BackColor = Style.Paper; c.ForeColor = Style.Text;
        }
        foreach (Control c in new Control[] { commands, tabs, context, foot.Parent!, Details.ContextMenuStrip! })
        {
            c.BackColor = Style.Bar; c.ForeColor = Style.Text;
        }
        foreach (var b in commands.Items.OfType<ToolStripItem>()) b.ForeColor = Style.Dark ? Style.Text : SystemColors.ControlText;
        columns.BackColor = right.BackColor = Style.Dark ? Color.FromArgb(55, 55, 55) : SystemColors.ControlDark;
        count.ForeColor = clock.ForeColor = foot.ForeColor = path.ForeColor = empty.ForeColor = Style.Faint;
        Tree.DrawMode = SystemInformation.HighContrast ? TreeViewDrawMode.Normal : TreeViewDrawMode.OwnerDrawAll;
        Details.OwnerDraw = Links.OwnerDraw = !SystemInformation.HighContrast;
        Tree.ItemHeight = D(26); Tree.Indent = D(18); commands.ImageScalingSize = new(D(18), D(18));
        foreach (var b in commands.Items.OfType<ToolStripButton>())
        {
            var previousImage = b.Image;
            b.Image = Style.Glyph((int)b.Tag!, Style.Text, D(20));
            previousImage?.Dispose();
        }
        LoadIcons();
        if (initial) return;
        foreach (var (id, node) in nodes)
            if (id is Key k && data.Items.TryGetValue(k, out var x) && (x.Disabled || x.Visibility == "Hidden")) node.ForeColor = Style.Faint;
        // Recolor the existing rows in place so changing themes keeps the current
        // registry source, scroll position, selections and any ongoing edits.
        status.ForeColor = Current?.Online == true ? Style.Green : Style.Faint;
        explanation.ForeColor = Style.Accent;
        foreach (var b in views) b.ForeColor = b.Checked ? SystemColors.HighlightText : Style.Text;
        foreach (ListViewItem row in Details.Items) row.SubItems[0].ForeColor = Style.Faint;
        foreach (ListViewItem row in Links.Items)
        {
            row.SubItems[0].ForeColor = Style.Accent;
            row.SubItems[1].ForeColor = row.SubItems[1].Text == "Connected" ? Style.Green : Style.Text;
        }
    }
    void Fit()
    {
        int w = Details.ClientSize.Width - D(6);
        if (Details.Columns.Count == 4 && view == 6)
        {
            w = Math.Min(w, Details.Width - SystemInformation.VerticalScrollBarWidth - D(6));
            Details.Columns[0].Width = Math.Max(D(185), w * 3 / 10);
            Details.Columns[1].Width = Math.Max(D(105), w / 5);
            Details.Columns[2].Width = Math.Max(D(100), w / 6);
            Details.Columns[3].Width = Math.Max(D(155), w - Details.Columns[0].Width - Details.Columns[1].Width - Details.Columns[2].Width);
        }
        else if (Details.Columns.Count == 6)
        {
            w = Math.Min(w, Details.Width - SystemInformation.VerticalScrollBarWidth - D(6));
            int flexible = Math.Max(D(208), w - D(391));
            Details.Columns[0].Width = D(163);
            Details.Columns[1].Width = D(58);
            Details.Columns[2].Width = D(92);
            Details.Columns[3].Width = DeviceEventsOnly ? flexible : Math.Max(D(86), flexible * 7 / 20);
            Details.Columns[4].Width = flexible - Details.Columns[3].Width;
            Details.Columns[5].Width = D(78);
        }
        else if (Details.Columns.Count == 2 && w > D(160))
        {
            if (view >= 6 || view == ConnectionView) w = Math.Min(w, Details.Width - SystemInformation.VerticalScrollBarWidth - D(6));
            Details.Columns[0].Width = view == 8 ? w * 2 / 5 : view == ConnectionView ? Math.Min(D(240), w * 2 / 5) : Math.Min(D(202), w / 3);
            Details.Columns[1].Width = w - Details.Columns[0].Width;
        }
        w = Links.ClientSize.Width - D(6);
        if (w > D(230))
        {
            int status = D(97), date = D(148), src = Math.Clamp(w / 4, D(144), D(300));
            Links.Columns[4].Width = D(92);
            Links.Columns[0].Width = Math.Max(D(140), w - status - date - src - Links.Columns[4].Width); Links.Columns[1].Width = status; Links.Columns[2].Width = date; Links.Columns[3].Width = src;
        }
    }
    void FitExplanation()
    {
        if (explanation.Width < D(160)) return;
        int pixels = TextRenderer.MeasureText(explanation.Text, explanation.Font, new Size(explanation.Width - D(32), 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + D(13);
        explanation.Height = Math.Min(D(78), pixels);
    }
    static Bitmap WifiBars(int? signal, int size)
    {
        var icon = new Bitmap(size, size);
        using var g = Graphics.FromImage(icon);
        using var on = new SolidBrush(Style.Green);
        using var off = new SolidBrush(Color.FromArgb(85, Style.Faint));
        int filled = signal.HasValue ? Math.Clamp((signal.Value + 19) / 20, 1, 5) : 0;
        for (int i = 0; i < 5; i++)
        {
            int left = i * size / 5;
            int width = (i + 1) * size / 5 - left - Math.Max(1, size / 18);
            int height = (i + 1) * (size - 2) / 5;
            g.FillRectangle(i < filled ? on : off, left, size - height - 1, width, height);
        }
        if (!signal.HasValue)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float edge = size * .40f;
            using var cross = new Pen(SystemInformation.HighContrast ? Style.Text :
                Style.Dark ? Color.FromArgb(255, 96, 90) : Color.FromArgb(195, 25, 25), size * .12f);
            g.DrawLine(cross, 1, size - edge - 1, edge, size - 2);
            g.DrawLine(cross, 1, size - 2, edge, size - edge - 1);
        }
        return icon;
    }

    void LoadIcons()
    {
        images.Images.Clear();
        images.ImageSize = new(D(18), D(18));
        _ = images.Handle;
        shellImages.Clear();
        foreach (var (icon, color) in new[] { (0xe968, Style.Accent), (0xe8b7, Style.Accent), (0xe839, Style.Faint), (0xe701, Style.Faint), (0xe774, Style.Faint), (0xe839, Style.Green), (0xe701, Style.Green), (0xe774, Style.Green), (0xe7b3, Style.Faint), (0xe8d8, Style.Faint) })
        {
            using var glyph = Style.Glyph(icon, color, D(18));
            images.Images.Add(glyph);
        }
        AddDeviceIcons();
        foreach (var adapter in data.Items.Values)
        {
            // Explorer can cache the previous state in either direction.
            // Keep hidden Wi-Fi Direct interfaces and disabled devices distinct.
            bool disconnectedWifi = adapter.IsConnection && adapter.Type == "Wi-Fi" && !adapter.Disabled &&
                !adapter.Online && adapter.State == "Disconnected" && (adapter.ShellListed == true || adapter.Role == "Hardware");
            if (adapter.ConnectedWifi || disconnectedWifi)
            {
                if (disconnectedWifi || adapter.WifiSignal.HasValue)
                {
                    using var bars = WifiBars(disconnectedWifi ? null : adapter.WifiSignal, images.ImageSize.Width);
                    shellImages[adapter.Key] = images.Images.Count;
                    images.Images.Add(bars);
                }
                continue; // Without a measurement ImageFor uses the connected Wi-Fi glyph.
            }
            if (adapter.ShellIcon == null) continue;
            using var bytes = new MemoryStream(adapter.ShellIcon);
            using var bitmap = new Bitmap(bytes);
            shellImages[adapter.Key] = images.Images.Count;
            if (!adapter.Disabled) { images.Images.Add(bitmap); continue; }
            // The shell returns the normal icon for disabled items. The folder
            // view dims them separately, so apply the same effect to both lists.
            using var faded = new Bitmap(bitmap.Width, bitmap.Height);
            using var g = Graphics.FromImage(faded);
            using var alpha = new System.Drawing.Imaging.ImageAttributes();
            alpha.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.45f });
            g.DrawImage(bitmap, new Rectangle(Point.Empty, bitmap.Size), 0, 0, bitmap.Width, bitmap.Height,
                GraphicsUnit.Pixel, alpha);
            images.Images.Add(faded);
        }
    }
    int ImageFor(Item x) => x.IsDevice ? x.Disabled ? 11 : x.Present ? 10 : 12 : shellImages.TryGetValue(x.Key, out int index) ? index : x.Disabled ? 9 : (x.IsConnection ? (x.Type == "Wi-Fi" || x.Name.StartsWith("Wi-Fi") ? 3 : 2) : 4) + (x.Online ? 3 : 0);
    void Populate()
    {
        object target = selected;
        if (nodes.Count == 0)
            target = layout?.Selection.ToTag() ?? data.Sorted(Kind.Network).FirstOrDefault()?.Key as object ?? "Network";
        if (target is Key key && !data.Items.ContainsKey(key)) target = key.Kind;
        Build(target);
    }

    void RestoreTopNode(TreePosition? top)
    {
        if (top == null || !nodes.TryGetValue(top.ToTag(), out var first)) return;
        for (var parent = first.Parent; parent != null; parent = parent.Parent)
            if (!parent.IsExpanded) return;
        Tree.TopNode = first;
    }

    void Build(object target)
    {
        bool initial = nodes.Count == 0;
        var top = initial ? layout?.Top : TreePosition.From(Tree.TopNode?.Tag);
        building = true; Tree.BeginUpdate();
        try
        {
            bool rootOpen = initial ? layout?.RootOpen ?? true : nodes["Network"].IsExpanded;
            bool devicesOpen = initial ? layout?.DevicesOpen ?? false : nodes[Kind.Adapter].IsExpanded;
            bool adaptersOpen = initial ? layout?.AdaptersOpen ?? false : nodes[Kind.Connection].IsExpanded;
            bool networksOpen = initial ? layout?.NetworksOpen ?? true : nodes[Kind.Network].IsExpanded;
            nodes.Clear(); Tree.Nodes.Clear();
            TreeNode Add(TreeNodeCollection siblings, object id, string label, int icon, string tooltip = "")
            {
                var node = new TreeNode(label, icon, icon) { Tag = id, ToolTipText = tooltip };
                siblings.Add(node); nodes[id] = node; return node;
            }
            var root = Add(Tree.Nodes, "Network", "Network", 0);
            foreach (var kind in new[] { Kind.Adapter, Kind.Connection, Kind.Network })
            {
                var group = Add(root.Nodes, kind, FolderName(kind), 1);
                foreach (var item in data.Sorted(kind).OrderBy(x => x.Visibility == "Hidden"))
                {
                    if (!Matches(item)) continue;
                    var label = item.TreeName;
                    var hint = label == item.Name ? "" : $"Saved profile: {item.Name}\n";
                    var n = Add(group.Nodes, item.Key, label, ImageFor(item), hint + item.Detail + "\n" + item.Status + " · " + item.Visibility);
                    if (item.Disabled || item.Visibility == "Hidden") n.ForeColor = Style.Faint;
                }
                if ((kind == Kind.Adapter ? devicesOpen : kind == Kind.Connection ? adaptersOpen : networksOpen) || search.Text != "") group.Expand();
            }
            if (rootOpen || search.Text != "") root.Expand();
            else { root.Collapse(true); target = "Network"; }
            if (target is Key { Kind: Kind.Adapter } && !nodes.ContainsKey(target) && search.Text == "") target = Kind.Adapter;
            var node = nodes.GetValueOrDefault(target) ?? nodes.Values.FirstOrDefault(n => n.Tag is Key) ?? root;
            node.EnsureVisible(); Tree.SelectedNode = node; selected = node.Tag!;
            if (initial && top == null) Tree.TopNode = root;
        }
        finally { Tree.EndUpdate(); building = false; }
        Display();
        if (initial || Busy) RestoreTopNode(top);
    }
    bool Matches(Item i)
    {
        if (i.IsDevice && !(i.Present ? i.Hidden != true || showHidden.Checked : showAbsent.Checked)) return false;
        string q = search.Text.Trim();
        return q == "" || new[]{i.Name,string.Join(" ", i.VpnNames),i.IsDevice ? i.Pnp?.InterfaceId?.ToString() ?? "" : i.Key.GuidText,i.Mac,i.Hardware,i.Manufacturer,i.Device,i.Visibility,i.Description,i.Address,
            string.Join(" ",i.Signatures.Select(s=>s.Gateway+" "+s.Suffix))}.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase));
    }
    void Go(object id)
    {
        if (id is Key key && data.Items.GetValueOrDefault(key) is { IsDevice: true } device && !nodes.ContainsKey(id))
        {
            if (!device.Present) showAbsent.Checked = true;
            else if (device.Hidden == true) showHidden.Checked = true;
            Build(selected);
        }
        if (!nodes.ContainsKey(id) && search.Text != "") { building = true; search.Clear(); building = false; Build(selected); }
        if (nodes.TryGetValue(id, out var n)) { Tree.SelectedNode = n; n.EnsureVisible(); Tree.Focus(); }
    }
    void SelectItem(object value)
    {
        if (!moving && !value.Equals(selected)) { previous.Push(selected); next.Clear(); }
        selected = value; Display();
    }
    void Travel(Stack<object> from, Stack<object> to)
    {
        while (from.TryPop(out var target))
        {
            if (target is Key k && !data.Items.ContainsKey(k)) continue;
            to.Push(selected); moving = true; Go(target); moving = false; break;
        }
        Actions();
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (busy || editing) return base.ProcessCmdKey(ref msg, keys);
        switch (keys)
        {
            case Keys.F5: Reload(); return true;
            case Keys.Control | Keys.F when deviceFilter.Visible: deviceFilter.Focus(); deviceFilter.SelectAll(); return true;
            case Keys.Control | Keys.F: search.Focus(); search.SelectAll(); return true;
            case Keys.Alt | Keys.Left: Travel(previous, next); return true;
            case Keys.Alt | Keys.Right: Travel(next, previous); return true;
            case Keys.Control | Keys.C when Details.Focused: CopyValue(); return true;
            case Keys.F2 when !search.Focused && !deviceFilter.Focused: Rename(); return true;
            case Keys.Delete when !search.Focused && !deviceFilter.Focused: Delete(); return true;
            case Keys.Alt | Keys.Enter: Properties(); return true;
            case Keys.Enter when Tree.Focused: Edit(); return true;
            case Keys.Apps or (Keys.Shift | Keys.F10) when Tree.Focused && Tree.SelectedNode != null: ShowMenu(Tree, Tree.SelectedNode.Bounds.Location); return true;
        }
        return base.ProcessCmdKey(ref msg, keys);
    }
    void CopyValue()
    {
        if (Details.SelectedItems.Count != 1) return;
        var row = Details.SelectedItems[0];
        Copy(view == HistoryView ? row.ToolTipText : row.SubItems[1].Text);
    }
    void Copy(string value) { try { if (value != "") Clipboard.SetText(value); } catch (Exception e) { Error(e); } }
    void Error(Exception e) => AppMessageBox.Show(this, e.Message, "Could not complete the operation", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
