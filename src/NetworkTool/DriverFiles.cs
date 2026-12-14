using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTool;

sealed partial class WindowsStore
{
    // Both queues are for inspection only. Never commit them or run an INF installer.
    // First resolve CopyFiles, then check the installed targets against local catalogs.
    const uint ScanNames = 0x04, ScanSigners = 0x40, UseOemCatalogs = 0x800;
    const uint NotifyPath = 0x0f, NotifySigner = 0x40;
    static readonly string WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SignerInfo
    {
        public string Target, Source;
        public uint Error, Flags;
        public string? Signer, Version, Catalog;
    }
    delegate uint QueueCallback(nint context, uint kind, nint param, nint other);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern nint SetupOpenInfFile(string path, string? className, uint style, out uint line);
    [DllImport("setupapi.dll")] static extern void SetupCloseInfFile(nint inf);
    [DllImport("setupapi.dll")] static extern nint SetupOpenFileQueue();
    [DllImport("setupapi.dll")] static extern bool SetupCloseFileQueue(nint queue);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupInstallFilesFromInfSection(nint inf, nint layout, nint queue, string section, string? root, uint flags);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupScanFileQueue(nint queue, uint flags, nint owner, QueueCallback callback, nint context, out uint result);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupQueueCopy(nint queue, string root, string? sub, string name, string? description,
        string? tag, string targetDir, string targetName, uint flags);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupGetLineText(nint context, nint inf, string section, string key, StringBuilder text, uint size, out uint required);

    internal static string? InstalledPath(string image, string? store = null)
    {
        string path = image.Trim().Trim('"');
        if (path.Length == 0) return null;
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(WindowsDirectory, path[12..]);
        if (path.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(WindowsDirectory, path);
        if (path.StartsWith(@".\", StringComparison.Ordinal) && store != null)
        {
            path = Path.GetFullPath(path, store);
            if (!path.StartsWith(store + @"\", StringComparison.OrdinalIgnoreCase)) return null;
        }
        // Never resolve a driver relative to the working directory.
        if (!Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0]) || path[1] != ':' ||
            path.Contains('"') || path.Contains('\0')) return null;
        return Path.GetFullPath(path);
    }

    static void CollectTargets(string infName, string section, HashSet<string> files, HashSet<string> visited)
    {
        if (section == "" || infName == "" || Path.GetFileName(infName) != infName ||
            !infName.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) ||
            visited.Count >= 64 || !visited.Add(infName + "|" + section)) return;
        string path = Path.Combine(WindowsDirectory, "INF", infName);
        nint inf = SetupOpenInfFile(path, null, 2, out _);
        if (inf == -1) return;
        try
        {
            nint queue = SetupOpenFileQueue();
            if (queue == -1) return;
            try
            {
                var targets = new List<string>();
                string? directory = PackageDirectory(infName);
                if (SetupInstallFilesFromInfSection(inf, 0, queue, section, null, 0))
                    SetupScanFileQueue(queue, ScanNames, 0, (_, kind, param, _) =>
                    {
                        if (kind == NotifyPath && Marshal.PtrToStringUni(param) is string target) targets.Add(target);
                        return 0;
                    }, 0, out _);
                foreach (string target in targets)
                    if (InstalledPath(target, directory) is string full && File.Exists(full)) files.Add(full);
            }
            finally { SetupCloseFileQueue(queue); }

            // Wi-Fi drivers can reference a shared bus driver via Include/Needs.
            string[] Fields(string key)
            {
                var value = new StringBuilder(4096);
                return SetupGetLineText(0, inf, section, key, value, (uint)value.Capacity, out _)
                    ? value.ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
            }
            var required = Fields("Needs");
            if (required.Length != 0)
                foreach (string include in Fields("Include").Append(infName))
                    foreach (string need in required) CollectTargets(include, need, files, visited);
        }
        finally { SetupCloseInfFile(inf); }
    }

    static Dictionary<string, SignerInfo> ReadSigners(IEnumerable<string> paths)
    {
        var result = new Dictionary<string, SignerInfo>(StringComparer.OrdinalIgnoreCase);
        nint queue = SetupOpenFileQueue();
        if (queue == -1) return result;
        try
        {
            foreach (string path in paths)
            {
                string dir = Path.GetDirectoryName(path)!, name = Path.GetFileName(path);
                SetupQueueCopy(queue, dir, null, name, null, null, dir, name, 0);
            }
            SetupScanFileQueue(queue, ScanSigners | UseOemCatalogs, 0, (_, kind, param, _) =>
            {
                if (kind == NotifySigner)
                {
                    var info = Marshal.PtrToStructure<SignerInfo>(param);
                    if (info.Error == 0 && info.Target != null) result[info.Target] = info;
                }
                return 0;
            }, 0, out _);
        }
        finally { SetupCloseFileQueue(queue); }
        return result;
    }

    internal static List<DeviceRow> DriverFiles(string image, string inf, string section)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<DeviceRow>();
        var service = InstalledPath(image);
        if (service != null && File.Exists(service)) paths.Add(service);
        CollectTargets(inf, section, paths, new(StringComparer.OrdinalIgnoreCase));
        if (paths.Count == 0) return rows;

        var signatures = ReadSigners(paths);
        int index = 0;
        foreach (var path in paths.OrderByDescending(f => f.Equals(service, StringComparison.OrdinalIgnoreCase)).ThenBy(f => f))
        {
            void Field(string label, string? value) =>
                rows.Add(new(label, string.IsNullOrWhiteSpace(value) ? "Not reported" : value.Trim(), DriverFile: path));
            Field(paths.Count > 1 ? $"Driver file {++index} of {paths.Count}" : "Driver file", path);
            FileVersionInfo? version = null;
            try { version = FileVersionInfo.GetVersionInfo(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            { Field("File details", e.Message); }
            Field("Provider", version?.CompanyName);
            Field("File version", version?.FileVersion);
            Field("Copyright", version?.LegalCopyright);
            signatures.TryGetValue(path, out var info);
            Field("Digital signer", info.Signer);
            var catalog = Path.GetFileName(info.Catalog);
            bool inbox = info.Signer == "Microsoft Windows" && catalog?.StartsWith("microsoft-windows-", StringComparison.OrdinalIgnoreCase) == true;
            Field("Catalog file", inbox ? "Microsoft Windows supplied" : catalog);
            if (!string.IsNullOrEmpty(info.Catalog)) Field("Catalog path", info.Catalog);
        }
        return rows;
    }
}
