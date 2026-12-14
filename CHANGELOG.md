# Changelog

Changes are grouped by version, newest first.

## [1.0.1](https://github.com/jchamlin/NetworkTool/releases/tag/v1.0.1) — 2026-12-14

### Added

- **Network Adapters** lists Device Manager hardware, virtual devices and miniports with status icons and separate filters for hidden and non-present devices. Adapter tabs preload in the background and cover driver settings, files, device properties, configuration events, resource assignments and power management.
- The **Driver** tab groups provider, file version, copyright, digital signer and catalog details by installed driver file. Filtering keeps each matching file and its details together.
- Adapter commands include Enable, Disable, confirmed Uninstall, hardware scan and native Properties. Use the Windows Driver tab to update or roll back a driver.
- One clickable relationship list shows both other categories, with type, state, last seen and evidence. VPN protocol compatibility stays separate from recorded usage.
- **VPN Overview** shows protocol-specific server, sign-in, security, redial, routing, DNS and sharing settings where available. Passwords and pre-shared keys stay hidden.
- Use **Connect** or **Disconnect** on the toolbar, right-click menu or by double-clicking a Windows VPN to act on that specific entry without browsing the network picker.
- **Connection** shows IP and DNS assignment, receive and transmit rates, addresses, gateways, DNS settings, MTU, current DHCP lease details, DHCPv6 identifiers and NetBIOS status. The tab is available on active connections. Overview also shows the adapter manufacturer.
- **Wi-Fi details** include SSID, protocol, security type, cipher, band, channel, frequency, signal quality, RSSI and access point MAC address (BSSID) when available. Press **F5** to refresh the readings.
- **History** combines adapter configuration events with connection and profile events. Filter by source on adapters or by text on all three views. Local time shows milliseconds, and event IDs have their own column. Hover or copy a row for the full timestamp and matching evidence.
- **Network Connections** offers Windows commands such as Enable, Disable, Status, Diagnose, Wi-Fi Connect / Disconnect and Create Shortcut where supported. Double-click runs the default command. VPN connections also support Windows Properties, copying and default connection selection.
- The app remembers window size and position, pane sizes, expanded folders, tree scroll position, selection and separate tab preferences for adapters, connections and profiles.

### Changed

- Dialogs, confirmations and Windows property sheets open centered over Network Tool and stay inside the monitor’s working area when they fit.
- History comes before the policy tabs. Empty policy tabs are hidden. Machine-wide settings appear once under **Network**, and a registry value alone no longer counts as proof of Group Policy.
- Startup and refresh read VPN, adapter, DNS and IP details directly from Windows, eliminating two PowerShell launches and `ipconfig /all` on every read.
- The previous adapter list is now **Network Connections**. **Networks** is now **Network Profiles**. The tree now includes saved VPN connections and uses Windows connection icons and explicit states for disabled, disconnected and connected devices.
- Renamed **Last used** to **Last seen** to describe what the event log establishes. It cannot tell when an adapter last carried traffic.
- Separated the Windows **Delete** command from **Uninstall device**. Removing a saved network profile keeps the VPN connection and Wi-Fi credentials.
- Standardized the project and executable filenames on `NetworkTool.csproj` and `NetworkTool.exe`. The display name remains **Network Tool**.
- Added the MIT license, privacy and code signing policies, and build checks for unsigned Windows packages.

### Fixed

- Fixed a Wi-Fi Connect / Disconnect hang after a link change. Menu helpers skip desktop theme initialization, and the app stays responsive while Windows opens the network picker. Stalled helper startups time out and are cleaned up.
- Selecting a connection and opening its context menu no longer wait for Windows to look up commands. Background refreshes keep navigation available and dismiss an open menu only if its connection or commands change.
- Ethernet, Wi-Fi and Windows VPN changes automatically refresh the Connection tab, toolbar and context menu. Enable, Disable and Status follow the live state even when Windows caches an old menu.
- The Wi-Fi icon shows a red X when disconnected and clears it on reconnect, even when Windows returns a stale icon. Overview shows both receive and transmit rates when available.
- Profile creation and last connection times retain the local time recorded by Windows.
- A category change on a disconnected profile no longer reports failure when Windows has already applied the requested change.
- VPN labels show the current connection name alongside a differing saved profile name. **Edit** opens the VPN properties sheet.
- Highlighting a row keeps its Value text aligned with the unselected row at 125% display scaling.
- When a selection clears, the row that retains keyboard focus uses the same gray highlight as an inactive selection in both lists. Only active selections show the blue bar.
- The main window and app dialogs follow theme changes while open. Startup waits for the populated, themed view, and selected rows remain readable in light and dark modes.

[Compare v1.0.0 with v1.0.1](https://github.com/jchamlin/NetworkTool/compare/v1.0.0...v1.0.1)

## [1.0.0](https://github.com/jchamlin/NetworkTool/releases/tag/v1.0.0) — 2026-12-13

Initial release for Windows 11 x64, distributed as a single unsigned executable requiring the .NET 10 Desktop Runtime.

- Browse network adapters and saved network profiles in a two-pane view. Follow links in either direction using live connections and retained Windows category assignments.
- Inspect gateway MAC addresses, DNS suffixes, profile IDs, adapter and driver records, and reasons Windows may hide an entry.
- Explore related registry values, local policy and applied group policy in separate views.
- Search by name, address or ID, copy values, navigate back and forward, and refresh the inventory with **F5**.
- Rename entries in place, edit network descriptions and categories, open Windows adapter properties and manage supported devices.
- Confirm deletions and back up network profiles and their matching signatures before removing them.
