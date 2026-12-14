using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTool;

record ConnectionAction(string Verb, string Title, bool Enabled = true, bool IsDefault = false, bool Divider = false);

interface IConnectionCommands
{
    Task InvokeAsync(Item item, nint owner, string verb, string? newName = null);
    Task SetVpnConnectionAsync(Item item, nint owner, bool connect);
}

sealed partial class WindowsStore : IConnectionCommands
{
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        void ParseDisplayName();
        void EnumObjects();
        void BindToObject();
        void BindToStorage();
        void CompareIDs();
        void CreateViewObject();
        void GetAttributesOf();
        void GetUIObjectOf(nint owner, uint count, ref nint child, ref Guid iid, nint reserved,
            [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint at, uint first, uint last, uint flags);
        void InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(nuint offset, uint flags, nint reserved,
            [MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer, uint length);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct InvokeInfo
    {
        public int Size, Mask;
        public nint Owner, Verb, Parameters, Directory;
        public int Show, HotKey;
        public nint Icon;
    }

    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHBindToParent(nint pidl, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellFolder parent, out nint child);
    [DllImport("user32.dll")] static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] static extern uint GetMenuItemID(nint menu, int index);
    [DllImport("user32.dll")] static extern uint GetMenuState(nint menu, uint index, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetMenuString(nint menu, uint index, StringBuilder text, int size, uint flags);

    static void WithMenu(object entry, nint owner, Action<IContextMenu, nint> use)
    {
        Marshal.ThrowExceptionForHR(SHGetIDListFromObject(entry, out var pidl));
        try
        {
            Guid folderId = typeof(IShellFolder).GUID, menuId = typeof(IContextMenu).GUID;
            SHBindToParent(pidl, ref folderId, out var folder, out var child);
            try
            {
                folder.GetUIObjectOf(owner, 1, ref child, ref menuId, 0, out var context);
                var menu = CreatePopupMenu();
                try
                {
                    if (menu == 0) throw new InvalidOperationException("Windows could not create the connection menu.");
                    const uint canRename = 0x10;
                    Marshal.ThrowExceptionForHR(context.QueryContextMenu(menu, 0, 1, 0x7fff, canRename));
                    use(context, menu);
                }
                finally { DestroyMenu(menu); Marshal.ReleaseComObject(context); }
            }
            finally { Marshal.ReleaseComObject(folder); }
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    // IDs belong to one menu instance. Retain only canonical verbs across calls.
    static IEnumerable<(ConnectionAction Action, uint Offset)> Commands(IContextMenu context, nint menu)
    {
        const uint byPosition = 0x400, separator = 0x800, disabled = 3, defaultItem = 0x1000, verbW = 4;
        bool divider = false;
        int count = GetMenuItemCount(menu);
        for (int i = 0; i < count; i++)
        {
            uint flags = GetMenuState(menu, (uint)i, byPosition);
            if ((flags & separator) != 0) { divider = true; continue; }
            uint id = GetMenuItemID(menu, i);
            if (id is 0 or uint.MaxValue) continue;
            var verb = new StringBuilder(256);
            if (context.GetCommandString(id - 1, verbW, 0, verb, 256) < 0) continue;
            string key = verb.ToString().ToLowerInvariant();
            if (key is "" or "createbridge") continue;
            var title = new StringBuilder(256);
            if (GetMenuString(menu, (uint)i, title, 256, byPosition) == 0) continue;
            yield return (new(key, title.ToString(), (flags & disabled) == 0, (flags & defaultItem) != 0, divider), id - 1);
            divider = false;
        }
    }

    static void WithConnection(Item item, Action<object> action)
    {
        if (!item.IsConnection || item.ShellListed != true) throw new InvalidOperationException("Select a listed network connection.");
        WithConnections(entries =>
        {
            var matches = entries.Where(e => e.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 0) throw new InvalidOperationException("This connection has changed. Press F5 to refresh.");
            if (matches.Length > 1) throw new InvalidOperationException("Multiple connections have this name. Open Network Connections to select one.");
            action(matches[0].Entry);
        });
    }

    internal static ConnectionAction[] NativeActions(Item item, nint owner)
    {
        ConnectionAction[] actions = [];
        WithConnection(item, entry => WithMenu(entry, owner, (context, menu) =>
            actions = Commands(context, menu).Select(c => c.Action).ToArray()));
        return actions;
    }

    static void InvokeNative(Item item, nint owner, string verb, string? newName, Action? beforeInvoke = null)
    {
        if (!item.IsConnection) throw new InvalidOperationException("Select a network connection.");
        if (item.Vpn)
        {
            // RAS phonebook entries do not have the PnP registry key checked by Check().
            var snapshot = new Inventory();
            ReadVpnConnections(snapshot, details: false);
            if (snapshot.Warnings.Count != 0 || !snapshot.Items.TryGetValue(item.Key, out var vpn) ||
                vpn.Name != item.Name || vpn.Role != item.Role ||
                snapshot.Items.Values.Count(v => v.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase)) != 1)
                throw new InvalidOperationException("Windows could not verify this VPN connection. Press F5 to refresh.");
        }
        else Check(item);

        WithConnection(item, entry => WithMenu(entry, owner, (context, menu) =>
        {
            var command = Commands(context, menu).SingleOrDefault(c => c.Action.Verb == verb);
            if (command.Action?.Enabled != true)
                throw new InvalidOperationException("This command is no longer available. Press F5 to refresh.");
            if (verb == "rename")
            {
                // Explorer normally supplies the inline name editor. Use the
                // shell item's setter with the name from our own tree editor.
                if (!item.Vpn || string.IsNullOrWhiteSpace(newName)) throw new InvalidOperationException("Enter a VPN connection name.");
                ((dynamic)entry).Name = newName;
                return;
            }
            const int noAsync = 0x100; // CMIC_MASK_NOASYNC
            var info = new InvokeInfo { Size = Marshal.SizeOf<InvokeInfo>(), Owner = owner, Mask = beforeInvoke != null ? noAsync : 0,
                Verb = (nint)command.Offset, Show = 1 };
            beforeInvoke?.Invoke();
            context.InvokeCommand(ref info);
        }));
    }
}
