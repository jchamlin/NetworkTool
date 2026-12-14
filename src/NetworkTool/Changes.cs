using System.Diagnostics;
using System.Text;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace NetworkTool;

sealed partial class WindowsStore
{
    // No user-supplied text is interpolated into PowerShell or a command line.
    static string Run(string name, string[] args, Dictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, name))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        if (env != null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
        using var proc = Process.Start(psi) ?? throw new IOException("Unable to start " + name);
        var stdout = proc.StandardOutput.ReadToEndAsync(); var stderr = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        string output = (stdout.Result + " " + stderr.Result).Trim();
        if (proc.ExitCode != 0 && !(name == "pnputil.exe" && proc.ExitCode == 3010))
            throw new InvalidOperationException(output == "" ? name + " failed (" + proc.ExitCode + ")." : output);
        return output;
    }
    static void Check(Item item)
    {
        if (item.IsDevice) throw new ArgumentException("Use a device command for network adapters.");
        var id = item.Key.GuidText;
        using var k = Open(item.IsConnection ? Connections + @"\" + id + @"\Connection" : Profiles + @"\" + id);
        if (k == null || Value(k, item.IsConnection ? "Name" : "ProfileName") != item.Name ||
           (item.IsConnection && !Value(k, "PnpInstanceID").Equals(item.Device, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The selected record has changed. Refresh and try again.");
    }
    public void Update(Item old, Change change)
    {
        if (old.Vpn) throw new InvalidOperationException("Use Windows VPN Properties.");
        Check(old);
        if (old.IsConnection)
        {
            if (change.Disabled != old.Disabled && !old.CanToggle)
                throw new InvalidOperationException("Windows cannot change the state of this adapter. Refresh and try again.");
            const string script = @"$ErrorActionPreference='Stop'
function FindAdapter {
  $list=@(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq [guid]$env:NT_ID })
  if($list.Count -ne 1){ throw 'Windows cannot manage this adapter right now. Reconnect the device and try again.' }
  return $list[0]
}
$a=FindAdapter
if ($env:NT_STATE -and $a.PnPDeviceID -ne $env:NT_DEVICE) { throw 'The device changed. Refresh first.' }
if ($a.Name -cne $env:NT_BEFORE) { throw 'The adapter name has changed. Refresh first.' }
if ($env:NT_NAME -cne $env:NT_BEFORE) { $a | Rename-NetAdapter -NewName $env:NT_NAME -Confirm:$false }
if ($env:NT_STATE -eq 'disable') { FindAdapter | Disable-NetAdapter -Confirm:$false }
if ($env:NT_STATE -eq 'enable') { FindAdapter | Enable-NetAdapter -Confirm:$false }";
            Run(@"WindowsPowerShell\v1.0\powershell.exe", ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script))],
                new() { { "NT_ID", old.Key.GuidText }, { "NT_DEVICE", old.Device }, { "NT_NAME", change.Name }, { "NT_BEFORE", old.Name }, { "NT_STATE", change.Disabled == old.Disabled ? "" : change.Disabled ? "disable" : "enable" } });
            return;
        }
        UpdateProfile(old, change, id => Manager().GetNetwork(id));
    }

    internal static void UpdateProfile(Item old, Change change, Func<Guid, INet> getNetwork)
    {
        var n = getNetwork(old.Key.Id);
        if (n.GetNetworkId() != old.Key.Id || n.GetName() != old.Name)
            throw new InvalidOperationException("Windows reports a different profile. Press F5 and check policy settings.");
        if (old.Category != change.Category && (old.Category is not (0 or 1) || change.Category is not (0 or 1))) throw new InvalidOperationException("Windows manages this category.");
        if (change.Name != old.Name) n.SetName(change.Name);
        if (change.Description != old.Description) n.SetDescription(change.Description);
        if (change.Category == old.Category) return;

        // SetCategory can save a disconnected profile and still return a
        // missing-connection HRESULT. Never retry the write or trust a cached object.
        const int ConnectionUnavailable = unchecked((int)0x800708CA);
        bool SavedWhileDisconnected()
        {
            var saved = getNetwork(old.Key.Id);
            return saved.GetNetworkId() == old.Key.Id && !saved.Connected() &&
                   saved.GetCategory() == change.Category && saved.GetName() == change.Name;
        }
        try { n.SetCategory(change.Category); }
        catch (Exception e) when (e.HResult == ConnectionUnavailable && !old.Online && SavedWhileDisconnected())
        {
            // Reload still verifies the complete edit against the registry.
        }
    }
    [DllImport("KtmW32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateTransaction(IntPtr attributes, IntPtr id, uint options, uint level, uint flags, uint timeout, string description);
    [DllImport("KtmW32.dll", SetLastError = true)]
    static extern bool CommitTransaction(SafeFileHandle transaction);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    static extern int RegDeleteKeyTransacted(IntPtr root, string path, uint flags, uint reserved, SafeFileHandle transaction, IntPtr extended);
    internal static List<string> DeletePaths(Item item)
    {
        if (item.Key.Kind != Kind.Network) throw new ArgumentException("Expected a network profile.");
        return item.Signatures.Select(s => s.Path).Append(Profiles + @"\" + item.Key.GuidText).ToList();
    }
    public string Delete(Item item)
    {
        if (item.Vpn) throw new InvalidOperationException("Use the Windows VPN delete command.");
        Check(item);
        if (item.IsConnection)
        {
            if (!item.CanDelete || item.Device.StartsWith('/') || item.Device.Contains('*') || !item.Device.Contains('\\'))
                throw new InvalidOperationException("No unique Plug and Play instance was found.");
            return Run("pnputil.exe", ["/remove-device", item.Device]);
        }
        var paths = DeletePaths(item);
        void Verify()
        {
            Check(item);
            var actual = SignaturePaths().Where(p => { using var k = Open(p); return Guid.TryParse(Value(k, "ProfileGuid"), out var g) && g == item.Key.Id; });
            if (!actual.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(paths.SkipLast(1)))
                throw new InvalidOperationException("The network signatures have changed. Refresh before deleting.");
        }
        Verify();
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Network Tool", "Backups", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + item.Key.GuidText);
        Directory.CreateDirectory(folder);
        for (int i = 0; i < paths.Count; i++)
        {
            string file = Path.Combine(folder, i == paths.Count - 1 ? "Profile.reg" : $"Signature-{i + 1}.reg");
            Run("reg.exe", ["export", @"HKLM\" + paths[i], file]);
            if (new FileInfo(file).Length < 32) throw new IOException("Unable to verify backup.");
        }
        Verify();
        using var tx = CreateTransaction(IntPtr.Zero, IntPtr.Zero, 0, 0, 0, 0, "Network Tool profile removal");
        if (tx.IsInvalid) throw new Win32Exception();
        foreach (string path in paths)
        {
            int result = RegDeleteKeyTransacted(new IntPtr(unchecked((int)0x80000002)), path, 0x100, 0, tx, IntPtr.Zero);
            if (result != 0) throw new Win32Exception(result);
        }
        if (!CommitTransaction(tx)) throw new Win32Exception();
        return "Network profile removed. Backup saved to " + folder;
    }
}
