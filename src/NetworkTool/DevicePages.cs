using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;

namespace NetworkTool;

record DeviceEvent(DateTime Time, int Id, long Record);
record DeviceRow(string Name, string Value, string Default = "", string Choices = "", DeviceEvent? Event = null, string? DriverFile = null);

sealed partial class WindowsStore
{
    // Expensive machine-wide providers run once per inventory. Only ordinary
    // managed data leaves a worker thread, never the WMI COM objects.
    internal sealed class DeviceReader
    {
        readonly Lazy<Dictionary<string, (string Signed, string Signer)>> signatures = new(() =>
        {
            var result = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            foreach (object row in QueryWmi(@"root\cimv2", "SELECT DeviceID, IsSigned, Signer FROM Win32_PnPSignedDriver WHERE DeviceClass='NET'"))
                if (row != null) result[Field(row, "DeviceID")] = (Field(row, "IsSigned"), Field(row, "Signer"));
            return result;
        });
        static Lazy<Dictionary<string, string>> Power(string name) => new(() =>
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (object row in QueryWmi(@"root\wmi", "SELECT InstanceName, Enable FROM " + name))
            {
                if (row == null) continue;
                string instance = Field(row, "InstanceName");
                int split = instance.LastIndexOf('_');
                if (split > 0) result[instance[..split]] = Field(row, "Enable");
            }
            return result;
        });
        readonly Lazy<Dictionary<string, string>> power = Power("MSPower_DeviceEnable"), wake = Power("MSPower_DeviceWakeEnable");
        internal List<DeviceRow> Read(Item item, int index) => DevicePage(item, index, signatures, power, wake);
    }

    static List<DeviceRow> DevicePage(Item item, int index,
        Lazy<Dictionary<string, (string Signed, string Signer)>> signatures,
        Lazy<Dictionary<string, string>> power, Lazy<Dictionary<string, string>> wake)
    {
        var rows = new List<DeviceRow>();
        void Add(string name, string value) { if (!string.IsNullOrWhiteSpace(value)) rows.Add(new(name, value)); }
        try
        {
            var p = item.Pnp!;
            using var driver = p.DriverPath == "" ? null : Open(p.DriverPath);
            switch (index)
            {
                case 6:
                    rows.AddRange(Advanced(driver).OrderBy(r => r.Name));
                    break;
                case 7:
                    string inf = Value(driver, "InfPath"), section = Value(driver, "InfSection");
                    string extension = Value(driver, "InfSectionExt");
                    if (!section.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) section += extension;
                    string image = "";
                    if (p.Service.Length > 0)
                    {
                        using var key = Open(Sys + @"Services\" + p.Service);
                        image = Value(key, "ImagePath");
                    }
                    Add("Driver provider", Value(driver, "ProviderName"));
                    Add("Driver date", Value(driver, "DriverDate"));
                    Add("Driver version", item.Driver);
                    try
                    {
                        if (signatures.Value.TryGetValue(item.Device, out var signature))
                        {
                            Add("Signed", signature.Signed);
                            Add("Package signer", signature.Signer);
                        }
                    }
                    catch (Exception e) { Add("Package signer", "Unavailable · " + e.Message); }
                    rows.AddRange(DriverFiles(image, inf, section));
                    Add("INF file", inf);
                    Add("INF section", section);
                    Add("Matching device ID", Value(driver, "MatchingDeviceId"));
                    Add("Service", p.Service);
                    Add("Driver image", image);
                    Add("Driver options", "Open Properties (Alt+Enter) → Driver for updates or rollback.");
                    if (PackageDirectory(inf) is string directory)
                        foreach (string file in Directory.EnumerateFiles(directory).Order()) Add("Package file", file);
                    break;
                case 8: DeviceProperties(item.Device, rows); break;
                case 9:
                    if (item.Device.Contains('\'') && item.Device.Contains('"')) throw new IOException("Cannot filter this instance ID.");
                    string quoted = item.Device.Contains('\'') ? "\"" + item.Device + "\"" : "'" + item.Device + "'";
                    var log = new EventLogQuery("Microsoft-Windows-Kernel-PnP/Configuration", PathType.LogName,
                        $"*[EventData[Data[@Name='DeviceInstanceId']={quoted}]]") { ReverseDirection = true };
                    using (var reader = new EventLogReader(log))
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            using var entry = reader.ReadEvent();
                            if (entry == null) break;
                            string message;
                            try { message = entry.FormatDescription() ?? entry.ProviderName ?? ""; }
                            catch (EventLogException) { message = entry.ProviderName ?? ""; }
                            if (entry.TimeCreated is DateTime time)
                                rows.Add(new("Kernel-PnP", Regex.Replace(message, @"\s+", " "),
                                    Event: new(time, entry.Id, entry.RecordId ?? 0)));
                        }
                    }
                    break;
                case 10:
                    foreach (object resource in QueryWmi(@"root\cimv2",
                        $"ASSOCIATORS OF {{Win32_PnPEntity.DeviceID=\"{WmiId(item.Device)}\"}} WHERE AssocClass=Win32_PnPAllocatedResource"))
                    {
                        if (resource == null) continue;
                        string type = ((dynamic)resource).Path_.Class;
                        switch (type)
                        {
                            case "Win32_IRQResource":
                                Add("IRQ", InterruptNumber(Property(resource, "IRQNumber")));
                                break;
                            case "Win32_DeviceMemoryAddress":
                            case "Win32_PortResource":
                                Add(type == "Win32_PortResource" ? "I/O port" : "Memory range",
                                    $"0x{Convert.ToUInt64(Property(resource,"StartingAddress")):X} – 0x{Convert.ToUInt64(Property(resource,"EndingAddress")):X}");
                                break;
                            default: Add(type, Field(resource, "Name")); break;
                        }
                    }
                    break;
                case 11:
                    foreach (var option in Advanced(driver))
                        if (Regex.IsMatch(option.Name, "power|wake|energy|sleep|offload|green|suspend|magic|eee|wol", RegexOptions.IgnoreCase))
                            Add(option.Name, option.Value);
                    foreach (var (settings, label) in new[] { (power, "Allow power off to save energy"), (wake, "Allow wake from this device") })
                    {
                        try { if (settings.Value.TryGetValue(item.Device, out string? value)) Add(label, value); }
                        catch (Exception e) { Add(label, "Unavailable · " + e.Message); }
                    }
                    break;
            }
        }
        catch (Exception error) { Add("Unavailable", error.Message); }
        if (rows.Count == 0) Add("Result", index == 9 ? "No retained Plug and Play configuration events for this adapter." :
            "Windows did not report these settings for this adapter.");
        return rows;
    }

    // WMI Automation represents CIM_UINT32 values as signed 32-bit integers.
    // Preserve the bits for message-signaled interrupts in the high range.
    internal static string InterruptNumber(object? value)
    {
        uint irq = value is int signed ? unchecked((uint)signed) : Convert.ToUInt32(value);
        return irq > int.MaxValue ? $"{unchecked((int)irq)} (0x{irq:X8})" : irq.ToString();
    }

    static IEnumerable<DeviceRow> Advanced(RegistryKey? driver)
    {
        using var parameters = driver?.OpenSubKey(@"Ndi\Params");
        if (parameters == null) yield break;
        foreach (var name in parameters.GetSubKeyNames())
        {
            using var k = parameters.OpenSubKey(name);
            if (k == null) continue;
            using var options = k.OpenSubKey("enum");
            string Meaning(string raw) => raw != "" && Value(options, raw) is { Length: > 0 } label ? label : raw;
            string caption = Value(k, "ParamDesc");
            if (caption.StartsWith('@')) caption = caption.Split(';').Last();
            string configured = Value(driver, name), fallback = Value(k, "Default");
            string choices = options == null ? "" : string.Join(" / ", options.GetValueNames().Select(Meaning));
            if (choices == "" && Value(k, "Min") is { Length: > 0 } min)
                choices = min + " – " + Value(k, "Max") + (Value(k, "Step") is { Length: > 0 } step ? $" (step {step})" : "");
            string current = configured.Length > 0 ? Meaning(configured) : fallback.Length > 0 ? Meaning(fallback) + " (default)" : "Not set";
            yield return new(caption == "" ? name : caption, TextValue(name, current), TextValue(name, Meaning(fallback)), choices);
        }
    }

    static string WmiId(string id) => id.Replace(@"\", @"\\").Replace("'", @"\'");
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupGetInfDriverStoreLocation(string inf, nint platform, nint locale,
        StringBuilder path, uint size, out uint required);

    static string? PackageDirectory(string inf)
    {
        if (inf == "" || Path.GetFileName(inf) != inf) return null;
        var buffer = new StringBuilder(1024);
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", inf);
        if (!SetupGetInfDriverStoreLocation(path, 0, 0, buffer, (uint)buffer.Capacity, out _)) return null;
        string? directory = Path.GetDirectoryName(buffer.ToString());
        if (directory == null || !directory.StartsWith(Path.Combine(Environment.SystemDirectory, @"DriverStore\FileRepository\"), StringComparison.OrdinalIgnoreCase)) return null;
        return directory;
    }

    static void DeviceProperties(string id, List<DeviceRow> rows)
    {
        foreach (dynamic entity in QueryWmi(@"root\cimv2", $"SELECT * FROM Win32_PnPEntity WHERE DeviceID='{WmiId(id)}'"))
        {
            dynamic output = entity.ExecMethod_("GetDeviceProperties");
            if (Property(output, "deviceProperties") is not Array properties) continue;
            foreach (object property in properties)
            {
                string key = Field(property, "KeyName");
                if (key.Length == 0) key = Field(property, "Key");
                object? raw = Property(property, "Data");
                if (raw is Array array and not byte[] and not string[])
                    raw = string.Join(", ", array.Cast<object>());
                string value = TextValue(key, raw);
                if (value != "") rows.Add(new(key, value));
            }
        }
        rows.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
    }
}

sealed partial class Browser
{
    internal readonly TextBox deviceFilter = new ThemeText() { Dock = DockStyle.Fill, PlaceholderText = "Filter properties or values", AccessibleName = "Filter device properties" };
    readonly Panel deviceFilterPanel = new() { Dock = DockStyle.Top, Height = 38, Padding = new(12, 5, 12, 5), Visible = false };
    int lastDeviceView = -1;
    List<DeviceRow>? deviceRows;
    readonly Dictionary<(Key, int), List<DeviceRow>> devicePages = new();
    readonly List<(Item Device, int Page)> pendingPages = new();
    WindowsStore.DeviceReader reader = new();
    int pageWorkers;
    internal int CachedPageCount => devicePages.Count;
    internal bool LoadingDevices => pendingPages.Count != 0 || pageWorkers != 0;
    internal Func<Item, int, List<DeviceRow>>? ReadPageOverride;
    internal IEnumerable<string> DeviceReadErrors => devicePages.SelectMany(pair => pair.Value
        .Where(r => r.Name == "Unavailable" || r.Value.StartsWith("Unavailable · "))
        .Select(r => $"{data.Items[pair.Key.Item1].Name} / {(pair.Key.Item2 == DeviceEvents ? "History" : views[pair.Key.Item2].Text)} / {r.Name} / {r.Value}"));

    // Queue management and presentation stay on the UI thread. A refresh
    // replaces the generation, so an old result cannot overwrite new data.
    void PreloadDevices()
    {
        reader = new();
        if (IsDisposed || Disposing) return;
        devicePages.Clear();
        pendingPages.Clear();
        foreach (var item in data.Sorted(Kind.Adapter).Where(i => i.Pnp != null).OrderByDescending(i => i.Role == "Physical"))
            foreach (int page in new[] { 6, 8, DeviceEvents, 10, 11, 7 }) pendingPages.Add((item, page));
        while (!IsDisposed && !Disposing && pageWorkers < 2 && pendingPages.Count > 0) ReadPendingPages();
    }

    async void ReadPendingPages()
    {
        pageWorkers++;
        try
        {
            while (!IsDisposed && !Disposing && pendingPages.Count > 0)
            {
                var generation = reader;
                var selectedDevice = Current;
                int wanted = view == HistoryView ? DeviceEvents : view;
                int next = pendingPages.FindIndex(p => p.Device == selectedDevice && p.Page == wanted);
                if (next < 0) next = pendingPages.FindIndex(p => p.Device == selectedDevice);
                if (next < 0) next = 0;
                var (device, page) = pendingPages[next];
                pendingPages.RemoveAt(next);
                List<DeviceRow> rows;
                Func<Item, int, List<DeviceRow>> read = ReadPageOverride ?? generation.Read;
                try { rows = await Task.Run(() => read(device, page)); }
                catch (Exception e) { rows = [new("Unavailable", e.Message)]; }
                if (IsDisposed || Disposing || generation != reader) continue;
                devicePages[(device.Key, page)] = rows;
                if (Current?.Key == device.Key && view == HistoryView && page == DeviceEvents)
                    ShowTab(HistoryView);
                else if (Current?.Key == device.Key && view == page)
                {
                    deviceRows = rows;
                    RenderDeviceRows();
                }
            }
        }
        finally { pageWorkers--; }
    }

    void DeviceOverview(Item item)
    {
        if (item.Pnp is not DeviceInfo p) return;
        Row("Device type", "Network adapters");
        Row("Manufacturer", item.Manufacturer);
        Row("Location", p.Location);
        Row("Device status", !item.Present ? "Not present" : p.Problem switch
        {
            22 => "This device is disabled (Code 22).",
            0 when item.State == "Started" => "This device is working properly.",
            null or 0 => item.State,
            _ => $"Device Manager code {p.Problem}. Open Properties for details."
        });
        Row("Device Manager visibility", item.Visibility);
        Row("Adapter type", item.Role);
        Row("Tunnel protocol", p.Protocol);
        Row("MAC address", item.Mac);
        Row("Link speed", item.Rate);
        Row("Driver version", item.Driver);
        Row("Service", p.Service);
        Row("Device instance ID", item.Device);
        Row("Interface ID", p.InterfaceId?.ToString("B") ?? "");
        Row("Device status flags", $"0x{p.Flags:X8}");
        if (item.Flags is int flags) Row("Driver characteristics", $"0x{flags:X}");
    }

    void LoadDevicePage(Item item, int index)
    {
        if (devicePages.TryGetValue((item.Key, index), out deviceRows)) RenderDeviceRows();
        else Row("Reading", "Loading adapter properties…");
    }

    void RenderDeviceRows()
    {
        if (deviceRows == null || view < 6 || Current?.IsDevice != true) return;
        Details.BeginUpdate();
        try
        {
            Details.Items.Clear();
            if (view == 6 && Details.Columns.Count == 2)
            {
                Details.Columns[1].Text = "Current";
                Details.Columns.Add("Default");
                Details.Columns.Add("Available values");
            }
            string filter = deviceFilter.Text.Trim();
            bool MatchesRow(DeviceRow row) => filter.Length == 0 ||
                string.Join("  ", row.Name, row.Value, row.Default, row.Choices).Contains(filter, StringComparison.CurrentCultureIgnoreCase);
            var files = deviceRows.Where(r => r.DriverFile != null && MatchesRow(r)).Select(r => r.DriverFile).ToHashSet();
            foreach (var row in deviceRows)
            {
                if (row.DriverFile != null ? !files.Contains(row.DriverFile) : !MatchesRow(row)) continue;
                if (view != 6)
                {
                    Row(row.Name, row.Value);
                    if (row.DriverFile == row.Value) Details.Items[^1].SubItems[0].ForeColor = Style.Accent;
                }
                else
                {
                    var line = new ListViewItem([row.Name, row.Value, row.Default, row.Choices]) { ToolTipText = string.Join("  ", row.Name, row.Value, row.Default, row.Choices), UseItemStyleForSubItems = false };
                    line.SubItems[0].ForeColor = Style.Faint;
                    Details.Items.Add(line);
                }
            }
        }
        finally { Details.EndUpdate(); Fit(); }
    }
}
