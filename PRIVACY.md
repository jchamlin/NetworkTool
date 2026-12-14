# Network Tool privacy policy

Technology Partners publishes Network Tool. This policy covers the Windows desktop app.

## What stays on the computer

Network Tool reads local Windows data to display and manage network profiles and adapters. This can include network names, Wi-Fi profile information, signal strength, access point identifiers (BSSIDs), IP and MAC addresses, DNS and DHCP details, device identifiers, driver files, Plug and Play events, resource assignments, power and policy details, and times recorded by Windows. For VPNs this includes server addresses, saved usernames and domains when available, authentication methods and routing settings. Network Tool does not request Wi-Fi or VPN passwords or pre-shared keys. Windows handles sign-in when you choose to connect. It does not require an account, send analytics or crash reports, or upload the inventory.

Network Tool uses Windows components to read information and carry out the changes you request. Changing an adapter or network setting can affect Windows connectivity, firewall behavior and network traffic.

## What you control

- **Window and tree settings.** The app stores the layout, device filter choices and IDs of the selected and first visible items (a hash of the instance ID for adapters) in `%LOCALAPPDATA%\NetworkTool\layout.json` for the account running it. The file omits names and search text. To reset these settings, close the app and delete the file.
- **Backups.** Before deleting a network profile, Network Tool exports its registry records and matching signatures to `%LOCALAPPDATA%\Network Tool\Backups` under the account running the app. Backups can contain sensitive identifiers. They remain until you delete them. Keep them private and retain any you might need for recovery.
- **Clipboard.** Copying a value puts it on the Windows clipboard. Windows clipboard history or synchronization may retain or share it according to your settings.
- **Support.** Posting an issue or discussion on GitHub shares the information you submit publicly. Redact identifying information from screenshots and logs. Never attach registry exports. [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) applies when you use its website.

For questions about this policy, [contact the maintainer through Discussions](https://github.com/jchamlin/NetworkTool/discussions) without posting personal or network details.
