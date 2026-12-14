using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NetworkTool;

enum DeviceAction { Enable, Disable, Uninstall }
interface IDeviceCommands
{
    string ChangeDevice(Item item, DeviceAction action);
    string Scan();
    Task PropertiesAsync(Item item, nint owner);
}

sealed partial class WindowsStore : IDeviceCommands
{
    static void CheckDevice(Item item)
    {
        if (!item.IsDevice || item.Pnp == null || item.Key != Key.ForDevice(item.Device) || item.Device.Contains('"') ||
            !NetworkDeviceIds().Contains(item.Device, StringComparer.OrdinalIgnoreCase) ||
            CM_Locate_DevNode(out uint node, item.Device, 1) != 0 ||
            !DeviceString(node, 5).Equals(item.Pnp.Service, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This device has changed. Refresh to check the selected adapter.");
    }

    public string ChangeDevice(Item item, DeviceAction action)
    {
        CheckDevice(item);
        bool present = CM_Locate_DevNode(out uint node, item.Device, 0) == 0;
        if (present != item.Present || (present && (CM_Get_DevNode_Status(out uint flags, out uint problem, node, 0) != 0 ||
            problem != item.Pnp!.Problem || (action == DeviceAction.Disable && (flags & 0x2000) == 0))))
            throw new InvalidOperationException("Device state has changed. Refresh to check this adapter.");
        string verb = action switch
        {
            DeviceAction.Enable when present && item.Disabled => "/enable-device",
            DeviceAction.Disable when present && !item.Disabled => "/disable-device",
            DeviceAction.Uninstall => "/remove-device",
            _ => throw new InvalidOperationException("That device operation is unavailable.")
        };
        return Run("pnputil.exe", [verb, item.Device]);
    }
    public string Scan() => Run("pnputil.exe", ["/scan-devices"]);

    public async Task PropertiesAsync(Item item, nint owner)
    {
        await Task.Run(() => CheckDevice(item));
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "rundll32.exe"))
        {
            WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false,
            Arguments = $"devmgr.dll,DeviceProperties_RunDLL /DeviceID \"{item.Device}\""
        };
        using var process = Process.Start(start) ?? throw new IOException("Could not open device properties.");
        using var placement = new DialogPlacement(owner, process);
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException($"Device properties returned {process.ExitCode}.");
    }

    [DllImport("setupapi.dll")]
    static extern bool SetupDiLoadClassIcon(ref Guid classId, out nint icon, out int index);

    [StructLayout(LayoutKind.Sequential)]
    struct ClassImages { public uint Size; public nint List, Reserved; }
    [DllImport("setupapi.dll")]
    static extern bool SetupDiGetClassImageList(ref ClassImages data);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiGetClassImageIndex(ref ClassImages data, ref Guid id, out int index);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyClassImageList(ref ClassImages data);
    [DllImport("comctl32.dll")]
    static extern nint ImageList_GetIcon(nint list, int index, uint flags);

    static nint DeviceManagerIcon(Guid id)
    {
        var images = new ClassImages { Size = (uint)Marshal.SizeOf<ClassImages>() };
        if (!SetupDiGetClassImageList(ref images)) return 0;
        try
        {
            return SetupDiGetClassImageIndex(ref images, ref id, out int index) ? ImageList_GetIcon(images.List, index, 1) : 0;
        }
        finally { SetupDiDestroyClassImageList(ref images); }
    }

    internal static Image NetworkClassIcon(int size)
    {
        Guid id = new(Class);
        nint icon = DeviceManagerIcon(id);
        if (icon == 0 && (!SetupDiLoadClassIcon(ref id, out icon, out _) || icon == 0))
            return Style.Glyph(0xe968, Style.Accent, size);
        try
        {
            using var native = Icon.FromHandle(icon);
            using var bmp = native.ToBitmap();
            return new Bitmap(bmp, size, size);
        }
        finally { DestroyIcon(icon); }
    }
}

sealed partial class Browser
{
    readonly ToolStripDropDownButton deviceOptions = new("Devices");
    readonly ToolStripMenuItem showHidden = new("Show hidden devices") { CheckOnClick = true };
    readonly ToolStripMenuItem showAbsent = new("Show non-present devices") { CheckOnClick = true };

    static string FolderName(Kind kind) => kind switch
    {
        Kind.Adapter => "Network Adapters", Kind.Connection => "Network Connections", _ => "Network Profiles"
    };

