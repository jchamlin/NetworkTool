# Network Tool privacy policy

Technology Partners LLC publishes Network Tool. This policy covers the Windows desktop app.

## What stays on the computer

Network Tool reads local Windows data to display and manage network profiles and adapters. This can include network names, Wi-Fi profile information, IP and MAC addresses, device identifiers, driver and policy details, and times recorded by Windows. The app does not request Wi-Fi passwords. It does not require an account, send analytics or crash reports, or upload the inventory.

Network Tool uses Windows components to read information and carry out the changes you request. Changing an adapter or network setting can affect Windows connectivity, firewall behavior and network traffic.

## What you control

- **Backups.** Before deleting a network profile, Network Tool exports its registry records and matching signatures to `%LOCALAPPDATA%\Network Tool\Backups` under the account running the app. Backups can contain sensitive identifiers. They remain until you delete them. Keep them private and retain any you might need for recovery.
- **Clipboard.** Copying a value puts it on the Windows clipboard. Windows clipboard history or synchronization may retain or share it according to your settings.
- **Support.** Posting an issue or discussion on GitHub shares the information you submit publicly. Redact identifying information from screenshots and logs. Never attach registry exports. [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) applies when you use its website.

For questions about this policy, [contact the maintainer through Discussions](https://github.com/jchamlin/NetworkTool/discussions) without posting personal or network details.
