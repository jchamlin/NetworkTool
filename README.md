# Network Tool

A native Windows desktop app for exploring network adapters, saved network profiles, and the connections between them. If Windows shows two networks with nearly identical names, select each one to compare gateway MAC addresses, DNS suffixes, profile IDs, and connection history.

**[Download NetworkTool.exe for Windows x64](https://github.com/jchamlin/NetworkTool/releases/latest/download/NetworkTool.exe)** · [All releases and checksums](https://github.com/jchamlin/NetworkTool/releases) · [Discussions](https://github.com/jchamlin/NetworkTool/discussions)

[Code signing policy](CODE_SIGNING.md) · [Privacy policy](PRIVACY.md) · [MIT license](LICENSE)

![Network Tool showing one active adapter and two previously used adapters for a sample network](docs/sample-view.png)

*The screenshot uses fictional records.*

## Run the app

1. On **Windows 11 x64**, install the **[.NET 10 Desktop Runtime for Windows x64](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe)**. The [Microsoft download page](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) also lists the installers. Choose **.NET Desktop Runtime** for Windows Forms support. You can skip this step if you already have `Microsoft.WindowsDesktop.App 10.0.x` for x64.
2. [Download NetworkTool.exe](https://github.com/jchamlin/NetworkTool/releases/latest/download/NetworkTool.exe) and run it. There is no app installer. The executable is framework-dependent and unsigned. To check the download, compare the result of `Get-FileHash .\NetworkTool.exe -Algorithm SHA256` with the SHA-256 file on the same release.
3. Approve the Windows administrator prompt to read protected network records and manage devices. Opening the app and refreshing the inventory leave network settings unchanged.

Network Tool uses Windows Network List Manager, IP Helper, the registry, the Windows event log, and the built-in Windows PowerShell NetAdapter module. Device removal uses Windows PnPUtil. The app runs locally and needs no online account.

## Explore a connection

Expand **Networks** to select a saved profile. The lower pane lists adapters associated with it. Click an adapter to see the reverse view, including other profiles observed on that device. The app follows the Windows desktop color theme.

| View | What to look for |
| --- | --- |
| Overview | Connection state, visibility, names, dates, addresses, driver information, and stable IDs |
| Registry | Profile signatures, device and driver records, IP and DHCP configuration, DNS, and related local sources. Choose a source from the list and click its path to copy it. |
| Local Policy | Matching entries from the local computer's machine Registry.pol |
| Group Policy | Matching applied machine policy values. Windows can combine local and domain settings here. |

The policy views cover Network List Manager, Network Connections, DNS Client, Windows Connection Manager, and high-level firewall settings. Shared records are labeled. An empty result means the tool found no match in those sources. Use Windows Group Policy Results for a complete policy report.

### Interpreting the evidence

- **Now** means Windows reports a live adapter and network pair. A historical **Last used** date is the most recent retained NetworkProfile event 20002 with both IDs and a successful IP result. It records an observed association. It cannot establish when the last packet was sent or the exact time of disconnection.
- **Last connected** in the upper pane applies to the entire profile. Windows can retain profiles longer than event logs, so older associations may be missing.
- **Hidden** can reflect a driver flag or Windows adapter metadata. The app distinguishes this from a disconnected profile omitted by a connected-only view. When Windows gives no reason, the app reports that limitation.
- Wi-Fi profiles and Windows network profiles have separate identities. Possible SSID matches are labeled and never create history entries. A saved non-broadcast preference does not establish what an access point is broadcasting now.

## Controls

| Shortcut | Action |
| --- | --- |
| Ctrl+F | Find a name, address, MAC address, or identifier |
| F2 | Rename the selected tree item in place. Enter saves and Esc cancels. |
| Enter | Edit the selected adapter or network |
| Alt+Enter | Open Windows Properties for an adapter listed in Network Connections |
| Delete | Review and confirm removal. The default is **No**. |
| F5 | Reread the registry, active connections, policies, and retained history |
| Alt+Left / Alt+Right | Navigate back or forward |
| Ctrl+C | Copy the selected detail value |

Right-click a tree item for the available actions. Double-click a detail value to copy it. After changing settings in Windows Properties, press F5 to refresh.

## Editing, deletion, and recovery

Renaming a network profile changes its local Windows name. The Wi-Fi SSID, credentials, and adapter alias are separate. Windows may recalculate a profile name later. The profile editor also supports descriptions and the Public or Private category where Windows permits it. Changing the category changes the applicable firewall rules.

**Disabling or removing the adapter carrying your remote session can disconnect you.** Make sure you have another way to reach the computer.

- **Delete a network** backs up the selected profile and its matching signatures under `%LOCALAPPDATA%\Network Tool\Backups` before requesting their removal in a registry transaction. Wi-Fi credentials and VPN connections remain. Windows may recreate a profile, particularly while connected. To restore a backup, check for a replacement profile first, review the exported keys, and import the appropriate profile and signature files as administrator. Restart Windows if needed.
- **Delete an adapter** asks PnPUtil to uninstall the selected device instance. Windows retains the driver package, but custom settings may be lost. Reconnect the device or scan for hardware changes in Device Manager, then check its settings. Profile backups do not cover adapter removal.
- Windows may restrict managed or absent devices. Commands that require an unavailable alias or device instance are disabled. Review the refreshed state after an error, as separate edits can succeed independently.

## Remove the app

Close Network Tool and delete the downloaded executable. If you no longer need the profile backups, remove `%LOCALAPPDATA%\Network Tool\Backups` from the account that ran the app. Removing the executable leaves your Windows network changes in place. The .NET Desktop Runtime may be shared by other apps.

## Build from source

Use Windows 11 x64, Git, and Windows PowerShell 5.1 or PowerShell 7. The project targets `net10.0-windows` and `win-x64`. It uses the Windows Forms libraries supplied by the **[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** and has no third-party package dependencies. Install the x64 Desktop Runtime described above to run the published app or the UI tests.

```powershell
git clone https://github.com/jchamlin/NetworkTool.git
cd NetworkTool
.\build.ps1 -Test
```

The script builds [NetworkTool.sln](NetworkTool.sln), runs the optional tests, and publishes a single executable to `artifacts\publish\Network Tool.exe`. GitHub releases use the filename `NetworkTool.exe`. Close a running copy in the publish folder before rebuilding.

- Omit `-Test` for a build without the interactive UI tests. GitHub Actions uses this option on Windows runners.
- The script uses an installed .NET 10 SDK when available. Otherwise, it downloads the Microsoft .NET 10.0.405 x64 SDK, verifies its pinned SHA-512 hash, and unpacks it under `.tools` inside the checkout. For an offline build without an installed SDK, pass `-SdkArchive` and the path to the matching Microsoft Windows x64 SDK ZIP.
- The [test project](tests/NetworkTool.Tests) opens a temporary window and exercises navigation, renaming, refresh, and both deletion responses using fictional data. Run it in an interactive Windows session.
- For an optional **read-only** inventory check, run the following in an administrator PowerShell window after building. The output contains local device and network identifiers.

```powershell
.\tests\NetworkTool.Tests\bin\Release\net10.0-windows\win-x64\NetworkTool.Tests.exe --inspect
```

## Feedback

[Report a bug](https://github.com/jchamlin/NetworkTool/issues/new/choose) with the app version, Windows build, and reproduction steps. [Start a discussion](https://github.com/jchamlin/NetworkTool/discussions) for questions or ideas. Remove computer names, SSIDs, addresses, and device identifiers from screenshots or logs before posting. Keep registry exports and backups private.

## License

Copyright © 2026 Technology Partners LLC. Network Tool is available under the [MIT license](LICENSE). Include the license and copyright notice when redistributing the app or its source.