    void SetupDeviceControls()
    {
        Disposed += (_, _) => classImage?.Dispose();
        deviceOptions.DropDownOpening += (_, _) =>
        {
            deviceOptions.DropDown.BackColor = Style.Bar;
            foreach (ToolStripItem command in deviceOptions.DropDownItems) command.ForeColor = Style.Text;
        };
        deviceOptions.DropDownItems.AddRange(new ToolStripItem[] { showHidden, showAbsent, new ToolStripSeparator() });
        deviceOptions.DropDownItems.Add("Scan for hardware changes", null, (_, _) => ScanDevices());
        deviceOptions.DropDownItems.Add("Update or roll back driver…", null, (_, _) => DriverOptions());
        deviceOptions.DropDownOpening += (_, _) => deviceOptions.DropDownItems[4].Enabled = Current is { IsDevice: true, Present: true };
        commands.Items.Add(deviceOptions);
        foreach (var filter in new[] { showHidden, showAbsent })
            filter.Click += (_, _) => Build(Current is { IsDevice: true } i && !Matches(i) ? Kind.Adapter : selected);
        historySource.Items.AddRange(["All sources", "Kernel-PnP", "NetworkProfile"]);
        historySource.SelectedIndex = 0;
        deviceFilterPanel.Controls.AddRange([deviceFilter, historySource]);
        historySource.SelectedIndexChanged += (_, _) =>
        {
            if (view == HistoryView && Current?.IsDevice == true) ShowTab(view);
        };
        deviceFilter.TextChanged += (_, _) =>
        {
            if (view == HistoryView) ShowTab(view);
            else RenderDeviceRows();
        };
        deviceFilter.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { deviceFilter.Clear(); Details.Focus(); e.SuppressKeyPress = true; }
        };
    }

    static bool CanChangeDevice(Item item) => item.Present && item.AdminKnown && (item.Disabled || item.Pnp?.CanDisable == true);
    void DeviceToggle()
    {
        if (busy || Current is not { IsDevice: true } x || store is not IDeviceCommands devices || !CanChangeDevice(x)) return;
        if (!x.Disabled && !Confirm("Disable " + x.Name + "?", "This disables the adapter and interrupts every connection using it.")) return;
        Reload(() => devices.ChangeDevice(x, x.Disabled ? DeviceAction.Enable : DeviceAction.Disable));
    }
    void DeviceUninstall()
    {
        if (busy || Current is not { IsDevice: true } x || store is not IDeviceCommands devices) return;
        if (Confirm("Uninstall device “" + x.Name + "”?", x.Device +
            "\n\nWindows will remove this device instance. Connections may drop and custom settings may be lost. The driver package stays installed and Windows may rediscover the adapter."))
            Reload(() => devices.ChangeDevice(x, DeviceAction.Uninstall), x.Key);
    }
    void ScanDevices()
    {
        if (!busy && store is IDeviceCommands devices) Reload(devices.Scan);
    }
    void DriverOptions()
    {
        if (Current is not { IsDevice: true, Present: true }) return;
        Switch(7);
        foot.Text = "In Properties, open Driver to update or roll back the driver.";
        DeviceProperties();
    }
    async void DeviceProperties()
    {
        if (busy || Current is not { IsDevice: true } x || store is not IDeviceCommands devices ||
            !pendingCommands.Add((x.Key, "device"))) return;
        try
        {
            await devices.PropertiesAsync(x, Handle);
            if (!IsDisposed && !Disposing) { PreloadDevices(); ConnectionChanged(); }
        }
        catch (Exception e) { if (!IsDisposed && !Disposing) Error(e); }
        finally { pendingCommands.Remove((x.Key, "device")); }
    }

    Image? classImage;
    void AddDeviceIcons()
    {
        int size = images.ImageSize.Width;
        if (classImage?.Width != size)
        {
            classImage?.Dispose();
            classImage = WindowsStore.NetworkClassIcon(size);
        }
        var image = classImage;
        images.Images.Add(image);
        using var disabled = new Bitmap(image);
        using (var g = Graphics.FromImage(disabled))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float d = size * .60f, left = size - d - 1, top = left, cx = left + d / 2;
            g.FillEllipse(Brushes.White, left, top, d, d);
            g.DrawEllipse(Pens.DimGray, left, top, d, d);
            g.FillRectangle(Brushes.Black, cx - .10f*d, top + .18f*d, .2f*d, .38f*d);
            g.FillPolygon(Brushes.Black, new PointF[] { new(cx - .3f*d, top + .48f*d), new(cx + .3f*d, top + .48f*d), new(cx, top + .83f*d) });
        }
        images.Images.Add(disabled);
        using var ghost = new Bitmap(size, size);
        using (var g = Graphics.FromImage(ghost))
        using (var alpha = new System.Drawing.Imaging.ImageAttributes())
        {
            alpha.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = .4f });
            g.DrawImage(image, new Rectangle(0, 0, size, size), 0, 0, size, size, GraphicsUnit.Pixel, alpha);
        }
        images.Images.Add(ghost);
    }
}
