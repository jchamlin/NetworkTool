using System.Text.Json;

namespace NetworkTool;

// A null group is the root. A group without an ID is a folder.
sealed record TreePosition(Kind? Group, Guid? Id)
{
    public static TreePosition From(object? tag) => tag switch
    {
        Key key => new(key.Kind, key.Id),
        Kind kind => new(kind, null),
        _ => new(null, null)
    };

    public object ToTag()
    {
        if (Group is not Kind kind) return "Network";
        return Id is Guid id ? new Key(kind, id) : kind;
    }
}

sealed record BrowserLayout(int X, int Y, int Width, int Height, int Dpi, bool Maximized,
    int LeftWidth, int TopHeight, bool RootOpen, bool AdaptersOpen, bool NetworksOpen,
    TreePosition Selection, TreePosition Top, int NetworkTab, int AdapterTab)
{
    public bool DevicesOpen { get; init; }
    public bool ShowHidden { get; init; }
    public bool ShowAbsent { get; init; }
    public int DeviceTab { get; init; }

    // Older layouts stored just the tab for the last selected item.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Tab { get; init; }

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "NetworkTool", "layout.json");

    public static BrowserLayout? Read(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var layout = JsonSerializer.Deserialize<BrowserLayout>(File.ReadAllText(path));
            if (layout is not { Width: > 0 and <= 65536, Height: > 0 and <= 65536, Dpi: >= 48 and <= 960,
                Selection: not null, Top: not null }) return null;
            if (layout.Tab is int oldTab && layout.Selection.ToTag() is Key key)
                layout = key.Kind == Kind.Connection ? layout with { AdapterTab = oldTab, Tab = null }
                    : layout with { NetworkTab = oldTab, Tab = null };
            return layout;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void Save(string path)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public int Scale(int value, int dpi) => (int)Math.Round(Math.Clamp(value, 0, 65536) * (double)dpi / Dpi);

    public Rectangle Placement(Size minimum, int dpi)
    {
        var area = Screen.FromRectangle(new Rectangle(X, Y, Width, Height)).WorkingArea;
        int w = Math.Min(area.Width, Math.Max(minimum.Width, Scale(Width, dpi)));
        int h = Math.Min(area.Height, Math.Max(minimum.Height, Scale(Height, dpi)));
        return new(Math.Clamp(X, area.Left, area.Right - w), Math.Clamp(Y, area.Top, area.Bottom - h), w, h);
    }
}

sealed partial class Browser
{
    readonly string? layoutPath;
    readonly BrowserLayout? layout;
    bool maximized, loaded;

    void RestoreWindow()
    {
        if (layout == null) return;
        networkTab = layout.NetworkTab;
        adapterTab = layout.AdapterTab;
        deviceTab = layout.DeviceTab == DeviceEvents ? HistoryView : layout.DeviceTab;
        showHidden.Checked = layout.ShowHidden;
        showAbsent.Checked = layout.ShowAbsent;
        StartPosition = FormStartPosition.Manual;
        Bounds = layout.Placement(MinimumSize, layout.Dpi);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (layout != null)
        {
            // Use the DPI of the restored monitor once the native window exists.
            Bounds = layout.Placement(MinimumSize, DeviceDpi);
            if (layout.Maximized) WindowState = FormWindowState.Maximized;
            RestoreSplitter(columns, columns.Width, layout.LeftWidth);
            RestoreSplitter(right, right.Height, layout.TopHeight);
        }
        if (loaded) Populate();
        else
        {
            deviceFilterPanel.Visible = sourcePanel.Visible = tabs.Visible = explanation.Visible = false;
            Actions();
            foot.Text = "Refresh failed. Press F5 to retry.";
        }

        void RestoreSplitter(SplitContainer split, int length, int distance)
        {
            int limit = length - split.Panel2MinSize - split.SplitterWidth;
            if (limit >= split.Panel1MinSize && distance > 0)
                split.SplitterDistance = Math.Clamp(layout!.Scale(distance, DeviceDpi), split.Panel1MinSize, limit);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized) maximized = WindowState == FormWindowState.Maximized;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (loaded && layoutPath != null && nodes.Count > 0)
        {
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var current = new BrowserLayout(bounds.X, bounds.Y, bounds.Width, bounds.Height, DeviceDpi, maximized,
                columns.SplitterDistance, right.SplitterDistance, nodes["Network"].IsExpanded,
                nodes[Kind.Connection].IsExpanded, nodes[Kind.Network].IsExpanded,
                TreePosition.From(selected), TreePosition.From(Tree.TopNode?.Tag), networkTab, adapterTab)
            {
                DevicesOpen = nodes[Kind.Adapter].IsExpanded, DeviceTab = deviceTab,
                ShowHidden = showHidden.Checked, ShowAbsent = showAbsent.Checked
            };
            try { current.Save(layoutPath); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(error.Message);
            }
        }
        base.OnFormClosed(e);
    }
}
