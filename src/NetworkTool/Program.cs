using System.Security.Principal;
using System.Diagnostics;

namespace NetworkTool;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        try
        {
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                if (args.Contains("--admin")) throw new InvalidOperationException("Windows did not grant administrator access.");
                var launch = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
                launch.ArgumentList.Add("--admin");
                Process.Start(launch);
                return;
            }
            Application.Run(new Browser(new WindowsStore()));
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { }
        catch (Exception e) { MessageBox.Show(e.Message, "Network Tool", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
static class Style
{
    public static bool Dark => !SystemInformation.HighContrast &&
        (int?)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) == 0;
    public static Color Text => Dark ? Color.FromArgb(240, 240, 240) : SystemColors.WindowText;
    public static Color Paper => Dark ? Color.FromArgb(31, 31, 31) : SystemColors.Window;
    public static Color Bar => Dark ? Color.FromArgb(44, 44, 44) : SystemColors.Control;
    public static Color Faint => Dark ? Color.FromArgb(192, 192, 192) : SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(82, 91, 102);
    public static Color Accent => SystemInformation.HighContrast ? SystemColors.WindowText : Dark ? Color.FromArgb(115, 206, 255) : Color.FromArgb(0, 91, 159);
    public static Color Green => SystemInformation.HighContrast ? SystemColors.WindowText : Dark ? Color.FromArgb(94, 219, 158) : Color.FromArgb(0, 117, 75);
    public static Image Glyph(int code, Color color, int size)
    {
        var b = new Bitmap(size, size);
        using var g = Graphics.FromImage(b);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var f = new Font("Segoe Fluent Icons", size * .86f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(char.ConvertFromUtf32(code), f, brush, new RectangleF(0, 0, size, size), center);
        return b;
    }
}
sealed class Editor : Form
{
    readonly TextBox title = new(), description = new();
    readonly ComboBox category = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox enabledBox = new() { Text = "Enable this adapter", AutoSize = true };
    public Change Result => new(title.Text.Trim(), description.Text, category.SelectedIndex, !enabledBox.Checked);
    public Editor(Item item)
    {
        Text = item.Adapter ? "Edit network adapter" : "Edit network";
        FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new(96, 96);
        ClientSize = new(456, item.Adapter ? 205 : 265);
        void Field(string name, Control control, int top)
        {
            Controls.Add(new Label { Left = 20, Top = top, Width = 416, Height = 22, Text = name });
            control.SetBounds(20, top + 22, 416, 26); Controls.Add(control);
        }
        title.Text = item.Name; title.MaxLength = item.Adapter ? 256 : 128; title.ReadOnly = !item.CanRename;
        Field("&Name", title, 16);
        description.Text = item.Description; description.MaxLength = 1024;
        category.Items.AddRange(["Public", "Private", "Domain"]);
        category.SelectedIndex = item.Category is >= 0 and <= 2 ? item.Category : -1;
        category.Enabled = item.Category is 0 or 1;
        enabledBox.Checked = !item.Disabled;
        if (!item.Adapter)
        {
            Field("&Description", description, 78);
            Field("Network &category", category, 140);
        }
        else
        {
            enabledBox.Location = new Point(20, 78); enabledBox.Enabled = item.Installed || item.Disabled;
            Controls.Add(enabledBox);
            Controls.Add(new Label { Text = item.Hardware, AutoEllipsis = true, Bounds = new Rectangle(20, 107, 416, 25), ForeColor = Style.Faint });
        }
        var save = new Button { Text = "Save", DialogResult = DialogResult.OK, Bounds = new Rectangle(240, ClientSize.Height - 50, 94, 32) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(342, ClientSize.Height - 50, 94, 32) };
        Controls.AddRange([save, cancel]); AcceptButton = save; CancelButton = cancel;
    }
}
