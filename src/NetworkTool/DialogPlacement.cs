using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTool;

// Win32 property sheets choose their own position even when given an owner.
// Observe only this process or the specific Device Manager host we launched.
// Listening for SHOW (never MOVE) leaves the user free to reposition a dialog.
sealed class DialogPlacement : IDisposable
{
    const uint ObjectShow = 0x8002, Root = 2;
    const uint NoSize = 1, NoZOrder = 4, NoActivate = 0x10, AsyncPosition = 0x4000;
    readonly nint owner;
    readonly uint pid;
    readonly WinEvent callback;
    nint hook;

    public DialogPlacement(nint owner, Process? host = null)
    {
        this.owner = owner;
        pid = (uint)(host?.Id ?? Environment.ProcessId);
        callback = OnShow;
        hook = SetWinEventHook(ObjectShow, ObjectShow, 0, callback, pid, 0, 0);
        // A fast external host could have created its window before registration.
        if (host != null && !host.HasExited && host.MainWindowHandle != 0)
            Place(host.MainWindowHandle);
    }

    void OnShow(nint handle, uint kind, nint window, int id, int child, uint thread, uint time)
    {
        if (handle == hook && id == 0 && child == 0 && window != 0) Place(window);
    }

    void Place(nint window)
    {
        if (window == owner || GetAncestor(window, Root) != window || !IsWindowVisible(window)) return;
        GetWindowThreadProcessId(window, out uint process);
        if (process != pid) return;
        var name = new StringBuilder(32);
        if (GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "#32770") return;
        Center(window, owner);
    }

    internal static Point Position(Rectangle parent, Size size, Rectangle work)
    {
        int x = parent.Left + (parent.Width - size.Width) / 2;
        int y = parent.Top + (parent.Height - size.Height) / 2;
        return new(Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - size.Width)),
            Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - size.Height)));
    }

    internal static void Center(nint window, nint owner)
    {
        if (owner == 0 || !IsWindowVisible(owner) || IsIconic(owner) ||
            !GetWindowRect(owner, out var parent) || !GetWindowRect(window, out var rect)) return;
        var point = Position(parent.Bounds, rect.Bounds.Size, Screen.FromHandle(owner).WorkingArea);
        if (point != rect.Bounds.Location)
            SetWindowPos(window, 0, point.X, point.Y, 0, 0, NoSize | NoZOrder | NoActivate | AsyncPosition);
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWinEvent(hook);
        hook = 0;
        GC.KeepAlive(callback);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Bounds => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    delegate void WinEvent(nint hook, uint kind, nint window, int id, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint window, uint flag);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
