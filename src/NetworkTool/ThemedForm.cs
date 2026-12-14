using System.Runtime.InteropServices;

namespace NetworkTool;

abstract class ThemedForm : Form
{
    const int WM_SETTINGCHANGE = 0x001A, WM_THEMECHANGED = 0x031A;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    // Elevated windows can miss broadcasts from the desktop. Check only the two
    // preferences on the UI thread, without rereading the network inventory.
    readonly System.Windows.Forms.Timer watch = new() { Interval = 1000 };
    (bool Dark, bool Contrast)? applied;
    bool pending;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        watch.Tick += (_, _) => RefreshTheme();
        watch.Start();
        RefreshTheme();
    }

    protected override void OnShown(EventArgs e)
    {
        if (Modal && Owner != null) DialogPlacement.Center(Handle, Owner.Handle);
        base.OnShown(e);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg is WM_SETTINGCHANGE or WM_THEMECHANGED && watch.Enabled && !pending && IsHandleCreated && !Disposing)
        {
            pending = true;
            BeginInvoke(() => { pending = false; RefreshTheme(); });
        }
    }

    void RefreshTheme()
    {
        if (!IsHandleCreated || Disposing || IsDisposed) return;
        var current = (Style.Dark, SystemInformation.HighContrast);
        if (applied == current) return;
        bool initial = applied == null;
        applied = current;
        // Reapply even System mode. WinForms caches its alternative SystemColors
        // palette independently of the current Windows app preference.
        Application.SetColorMode(Application.ColorMode);
        if (!IsHandleCreated || Disposing || IsDisposed) return;
        int dark = Style.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        BackColor = Style.Bar;
        ForeColor = Style.Dark ? Style.Text : SystemColors.ControlText;
        if (!initial) RefreshControls(this);
        ApplyTheme(initial);
        Invalidate(true);
    }

    // These Win32 controls pick their native theme when their handle is created.
    // Recreate just those handles, keeping the forms and their managed state.
    static void RefreshControls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is IThemeControl control && child.IsHandleCreated) control.RefreshTheme();
            else if (child.HasChildren) RefreshControls(child);
        }
    }
    interface IThemeControl { void RefreshTheme(); }
    // The native theme can replace just one half of the system highlight
    // color pair. Paint both halves together, with a focus mark at the edge.
    static void PaintSelection(Control control, Graphics graphics, Rectangle row, bool active)
    {
        Color background = Style.Dark
            ? active ? Color.FromArgb(64, 78, 91) : Color.FromArgb(55, 55, 55)
            : active ? Color.FromArgb(210, 233, 252) : Color.FromArgb(231, 231, 231);
        using var fill = new SolidBrush(background);
        graphics.FillRectangle(fill, row);
        if (!active) return;
        int width = control.LogicalToDeviceUnits(3);
        using var mark = new SolidBrush(Style.Accent);
        graphics.FillRectangle(mark, 0, row.Top + width, width, Math.Max(1, row.Height - 2 * width));
    }

    static void DrawRowText(Graphics g, string text, Font font, Rectangle bounds)
    {
        if (bounds.Width <= 0) return;
        // Draw the foreground with GDI+ as well. Win32 UI Modernizer can
        // replace the GDI text color on selected rows after we choose it.
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var textBrush = new SolidBrush(Style.Dark ? Color.White : Color.FromArgb(24, 24, 24));
        var oldHint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.DrawString(text, font, textBrush, bounds, format);
        g.TextRenderingHint = oldHint;
    }

    protected sealed class ThemeList : ListView, IThemeControl
    {
        public ThemeList() { DoubleBuffered = true; }
        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            // Owner-drawn lists otherwise inherit the classic black header text.
            if (!Style.Dark || e.Header == null) { e.DrawDefault = true; return; }
            var bounds = e.Bounds;
            using var background = new SolidBrush(Style.Bar);
            e.Graphics.FillRectangle(background, bounds);
            using var divider = new Pen(Color.FromArgb(80, 80, 80));
            e.Graphics.DrawLine(divider, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom);
            bounds.Inflate(-LogicalToDeviceUnits(5), 0);
            DrawRowText(e.Graphics, e.Header.Text, Font, bounds);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (OwnerDraw) Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            if (OwnerDraw) Invalidate();
        }

        // Clearing the selection can leave the keyboard anchor on that row.
        // Native drawing would still add the system focus rectangle there.
        static bool PaintRow(ListViewItem item) => item.Selected || item.Focused;

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            e.DrawDefault = !PaintRow(e.Item);
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            if (e.Item == null || !PaintRow(e.Item) || e.SubItem == null) { e.DrawDefault = true; return; }
            var cell = e.Bounds;
            if (e.ColumnIndex == 0) cell.Width = Columns[0].Width;
            // An unselected keyboard anchor looks like an inactive selection.
            PaintSelection(this, e.Graphics, cell, active: Focused && e.Item.Selected);
            // Match the native report view's subitem padding in device pixels.
            int inset = 6;
            if (e.ColumnIndex == 0 && SmallImageList is { } images)
            {
                if (e.Item.ImageIndex >= 0 && e.Item.ImageIndex < images.Images.Count)
                    images.Draw(e.Graphics, cell.Left + LogicalToDeviceUnits(2),
                        cell.Top + (cell.Height - images.ImageSize.Height) / 2, e.Item.ImageIndex);
                inset = images.ImageSize.Width + LogicalToDeviceUnits(5);
            }
            cell.X += inset;
            cell.Width -= inset + LogicalToDeviceUnits(3);
            DrawRowText(e.Graphics, e.SubItem.Text, Font, cell);
        }

        public void RefreshTheme()
        {
            var top = TopItem;
            RecreateHandle();
            if (top != null) TopItem = top;
        }
    }
    protected sealed class ThemeTree : TreeView, IThemeControl
    {
        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            if (e.Node is not { IsSelected: true } node || node.IsEditing || ImageList == null)
            {
                e.DrawDefault = true;
                return;
            }
            var row = new Rectangle(0, e.Bounds.Top, ClientSize.Width, e.Bounds.Height);
            PaintSelection(this, e.Graphics, row, active: Focused);
            var label = node.Bounds;
            var icon = ImageList.ImageSize;
            int left = label.Left - icon.Width - LogicalToDeviceUnits(2);
            if (node.SelectedImageIndex >= 0 && node.SelectedImageIndex < ImageList.Images.Count)
                ImageList.Draw(e.Graphics, left, row.Top + (row.Height - icon.Height) / 2, node.SelectedImageIndex);
            if (node.Nodes.Count > 0 && ShowPlusMinus)
            {
                int x = left - Indent / 2, y = row.Top + row.Height / 2, d = LogicalToDeviceUnits(4);
                using var pen = new Pen(Style.Text, LogicalToDeviceUnits(1));
                if (node.IsExpanded) e.Graphics.DrawLines(pen, new Point[] { new(x - d, y - d/2), new(x, y + d/2), new(x + d, y - d/2) });
                else e.Graphics.DrawLines(pen, new Point[] { new(x - d/2, y - d), new(x + d/2, y), new(x - d/2, y + d) });
            }
            label.X += LogicalToDeviceUnits(2);
            label.Width = ClientSize.Width - label.X;
            DrawRowText(e.Graphics, node.Text, Font, label);
        }

        public void RefreshTheme()
        {
            if (SelectedNode?.IsEditing == true)
            {
                AfterLabelEdit -= Finish;
                AfterLabelEdit += Finish;
                return;
            }
            var top = TopNode;
            RecreateHandle();
            if (top != null) TopNode = top;
        }
        void Finish(object? sender, NodeLabelEditEventArgs e)
        {
            AfterLabelEdit -= Finish;
            BeginInvoke(RefreshTheme);
        }
    }
    protected sealed class ThemeText : TextBox, IThemeControl
    {
        public void RefreshTheme() => RecreateHandle();
    }
    protected sealed class ThemeCombo : ComboBox, IThemeControl
    {
        public void RefreshTheme() => RecreateHandle();
    }
    protected sealed class ThemeButton : Button, IThemeControl
    {
        public void RefreshTheme() => RecreateHandle();
    }
    protected sealed class ThemeCheck : CheckBox, IThemeControl
    {
        public void RefreshTheme() => RecreateHandle();
    }

    protected abstract void ApplyTheme(bool initial);

    protected override void Dispose(bool disposing)
    {
        if (disposing) watch.Dispose();
        base.Dispose(disposing);
    }
}
