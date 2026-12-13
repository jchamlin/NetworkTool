namespace NetworkTool;

sealed partial class Browser : Form
{
    readonly IStore store;
    Inventory data = new();
    readonly SplitContainer columns = new() { Dock = DockStyle.Fill, Size = new(1120, 680), SplitterDistance = 314, Panel1MinSize = 170, Panel2MinSize = 365, SplitterWidth = 4, FixedPanel = FixedPanel.Panel1 };
    readonly SplitContainer right = new() { Dock = DockStyle.Fill, Size = new(780, 680), Orientation = Orientation.Horizontal, SplitterDistance = 458, Panel1MinSize = 200, Panel2MinSize = 115, SplitterWidth = 4 };
    internal readonly TreeView Tree = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HideSelection = false, FullRowSelect = true, ShowLines = false, ShowNodeToolTips = true, LabelEdit = true, AccessibleName = "Network inventory" };
    readonly TextBox search = new() { Dock = DockStyle.Fill, PlaceholderText = "Find by name, MAC or ID", AccessibleName = "Find item" };
    readonly ToolStrip commands = Bar(), tabs = Bar();
    readonly ToolStripButton back = new(), forward = new(), edit = new(), rename = new(), remove = new(), props = new();
    readonly ToolStripButton[] views = [new(), new(), new(), new()];
    readonly Label heading = LabelOf(15, true), status = LabelOf(10, true), subheading = LabelOf(10, true), count = LabelOf(9, false);
    readonly Label foot = LabelOf(9, false), clock = LabelOf(9, false), path = LabelOf(9, false);
    readonly ComboBox source = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Record source", IntegralHeight = false, DropDownHeight = 305 };
    readonly Panel sourcePanel = new() { Dock = DockStyle.Top, Height = 65, Padding = new(14, 6, 14, 2) };
    internal readonly ListView Details = List("Item details"), Links = List("Related items");
    readonly Label empty = LabelOf(10, false);
    readonly Label explanation = new() { Dock = DockStyle.Top, AutoEllipsis = true, Padding = new(14, 5, 14, 5), UseMnemonic = false };
    readonly ContextMenuStrip context = new();
    readonly ToolTip tips = new() { AutoPopDelay = 17000 };
    readonly ImageList images = new() { ColorDepth = ColorDepth.Depth32Bit };
    readonly Stack<object> previous = new(), next = new();
    readonly Dictionary<object, TreeNode> nodes = new();
    bool busy, building, editing, moving;
    int view;
    object selected = "Network";
    Item? Current => selected is Key k ? data.Items.GetValueOrDefault(k) : null;
    int D(int n) => (int)Math.Round(n * DeviceDpi / 96d);
    static ToolStrip Bar() => new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, AutoSize = false, Height = 39, Padding = new(5, 0, 4, 0), RenderMode = ToolStripRenderMode.System };
    static Label LabelOf(float size, bool bold) => new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
    static ListView List(string name) => new() { View = View.Details, Dock = DockStyle.Fill, MultiSelect = false, FullRowSelect = true, BorderStyle = BorderStyle.None, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true, AccessibleName = name };
    static Panel Band(int height, Label left, Label side, int sideWidth, DockStyle dock = DockStyle.Top)
    {
        Panel panel = new() { Height = height, Dock = dock, Padding = new(15, 0, 15, 0) };
        left.Dock = DockStyle.Fill; side.Dock = DockStyle.Right; side.Width = sideWidth; side.TextAlign = ContentAlignment.MiddleRight;
        panel.Controls.AddRange([left, side]); return panel;
    }
    public Browser(IStore db)
    {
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
        Button(props, "Properties", 0xe946, "Windows properties  (Alt+Enter)", Properties);
        commands.Items.Add(new ToolStripLabel(Environment.MachineName) { Alignment = ToolStripItemAlignment.Right, Margin = new(0, 0, 12, 0) });
        string[] names = ["Overview", "Registry", "Local Policy", "Group Policy"];
        tabs.Height = 35;
        for (int i = 0; i < 4; i++)
        {
            int index = i; var b = views[i]; b.Text = names[i]; b.Padding = new(9, 0, 9, 0);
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
        Links.Columns.Add("Name"); Links.Columns.Add("Status"); Links.Columns.Add("Last used"); Links.Columns.Add("Source");
        empty.Dock = DockStyle.Fill; empty.Padding = new Padding(16, 12, 0, 0); empty.TextAlign = ContentAlignment.TopLeft;
        right.Panel1.Controls.AddRange([Details, explanation, sourcePanel, tabs, top]);
        explanation.Resize += (_, _) => FitExplanation();
        right.Panel2.Controls.AddRange([Links, empty, middle]);
        Controls.AddRange([columns, bottom, commands]);
        Tree.ImageList = images; Links.SmallImageList = images; Details.SmallImageList = images;
        Tree.AfterSelect += (_, e) => { if (!building && e.Node?.Tag is object o) SelectItem(o); };
        Tree.BeforeLabelEdit += (_, e) => { e.CancelEdit = busy || e.Node?.Tag is not Key || Current?.CanRename != true; editing = !e.CancelEdit; };
        Tree.AfterLabelEdit += (_, e) =>
        {
            editing = false; e.CancelEdit = true;
            if (e.Label != null && Current is Item x && e.Label != x.Name)
                BeginInvoke(() => Apply(x, new(e.Label, x.Description, x.Category, x.Disabled)));
        };
        Tree.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right && Tree.GetNodeAt(e.Location) is TreeNode n) Tree.SelectedNode = n; };
        Tree.NodeMouseClick += (_, e) => { if (e.Button == MouseButtons.Right && e.Node?.Tag is Key) ShowMenu(Tree, e.Location); };
        Tree.NodeMouseDoubleClick += (_, e) => { if (e.Node?.Tag is Key && e.Button == MouseButtons.Left) Edit(); };
        search.TextChanged += (_, _) => { if (!building) Build(selected); };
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
        copy.Items.Add("Copy all rows", null, (_, _) => Copy(string.Join(Environment.NewLine, Details.Items.Cast<ListViewItem>().Select(r => r.Text + "\t" + r.SubItems[1].Text))));
        Details.ContextMenuStrip = copy;
        Details.Resize += (_, _) => Fit(); Links.Resize += (_, _) => Fit();
        foot.Click += (_, _) => { if (data.Warnings.Count > 0) MessageBox.Show(this, string.Join("\n\n", data.Warnings), "Read warnings"); else Copy(foot.Text); };
        Load += (_, _) => { Theme(); Fit(); };
        Shown += (_, _) => { Reload(); Tree.Focus(); };
        FormClosing += (_, e) => { if (busy) e.Cancel = true; };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += ThemeChanged;
        FormClosed += (_, _) => { Microsoft.Win32.SystemEvents.UserPreferenceChanged -= ThemeChanged; images.Dispose(); tips.Dispose(); context.Dispose(); copy.Dispose(); };
        ResumeLayout(true);
    }
    void ThemeChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { Theme(); Display(); });
    }
    void Theme()
    {
        foreach (Control c in new Control[] { Tree, Details, Links, empty, search, source, columns.Panel1, right.Panel1, right.Panel2 })
        {
            c.BackColor = Style.Paper; c.ForeColor = Style.Text;
        }
        foreach (Control c in new Control[] { commands, tabs, context, foot.Parent!, subheading.Parent!, Details.ContextMenuStrip! })
        {
            c.BackColor = Style.Bar; c.ForeColor = Style.Text;
        }
        columns.BackColor = right.BackColor = Style.Dark ? Color.FromArgb(55, 55, 55) : SystemColors.ControlDark;
        count.ForeColor = clock.ForeColor = foot.ForeColor = path.ForeColor = empty.ForeColor = Style.Faint;
        Tree.ItemHeight = D(26); Tree.Indent = D(18); commands.ImageScalingSize = new(D(18), D(18));
        foreach (var b in commands.Items.OfType<ToolStripButton>()) b.Image = Style.Glyph((int)b.Tag!, Style.Text, D(20));
        images.Images.Clear(); images.ImageSize = new(D(18), D(18));
        foreach (var (icon, color) in new[] { (0xe968, Style.Accent), (0xe8b7, Style.Accent), (0xe839, Style.Faint), (0xe701, Style.Faint), (0xe774, Style.Faint), (0xe839, Style.Green), (0xe701, Style.Green), (0xe774, Style.Green), (0xe7b3, Style.Faint) })
            images.Images.Add(Style.Glyph(icon, color, D(18)));
    }
    void Fit()
    {
        int w = Details.ClientSize.Width - D(6);
        if (w > D(160)) { Details.Columns[0].Width = Math.Min(D(202), w / 3); Details.Columns[1].Width = w - Details.Columns[0].Width; }
        w = Links.ClientSize.Width - D(6);
        if (w > D(230))
        {
            int status = Math.Min(D(126), w * 20 / 100), date = Math.Min(D(188), w * 28 / 100), src = Math.Min(D(156), w * 22 / 100);
            Links.Columns[0].Width = w - status - date - src; Links.Columns[1].Width = status; Links.Columns[2].Width = date; Links.Columns[3].Width = src;
        }
    }
    void FitExplanation()
    {
        if (!explanation.Visible || explanation.Width < D(160)) return;
        int pixels = TextRenderer.MeasureText(explanation.Text, explanation.Font, new Size(explanation.Width - D(32), 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + D(13);
        explanation.Height = Math.Min(D(78), pixels);
    }
    static int ImageFor(Item x) => (x.Adapter ? (x.Type == "Wi-Fi" || x.Name.StartsWith("Wi-Fi") ? 3 : 2) : 4) + (x.Online ? 3 : 0);
    void Build(object target)
    {
        bool initial = nodes.Count == 0;
        building = true; Tree.BeginUpdate();
        try
        {
            var collapsed = nodes.Where(n => n.Key is not Key && !n.Value.IsExpanded).Select(n => n.Key).ToHashSet();
            nodes.Clear(); Tree.Nodes.Clear();
            TreeNode Add(TreeNodeCollection siblings, object id, string label, int icon, string tooltip = "")
            {
                var node = new TreeNode(label, icon, icon) { Tag = id, ToolTipText = tooltip };
                siblings.Add(node); nodes[id] = node; return node;
            }
            var root = Add(Tree.Nodes, "Network", "Network", 0);
            foreach (var kind in new[] { Kind.Adapter, Kind.Network })
            {
                var group = Add(root.Nodes, kind, kind == Kind.Adapter ? "Network Adapters" : "Networks", 1);
                foreach (var item in data.Sorted(kind).OrderBy(x => x.Visibility == "Hidden"))
                {
                    if (!Matches(item)) continue;
                    var n = Add(group.Nodes, item.Key, item.Name, ImageFor(item), item.Detail + "\n" + item.Status + " · " + item.Visibility);
                    if (item.Visibility == "Hidden") n.ForeColor = Style.Faint;
                }
                if ((!collapsed.Contains(kind) && (!initial || kind != Kind.Adapter)) || search.Text != "") group.Expand();
            }
            root.Expand();
            var node = nodes.GetValueOrDefault(target) ?? nodes.Values.FirstOrDefault(n => n.Tag is Key) ?? root;
            node.EnsureVisible(); Tree.SelectedNode = node; selected = node.Tag!;
            if (initial) Tree.TopNode = root;
        }
        finally { Tree.EndUpdate(); building = false; }
        Display();
    }
    bool Matches(Item i)
    {
        string q = search.Text.Trim();
        return q == "" || new[]{i.Name,i.Key.GuidText,i.Mac,i.Hardware,i.Device,i.Visibility,i.Description,i.Address,
            string.Join(" ",i.Signatures.Select(s=>s.Gateway+" "+s.Suffix))}.Any(v => v.Contains(q, StringComparison.OrdinalIgnoreCase));
    }
    void Go(object id)
    {
        if (!nodes.ContainsKey(id) && search.Text != "") { building = true; search.Clear(); building = false; Build(selected); }
        if (nodes.TryGetValue(id, out var n)) { Tree.SelectedNode = n; n.EnsureVisible(); Tree.Focus(); }
    }
    void SelectItem(object value)
    {
        if (!moving && !value.Equals(selected)) { previous.Push(selected); next.Clear(); }
        selected = value; view = 0; Display();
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
    void Actions()
    {
        var x = Current;
        back.Enabled = !busy && previous.Count > 0; forward.Enabled = !busy && next.Count > 0;
        rename.Enabled = !busy && x?.CanRename == true; edit.Enabled = rename.Enabled;
        props.Enabled = !busy && x?.HasProperties == true; remove.Enabled = !busy && x?.CanDelete == true;
    }
    void ShowMenu(Control origin, Point at)
    {
        if (Current == null || busy) return;
        context.Items.Clear();
        void Add(string name, string shortcut, Action click, bool enabled = true) => context.Items.Add(
            new ToolStripMenuItem(name, null, (_, _) => click()) { ShortcutKeyDisplayString = shortcut, Enabled = enabled });
        Add("&Edit…", "Enter", Edit, edit.Enabled); Add("&Rename", "F2", Rename, rename.Enabled); Add("&Delete…", "Del", Delete, remove.Enabled);
        if (Current.HasProperties) { context.Items.Add(new ToolStripSeparator()); Add("&Properties", "Alt+Enter", Properties); }
        context.Show(origin, at);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (busy || editing) return base.ProcessCmdKey(ref msg, keys);
        switch (keys)
        {
            case Keys.F5: Reload(); return true;
            case Keys.Control | Keys.F: search.Focus(); search.SelectAll(); return true;
            case Keys.Alt | Keys.Left: Travel(previous, next); return true;
            case Keys.Alt | Keys.Right: Travel(next, previous); return true;
            case Keys.Control | Keys.C when Details.Focused: CopyValue(); return true;
            case Keys.F2 when !search.Focused: Rename(); return true;
            case Keys.Delete when !search.Focused: Delete(); return true;
            case Keys.Alt | Keys.Enter: Properties(); return true;
            case Keys.Enter when Tree.Focused: Edit(); return true;
            case Keys.Apps or (Keys.Shift | Keys.F10) when Tree.Focused && Tree.SelectedNode != null: ShowMenu(Tree, Tree.SelectedNode.Bounds.Location); return true;
        }
        return base.ProcessCmdKey(ref msg, keys);
    }
    void CopyValue() { if (Details.SelectedItems.Count == 1) Copy(Details.SelectedItems[0].SubItems[1].Text); }
    void Copy(string value) { try { if (value != "") Clipboard.SetText(value); } catch (Exception e) { Error(e); } }
    void Error(Exception e) => MessageBox.Show(this, e.Message, "Network Tool", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
