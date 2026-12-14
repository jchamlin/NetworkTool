using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NetworkTool;

// Interface changes include link loss and device enable/disable even when
// another adapter keeps Internet access up. Address events also catch DHCP.
internal sealed class ConnectionWatch : IDisposable
{
    delegate void InterfaceCallback(nint context, nint row, int notification);

    [DllImport("iphlpapi.dll")]
    static extern uint NotifyIpInterfaceChange(ushort family, InterfaceCallback callback,
        nint context, byte initialNotification, out nint handle);
    [DllImport("iphlpapi.dll")]
    static extern uint CancelMibChangeNotify2(nint handle);
    [DllImport("rasapi32.dll")]
    static extern uint RasConnectionNotificationW(nint connection, SafeWaitHandle signal, uint flags);

    readonly InterfaceCallback callback;
    readonly NetworkAddressChangedEventHandler addressChanged;
    readonly WifiDetails.Watch? wireless;
    readonly AutoResetEvent ras = new(false);
    readonly RegisteredWaitHandle? rasWait;
    nint interfaces;

    internal bool InterfacesActive => interfaces != 0;
    internal bool VpnActive => rasWait != null;
    internal bool WifiActive => wireless?.Active == true;

    public ConnectionWatch(Action changed)
    {
        // Callbacks only enqueue work. Cancelling notifications on the UI
        // thread must never wait on a callback blocked on that same thread.
        callback = (_, _, _) => changed();
        addressChanged = (_, _) => changed();
        NetworkChange.NetworkAddressChanged += addressChanged;
        if (NotifyIpInterfaceChange(0, callback, 0, 0, out interfaces) != 0) interfaces = 0;
        try { wireless = new WifiDetails.Watch(changed); }
        catch (DllNotFoundException) { } // Optional WLAN components.
        try
        {
            const uint connected = 1, disconnected = 2;
            if (RasConnectionNotificationW(-1, ras.SafeWaitHandle, connected | disconnected) == 0)
                rasWait = ThreadPool.RegisterWaitForSingleObject(ras, (_, _) => changed(), null, Timeout.Infinite, false);
        }
        catch (DllNotFoundException) { } // Optional Remote Access components.
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= addressChanged;
        wireless?.Dispose();
        rasWait?.Unregister(null);
        ras.Dispose();
        if (interfaces != 0)
        {
            CancelMibChangeNotify2(interfaces);
            interfaces = 0;
            GC.KeepAlive(callback);
        }
    }
}
