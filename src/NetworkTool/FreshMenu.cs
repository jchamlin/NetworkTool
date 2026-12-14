using System.Diagnostics;
using System.Text.Json;

namespace NetworkTool;

sealed partial class WindowsStore
{
    // Network Connections can keep returning an old menu for the lifetime
    // of the process, even with new folder and menu objects. Never synthesize
    // a native command ID or enable a verb Windows has disabled.
    internal static bool MenuOutOfDate(Item item, ConnectionAction[] actions)
    {
        if (!item.Vpn && item.AdminKnown &&
            actions.Any(a => a.Verb == (item.Disabled ? "disable" : "enable"))) return true;
        return (item.Vpn || item.AdminKnown) &&
            actions.Any(a => a.Verb == "status" && a.Enabled != item.Connected);
    }

    // Windows may keep returning the old verbs across several DHCP notifications.
    // Only reuse a verified correction while both identity and link state match.
    readonly record struct MenuState(Key Key, string Name, string Device, string Role, bool Vpn, bool Disabled, bool Connected);
    Dictionary<MenuState, ConnectionAction[]> corrections = new();

    internal void RefreshStaleMenus(Inventory data)
    {
        var next = new Dictionary<MenuState, ConnectionAction[]>();
        foreach (var item in data.Sorted(Kind.Connection))
        {
            item.UsesFreshMenu = item.HasProperties && MenuOutOfDate(item, item.Menu);
            if (!item.UsesFreshMenu) continue;
            var state = new MenuState(item.Key, item.Name, item.Device, item.Role, item.Vpn, item.Disabled, item.Connected);
            try
            {
                item.Menu = corrections.GetValueOrDefault(state) ?? FreshMenu(item, null);
                if (!MenuOutOfDate(item, item.Menu) && item.Menu.Length != 0)
                    next[state] = item.Menu;
                else
                    item.Menu = []; // A transition is still in progress. Never offer the opposite action.
            }
            catch (Exception error)
            {
                item.Menu = [];
                data.Warnings.Add($"{item.Name} menu: {error.Message}");
            }
        }
        corrections = next;
        foreach (var x in data.Items.Values.Where(i => i.Vpn)) PrepareVpnMenu(x);
    }

    static bool Interactive(string verb) => verb is "status" or "connect" or "disconnect" or "showwirelessdialog" or "repair";

    public Task InvokeAsync(Item item, nint owner, string verb, string? newName = null)
    {
        // Use the inventory's decision, not a second shell enumeration on the
        // UI thread. The worker revalidates identity and the verb before use.
        if (verb == "showwirelessdialog" || (Interactive(verb) && item.UsesFreshMenu))
            return Task.Run(() => FreshMenu(item, verb, owner));

        InvokeNative(item, owner, verb, newName);
        return Task.CompletedTask;
    }

    record MenuRequest(Guid Id, string Name, string Device, bool Vpn, string Scope, string? Verb, long Owner);
    record MenuResult(ConnectionAction[] Actions, string? Error = null);
    internal const string MenuMode = "--connection-menu";

    static ConnectionAction[] FreshMenu(Item item, string? verb, nint owner = 0)
    {
        // Use the same executable and token. Pass identity over pipes, never
        // on a shell command line. The child checks the device before invoking.
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        start.ArgumentList.Add(MenuMode);
        using var child = Process.Start(start) ?? throw new IOException("Could not open Network Connections.");
        using (var input = child.StandardInput.BaseStream)
            JsonSerializer.Serialize(input, new MenuRequest(item.Key.Id, item.Name, item.Device, item.Vpn, item.Role, verb, owner));
        string? line = ReadMenuReply(child, TimeSpan.FromSeconds(5));
        if (verb != null && line == Ready)
        {
            // A native modal Status or Diagnose window can legitimately stay
            // open until closed. Only the Wi-Fi flyout is a launch-only verb.
            line = verb == "showwirelessdialog"
                ? ReadMenuReply(child, TimeSpan.FromSeconds(15))
                : child.StandardOutput.ReadLine();
        }
        var result = line == null ? null : JsonSerializer.Deserialize<MenuResult>(line);
        if (result == null || result.Error != null)
            throw new InvalidOperationException(result?.Error ?? "Windows could not refresh the connection menu.");
        return result.Actions;
    }

    const string Ready = "invoking";
    internal static string? ReadMenuReply(Process child, TimeSpan timeout)
    {
        var read = child.StandardOutput.ReadLineAsync();
        try { return read.WaitAsync(timeout).GetAwaiter().GetResult(); }
        catch (TimeoutException)
        {
            // This is our own single-use helper. Never leave it spinning, and
            // never terminate another process (including any shell it started).
            try { child.Kill(); }
            catch (InvalidOperationException) { } // Exited as the timeout fired.
            throw new TimeoutException("Windows did not respond to the connection command. Please try again.");
        }
    }

    internal static void RunMenuRequest(bool allowCommands)
    {
        using var output = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        MenuResult result;
        bool interactive = false;
        DialogPlacement? placement = null;
        try
        {
            var request = JsonSerializer.Deserialize<MenuRequest>(Console.OpenStandardInput())
                ?? throw new InvalidDataException();
            var item = new Item(new(Kind.Connection, request.Id), request.Name)
            {
                ShellListed = true, Device = request.Device, Vpn = request.Vpn, Role = request.Scope
            };
            if (request.Verb == null) result = new(NativeActions(item, 0));
            else
            {
                if (!allowCommands || !Interactive(request.Verb))
                    throw new InvalidDataException();
                if (request.Owner != 0) placement = new((nint)request.Owner);
                InvokeNative(item, 0, request.Verb, null, () => output.WriteLine(Ready));
                interactive = true;
                result = new([]);
            }
        }
        catch (Exception e) { result = new([], e.Message); }
        using var dialogs = placement;
        output.WriteLine(JsonSerializer.Serialize(result));
        // Some shell extensions create their own modeless window asynchronously.
        // Give it a message loop until the user closes it.
        if (interactive)
        {
            using var process = Process.GetCurrentProcess();
            using var timer = new System.Windows.Forms.Timer { Interval = 750 };
            timer.Tick += (_, _) =>
            {
                process.Refresh();
                if (process.MainWindowHandle == 0) Application.ExitThread();
            };
            timer.Start();
            Application.Run();
        }
    }
}
