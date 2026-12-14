namespace NetworkTool;

// Keep the MessageBox.Show conventions used by this app. A Yes/No prompt
// always starts on No, even if the caller omits the default button.
sealed class AppMessageBox : ThemedForm
{
    readonly Panel body = new() { Dock = DockStyle.Fill, AutoScroll = true };
    readonly FlowLayoutPanel actions = new() { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
    readonly PictureBox symbol = new() { SizeMode = PictureBoxSizeMode.Zoom };
    readonly Label heading = new() { AutoSize = true, UseMnemonic = false };
    readonly Label detail = new() { AutoSize = true, UseMnemonic = false };
    readonly bool confirm;

    public static DialogResult Show(IWin32Window? owner, string text, string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
    {
        using var dialog = new AppMessageBox(text, caption, buttons, icon);
        dialog.StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        var result = dialog.ShowDialog(owner);
        return dialog.confirm && result != DialogResult.Yes ? DialogResult.No : result;
    }

    AppMessageBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        confirm = buttons switch
        {
            MessageBoxButtons.YesNo => true,
            MessageBoxButtons.OK => false,
            _ => throw new ArgumentOutOfRangeException(nameof(buttons))
        };
        Text = "Network Tool";
        AccessibleRole = AccessibleRole.Alert;
        AccessibleName = caption;
        AccessibleDescription = text;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new(96, 96);
        heading.Font = new Font(Font.FontFamily, Font.SizeInPoints * 1.3f, FontStyle.Bold);
        heading.Text = caption;
        detail.Text = text;
        symbol.Image = icon switch
        {
            MessageBoxIcon.Warning => SystemIcons.Warning.ToBitmap(),
            MessageBoxIcon.Error => SystemIcons.Error.ToBitmap(),
            MessageBoxIcon.Information => SystemIcons.Information.ToBitmap(),
            _ => null
        };
        body.Controls.AddRange([symbol, heading, detail]);
        Controls.AddRange([body, actions]);

        Button Add(string label, DialogResult result, int tabIndex)
        {
            var button = new ThemeButton { Text = label, DialogResult = result, TabIndex = tabIndex,
                UseVisualStyleBackColor = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            actions.Controls.Add(button);
            return button;
        }
        var safe = confirm ? Add("&No", DialogResult.No, 1) : Add("OK", DialogResult.OK, 0);
        if (confirm) Add("&Yes", DialogResult.Yes, 0);
        AcceptButton = CancelButton = safe;
        ActiveControl = safe;
    }

    protected override void ApplyTheme(bool initial)
    {
        BackColor = body.BackColor = Style.Paper;
        heading.ForeColor = detail.ForeColor = Style.Text;
        actions.BackColor = Style.Bar;
        actions.ForeColor = Style.Dark ? Style.Text : SystemColors.ControlText;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitMessage();
        if (Owner != null) CenterToParent(); else CenterToScreen();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitMessage();
    }

    void FitMessage()
    {
        int D(int pixels) => LogicalToDeviceUnits(pixels);
        var area = Screen.FromControl(this).WorkingArea;
        int width = Math.Min(D(504), Math.Max(1, area.Width - D(36)));
        int pad = D(22), iconSize = D(32);
        body.AutoScrollPosition = Point.Empty;
        symbol.SetBounds(pad, pad, iconSize, iconSize);
        int left = symbol.Image == null ? pad : symbol.Right + D(15);
        int wrap = Math.Max(1, width - left - pad - SystemInformation.VerticalScrollBarWidth);
        heading.MaximumSize = detail.MaximumSize = new Size(wrap, 0);
        heading.Location = new(left, pad);
        detail.Location = new(left, heading.Bottom + D(9));
        body.AutoScrollMargin = new(0, pad);
        actions.Padding = new(pad, D(14), pad, D(14));
        foreach (Button b in actions.Controls)
        {
            b.MinimumSize = new(D(94), D(32));
            b.Margin = new(D(9), 0, 0, 0);
        }
        actions.Height = actions.Controls.Cast<Button>().Max(b => b.Height) + actions.Padding.Vertical;
        int desired = Math.Max(detail.Bottom, symbol.Bottom) + pad + actions.Height;
        ClientSize = new(width, Math.Min(desired, area.Height * 3 / 4));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.C))
        {
            try { Clipboard.SetText(heading.Text + "\r\n\r\n" + detail.Text); }
            catch (System.Runtime.InteropServices.ExternalException) { System.Media.SystemSounds.Beep.Play(); }
            return true;
        }
        if (body.VerticalScroll.Visible && keyData is Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End)
        {
            int page = body.ClientSize.Height - Font.Height;
            int y = -body.AutoScrollPosition.Y;
            body.AutoScrollPosition = new(0, keyData switch
            {
                Keys.Home => 0, Keys.End => body.VerticalScroll.Maximum,
                Keys.PageUp => Math.Max(0, y - page), _ => y + page
            });
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            symbol.Image?.Dispose();
            heading.Font.Dispose();
        }
        base.Dispose(disposing);
    }
}
