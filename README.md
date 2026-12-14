# Network Tool

A native Windows desktop app for exploring network adapters, saved network profiles, and the connections between them. If Windows shows two networks with nearly identical names, select each one to compare gateway MAC addresses, DNS suffixes, profile IDs, and connection history.

**[Download NetworkTool.exe for Windows x64](https://github.com/jchamlin/NetworkTool/releases/latest/download/NetworkTool.exe)** · [All releases and checksums](https://github.com/jchamlin/NetworkTool/releases) · [Discussions](https://github.com/jchamlin/NetworkTool/discussions)

[Changelog](CHANGELOG.md) · [Code signing policy](CODE_SIGNING.md) · [Privacy policy](PRIVACY.md) · [MIT license](LICENSE)

![Network Tool showing three connections and their three adapters for a sample profile](docs/sample-view.png)

*The screenshot uses fictional records.*

## Run the app

1. On **Windows 11 x64**, install the **[.NET 10 Desktop Runtime for Windows x64](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe)**. The [Microsoft download page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) also lists the installers. Choose **.NET Desktop Runtime** for Windows Forms support. You can skip this step if you already have `Microsoft.WindowsDesktop.App 10.0.x` for x64.
2. [Download NetworkTool.exe](https://github.com/jchamlin/NetworkTool/releases/latest/download/NetworkTool.exe) and run it. There is no app installer. The executable is framework-dependent and unsigned. To check the download, compare the result of `Get-FileHash .\NetworkTool.exe -Algorithm SHA256` with the SHA-256 file on the same release.
3. Approve the Windows administrator prompt to read protected network records and manage devices. Opening the app and refreshing the inventory leave network settings unchanged.

Network Tool uses Windows Network List Manager, IP Helper, the registry, the Windows event log, Windows device information, and local Windows management providers. Startup and refresh read these directly. Changing an adapter name or its enabled state can still use the PowerShell NetAdapter module. Device commands use Windows PnPUtil and Device Manager. The app runs locally and needs no online account.

The main window opens when the first inventory is ready. On close, Network Tool saves the window position, size, maximized state, pane dividers, expanded folders, first visible tree row, and selection for the current Windows account. Network Adapters, Network Connections and Network Profiles remember their own tabs across selections and restarts. Device filters are also saved. If an item disappears, the app selects its folder. To reset the layout, close the app and delete `%LOCALAPPDATA%\NetworkTool\layout.json`.

## Explore the inventory

See the [changelog](CHANGELOG.md) for features in each release.

- **Network Adapters** lists Plug and Play devices, including virtual adapters and WAN miniports. Open **Devices** or right-click the folder to show hidden and non-present devices independently. A down arrow identifies disabled hardware.
- **Network Connections** lists Windows interfaces and saved VPN connections. The same adapter can be present and working while its connection is disconnected.
- **Network Profiles** lists the networks Windows remembers, including disconnected profiles. These records carry the Public or Private category.

The lower pane shows both other categories together. Click any row to follow the relationship. For example, selecting an Ethernet controller shows its connection and profiles associated with that connection. Selecting a profile shows each connection and the adapters behind it. Use Alt+Left to return.

### Adapter details

**Overview** shows the device status, location, manufacturer and instance ID. **Advanced** compares configured values with driver defaults and lists available choices. **Driver** lists the installed files separately from the driver package. Each file shows its path, provider, version, copyright, digital signer and catalog information when available. Filter by filename or version to keep the matching file’s details together. **Details** shows Plug and Play properties. **History** combines up to 100 recent Plug and Play configuration events with the network history of linked connections. Choose **Kernel-PnP** or **NetworkProfile** to see just one source. **Resources** shows hardware assignments, and **Power Management** shows available power and wake settings. Windows and driver support determine which values appear.

Network Tool preloads these pages in the background and gives the selected adapter priority. Filter by property or value, or use F5 to read the inventory again. Opening a tab reuses the in-memory results.

Right-click an adapter to enable, disable or uninstall the device, scan for hardware changes, or open its Windows Properties. **Update driver** opens Properties. On the **Driver** tab, use **Update Driver** or **Roll Back Driver** when Windows offers it.

### Connection and profile details

| View | What to look for |
| --- | --- |
| Overview | Connection state, visibility, names, dates, addresses, manufacturer, driver information, and stable IDs |
| Connection | Active connections only. Shows IP and DNS assignment, receive and transmit speeds, addresses, gateways, DNS configuration, hardware details, MTU, the current DHCP lease, DHCPv6 identifiers and NetBIOS status. |
| Registry | Profile signatures, device and driver records, IP and DHCP configuration, DNS, and related local sources. Choose a source from the list and click its path to copy it. |
| History | Events appear newest first, with separate columns for local time, event ID, source and evidence. Filter by text or event ID. Hover or press Ctrl+C on a selected row for the full timestamp, record number and matching details. |
| Local Policy | Matching entries in the local computer's machine `Registry.pol` file |
| Group Policy | Matching values confirmed by Windows Resultant Set of Policy for a non-local Group Policy Object |

For active Wi-Fi connections, **Connection** also shows the SSID, protocol, security type, cipher, band, channel, frequency, signal quality, signal strength (RSSI) and access point MAC address (BSSID) when Windows provides them. Windows location permissions can limit access to network identifiers. The bars on the connected Wi-Fi icon reflect the latest signal reading. Link speeds are negotiated radio rates and can vary between readings.

Press **F5** to refresh connection details. DNS encryption labels describe the resolver configuration Windows reports. They do not measure individual DNS queries. While a connection is disconnected, **Connection** is disabled and the app shows Overview if needed. Your preferred tab is restored on the next active connection.

Select **Network** at the top of the tree to inspect machine-wide settings. **Registry** includes policy values whose origin Windows could not verify. The app shows **Local Policy** and **Group Policy** only when it finds matching entries. A missing tab can also mean the source was unavailable. Check **Network → Registry** for read errors.

The policy views cover Network List Manager, Network Connections, DNS Client, Windows Connection Manager, device installation restrictions and high-level firewall settings. Use Windows Group Policy Results for a complete policy report.

### Interpreting the evidence

- **Device ID** and **Interface ID** identify a direct match. **Via** identifies a path through a connection. Dates on these rows refer to the connection history. They do not establish that the same physical device was attached on that date.
- **L2TP capable**, **PPTP capable** and similar entries indicate a compatible miniport. They carry no usage timestamp. Automatic VPNs can list several candidates.
- **Now** means Windows reports a live pair. **Last seen** is the most recent retained category assignment or observed connection for that pair. It does not measure traffic.
- **Both IDs** means one Windows record identifies both the adapter and the profile, normally a successful category assignment (20002). **Inferred** means an identified interface (4002) immediately preceded a connected profile (10000) on the same process and thread within 100 ms. Only a matching category record may intervene. A disconnect (10001) can inherit the adapter from an unambiguous earlier connection. **Profile only** events stay on the profile without adding an adapter link.
- **Created** and **Last connected** show the local clock times recorded by Windows for the entire profile. Windows stores these values without a time zone. Windows can retain profiles longer than event logs, so older associations may be missing.
- **Hidden** can reflect a driver flag or Windows adapter metadata. The app distinguishes this from a disconnected profile omitted by a connected-only view. When Windows gives no reason, the app reports that limitation.
- **VPN connections** appear under Network Connections, even while disconnected. Network Tool matches them to saved profiles by interface ID using live connections and retained Windows events. If a profile has one known VPN connection and the names differ, the tree shows both names. The Overview lists all known VPN connections for a shared profile.
- Wi-Fi profiles and Windows network profiles have separate identities. Possible SSID matches are labeled and never create history entries. A saved non-broadcast preference does not establish what an access point is broadcasting now.

## Controls

| Shortcut | Action |
| --- | --- |
| Ctrl+F | Find a name, address, MAC address, or identifier |
| F2 | Rename the selected connection or profile in place. Enter saves and Esc cancels. |
| Enter | Edit the selected item. For a VPN connection, open Windows Properties. |
| Alt+Enter | Open Windows Properties for the selected adapter or connection |
| Delete | Review and confirm removal. The default is **No**. |
| F5 | Reread the registry, active connections, policies, and retained history |
| Alt+Left / Alt+Right | Navigate back or forward |
| Ctrl+C | Copy the selected detail value |

Right-click a connection for its Windows commands. Double-click it to run the default action shown in bold. **Status** and **Diagnose** use the Windows dialogs and workflows. The menu also includes commands such as Connect / Disconnect, Create Shortcut, and View Bluetooth Network Devices when Windows offers them. Bridge Connections is omitted because the tree supports one selection at a time.

Select a Windows VPN under **Network Connections** to review its server, tunnel and sign-in type, saved username when available, authentication, encryption, redial options, IP addressing, routing, DNS and sharing in **Overview**. The list varies by protocol and by what Windows reports. Passwords and pre-shared keys remain hidden.

Use **Connect** or **Disconnect** on the toolbar or right-click menu, or double-click the VPN. Network Tool targets that entry directly. Windows handles authentication and may show progress or request sign-in. Wi-Fi still opens the Windows network picker.

Under **Network Connections**, VPN **Edit** and **Properties** both open the native VPN properties. F2 renames the connection. Windows also handles the default connection, copying and deleting a VPN. Under **Network Profiles**, changes apply to the saved network profile. Double-click a detail value to copy it. After changing settings in Windows Properties, press F5 to refresh.

## Editing, deletion, and recovery

Select a physical network connection to see its administrative state and connection state. Use **Enable** or **Disable** on the toolbar or right-click menu. Disabling an adapter interrupts its connections and requires confirmation. Network Tool listens for Ethernet link changes, IP address changes, Wi-Fi events and Windows VPN connections and disconnections. While a newly enabled adapter negotiates a link, **Disable** is available and **Connection** stays unavailable until the link is up. Press **F5** to refresh signal readings or if Windows misses a notification.

Network Tool prepares connection commands in the background at startup, on refresh and when Windows reports connection changes. Selecting a connection or right-clicking it uses the same commands as the toolbar. Network Tool uses a separate copy of itself to open the Wi-Fi picker or get an updated menu if Windows reports commands for an earlier connection state. This helper uses the same permissions as the main window and never requests elevation. If it stalls during startup, Network Tool stops the helper after five seconds.

Network Tool uses Network Connections icons when Windows provides them. A dimmed icon means disabled. An enabled adapter can be disconnected, for example when its cable is unplugged. Saved profiles and VPN entries have no adapter switch here.

Renaming a network profile changes its local Windows name. To align a saved profile name with a VPN connection, select the profile under **Network Profiles**, press F2 and enter the connection name shown in Overview. The Wi-Fi SSID, credentials, and adapter alias are separate. Windows may recalculate a profile name later. The profile editor also supports descriptions and the Public or Private category where Windows permits it. Changing the category changes the applicable firewall rules.

**Disabling or removing the adapter carrying your remote session can disconnect you.** Make sure you have another way to reach the computer.

- **Delete a network** backs up the selected profile and its matching signatures under `%LOCALAPPDATA%\Network Tool\Backups` before requesting their removal in a registry transaction. Wi-Fi credentials and VPN connections remain. Windows may recreate a profile, particularly while connected. To restore a backup, check for a replacement profile first, review the exported keys, and import the appropriate profile and signature files as administrator. Restart Windows if needed.
- **Delete a connection** uses the Windows command when available. Deleting a VPN removes the connection without creating a Network Tool backup. A disabled Delete command leaves the device installed.
- **Uninstall device** is a separate right-click command that asks PnPUtil to uninstall the selected device instance. Windows retains the driver package, but custom settings may be lost. Reconnect the device or choose **Devices → Scan for hardware changes**, then check its settings. Profile backups do not cover adapter removal.
- Windows may restrict managed or absent devices. Commands that require an unavailable alias or device instance are disabled. Review the refreshed state after an error, as separate edits can succeed independently.

## Remove the app

Close Network Tool and delete the downloaded executable and `%LOCALAPPDATA%\NetworkTool\layout.json`. If you no longer need the profile backups, remove `%LOCALAPPDATA%\Network Tool\Backups` from the account that ran the app. Removing the executable leaves your Windows network changes in place. The .NET Desktop Runtime may be shared by other apps.

## Build from source

Use Windows 11 x64, Git, and Windows PowerShell 5.1 or PowerShell 7. The project targets `net10.0-windows` and `win-x64`. It uses the Windows Forms libraries supplied by the **[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** and has no third-party package dependencies. Install the x64 Desktop Runtime described above to run the published app or the UI tests.

```powershell
git clone https://github.com/jchamlin/NetworkTool.git
cd NetworkTool
.\build.ps1 -Test
```

The script builds [NetworkTool.sln](NetworkTool.sln), runs the optional tests, and publishes a single executable to `artifacts\publish\NetworkTool.exe`. Close a running copy in the publish folder before rebuilding.

- Omit `-Test` for a build without the interactive UI tests. GitHub Actions uses this option on Windows runners.
- The script uses an installed .NET 10 SDK when available. Otherwise, it downloads the Microsoft .NET 10.0.405 x64 SDK, verifies its pinned SHA-512 hash, and unpacks it under `.tools` inside the checkout. For an offline build without an installed SDK, pass `-SdkArchive` and the path to the matching Microsoft Windows x64 SDK ZIP.
- The [test project](tests/NetworkTool.Tests) opens a temporary window and exercises navigation, renaming, refresh, and both deletion responses using fictional data. Run it in an interactive Windows session.
- Run the test executable with `--inspect-vpn-settings` to check the saved Windows VPN settings without making a connection. It redacts the username and server address.
- Run the test executable with `--menus` to list local Windows connection commands and their availability without invoking them.
- To time repeated menu openings and switching away, run the test executable with `--inspect-adapters --time-selection "Ethernet"` using a listed adapter name on a PC with at least two connections. Add `--stale` to simulate an outdated menu in memory. Neither option modifies an adapter.
- For an optional **read-only** inventory check, run the following in an administrator PowerShell window after building. The output contains local device and network identifiers.

```powershell
.\tests\NetworkTool.Tests\bin\Release\net10.0-windows\win-x64\NetworkTool.Tests.exe --inspect
```

## Feedback

[Report a bug](https://github.com/jchamlin/NetworkTool/issues/new/choose) with the app version, Windows build, and reproduction steps. [Start a discussion](https://github.com/jchamlin/NetworkTool/discussions) for questions or ideas. Remove computer names, SSIDs, addresses, and device identifiers from screenshots or logs before posting. Keep registry exports and backups private.

## License

Copyright © 2026 Technology Partners LLC. Network Tool is available under the [MIT license](LICENSE). Include the license and copyright notice when redistributing the app or its source.
