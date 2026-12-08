<div align="center">

<img src="docs/images/icon.svg" alt="IP Switch icon" width="96">

# IP Switch

**Switch your Windows network configuration in one click.**<br>
Save IPv4 profiles per adapter and apply them from the app, the tray, a hotkey, the command line or automatically on WiFi.

[![Build](https://github.com/magancete/IP-Switch/actions/workflows/build.yml/badge.svg)](https://github.com/magancete/IP-Switch/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/magancete/IP-Switch?label=release&color=0078D4)](https://github.com/magancete/IP-Switch/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/magancete/IP-Switch/total?color=0078D4)](https://github.com/magancete/IP-Switch/releases)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows)
![Portable ~3 MB](https://img.shields.io/badge/portable-~3%20MB-success)
[![License: MIT](https://img.shields.io/badge/license-MIT-yellow.svg)](LICENSE)

[**Download**](https://github.com/magancete/IP-Switch/releases/latest/download/IPSwitch.exe) ·
[Features](#features) ·
[Usage](#usage) ·
[Build](#building-from-source) ·
[🇪🇸 Español](README.es.md)

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/home-light.png">
  <img src="docs/images/home.png" alt="IP Switch home page with the state of every network adapter" width="820">
</picture>

</div>

---

## Why IP Switch?

Changing a static IP in Windows means digging through *Control Panel → Network Connections → Properties → IPv4* every time. If you move between an office LAN, a lab with fixed addresses and your home DHCP, **IP Switch turns that into one click** — and if a profile leaves you without connectivity, it **rolls back automatically**.

- **No installation.** A single ~3 MB `.exe` on .NET Framework 4.8, already part of Windows 10 (1903+) and 11.
- **Safe.** Connectivity is verified after every change, with an automatic rollback countdown.
- **Native look.** Fluent design with Mica, light and dark themes, like Windows 11 Settings.
- **Private.** No telemetry; the only optional connection is the update check against GitHub.

## Features

<table>
<tr>
<td width="50%" valign="top">

**Profiles**
- Static IP or DHCP, mask, gateway with metric, primary/secondary DNS
- Additional IP addresses and additional gateways (with metrics) on the same adapter
- VLAN per profile, on adapters whose driver supports it
- Color label, notes, duplicate, search and sort
- Active profile detection
- Import/export as JSON

</td>
<td width="50%" valign="top">

**Apply anywhere**
- Main window, compact view and tray panel
- Global hotkeys (e.g. `Ctrl+Alt+1`)
- Automatically when joining a WiFi network
- Command line `--apply "Office"` and desktop shortcuts
- Connectivity check with automatic rollback

</td>
</tr>
<tr>
<td valign="top">

**Adapters**
- IP, mask, gateway, DNS, MAC, speed and mode at a glance
- Renew DHCP, restart, enable/disable, flush DNS, change the VLAN
- Hide adapters you never use (remembered)
- Open the Windows WiFi networks panel

**Network tools**
- Ping, traceroute, DNS lookup, TCP port check, subnet scan (IP, MAC, name) and public IP
- IPv4 routing table: add and delete static routes
- Live traffic graph per adapter
- Packet capture with filter, packet detail and `.pcap` export (no driver to install)

</td>
<td valign="top">

**App**
- English and Spanish, switchable live
- Light, dark or system theme
- Single instance, starts with Windows (optional)
- Responsive layout, per-monitor DPI

</td>
</tr>
</table>

## Screenshots

<table>
<tr>
<td align="center"><img src="docs/images/profiles.png" alt="Profiles table" width="520"><br><sub><b>Profiles</b> — apply with ▶ or a double-click</sub></td>
<td align="center"><img src="docs/images/compact.png" alt="Compact view" width="260"><br><sub><b>Compact view</b> — one button per profile</sub></td>
</tr>
<tr>
<td align="center"><img src="docs/images/settings.png" alt="Settings page" width="420"><br><sub><b>Settings</b></sub></td>
<td align="center"><img src="docs/images/editor.png" alt="Profile editor" width="380"><br><sub><b>Profile editor</b></sub></td>
</tr>
<tr>
<td align="center"><img src="docs/images/tools.png" alt="Tools page with a ping to the gateway" width="420"><br><sub><b>Tools</b> — ping, traceroute, DNS, ports, subnet scan</sub></td>
<td align="center"><img src="docs/images/traffic.png" alt="Traffic page with live graphs" width="420"><br><sub><b>Traffic</b> — last 60 seconds per adapter</sub></td>
</tr>
<tr>
<td align="center" colspan="2"><img src="docs/images/capture.png" alt="Capture page with a .pcap file open" width="520"><br><sub><b>Capture</b> — IPv4 packets, filter, detail and .pcap for Wireshark</sub></td>
</tr>
</table>

## Getting started

1. Download [`IPSwitch.exe`](https://github.com/magancete/IP-Switch/releases/latest/download/IPSwitch.exe) from the latest release.
2. Put it anywhere (e.g. `C:\Tools\` or a USB drive) and run it. Accept the UAC prompt: changing the IP configuration requires administrator rights. Opening it again while it runs just brings it to the front, without another prompt.
3. On **Home**, click **Save as profile** on an adapter, or create one in **Profiles → Add profile**.

> [!TIP]
> Windows SmartScreen may warn about an unsigned executable: click *More info → Run anyway*. You can verify the download with the `IPSwitch.exe.sha256` file published with each release.

**Requirements:** Windows 10 version 1903 or later, or Windows 11 (tested on x64) · .NET Framework 4.8 (built in) · administrator rights.

**Uninstall:** turn off *Start with Windows* in Settings if you enabled it, then delete `IPSwitch.exe` and the `%AppData%\IPSwitch` folder.

## Usage

### Applying a profile safely

1. IP Switch takes a snapshot of the adapter's current configuration.
2. It applies the profile with `netsh` (address, additional IPs and DNS).
3. It pings the gateway (or a host of your choice) for a few seconds.
4. If nothing answers, it asks **"Keep this network configuration?"** and restores the previous one when the countdown ends.

### Compact view and tray

- **Compact view** — title-bar button next to minimize. A small, resizable window with one button per profile; it can stay on top and fade when inactive. Its height always fits all your adapters.
- **Tray icon** — click for the quick panel, double-click for the window, right-click for *Apply profile ▸*. The tooltip shows the active profile or IP of each adapter.

### VLANs

Windows has no built-in VLAN support on desktop editions: tagging is done by the network adapter driver, through its *VLAN ID* property (one VLAN per adapter). When the driver has it, the home page shows the adapter's VLAN and a **VLAN** button to change it, and profiles can set a *VLAN ID* in *Advanced* (0 removes the VLAN; empty leaves it as it is). The adapter restarts for a few seconds when the VLAN changes. If an adapter does not show the option, update its driver from the manufacturer's website: older drivers (e.g. Realtek from 2017) do not expose the property.

### Tools, routes and traffic

- **Tools**: pick a tool, type the target and press **Run**. *Ping* sends 4 pings, or one per second until you stop it when **Continuous** is ticked; *Traceroute* lists every router on the way; *DNS lookup* resolves names and IP addresses in both directions; *Port check* accepts lists and ranges (`80, 443, 8000-8010`, up to 1024 ports); *Subnet scan* finds the devices of a network of up to 1022 addresses (`192.168.1.0/24`) with their MAC address and name, handy to see which addresses are free before creating a profile; *Public IP* shows the address your connection uses on the Internet. The target defaults to your gateway or your local network. *Ping* and *Traceroute* have **Advanced settings**: the **source address** (which of your IP addresses, and so which adapter, the packets leave from), timeout and, for ping, number of pings, interval, packet size, TTL and *Don't fragment* (with a large packet it reveals the path MTU); for traceroute, maximum hops and *Resolve host names*.
- **Routes**: the IPv4 routing table. **Add route** creates a static route (destination such as `10.8.0.0/16`, gateway, adapter, metric) that takes effect immediately and, with *Keep after restart*, survives a reboot. The bin button deletes a route. Routes that Windows maintains by itself (on-link, loopback, multicast) are hidden unless you tick *Show system routes*.
- **Traffic**: download and upload rate of every connected adapter with a graph of the last 60 seconds, updated every second while the page is open.

### Packet capture

The **Capture** tab shows the IPv4 packets of one of your addresses as they happen, without installing a capture driver: choose the address (adapter), press **Start** and each packet appears with its time, source, destination, protocol, length and a summary (TCP flags, DNS queries and answers, DHCP, ICMP, the first line of HTTP, the server name of TLS connections…).

- **Filter**: words separated by spaces that must all match: a protocol (`tcp`, `dns`), a port (`443`), an address or its beginning (`192.168.1.`) or a text of the summary; `!` in front excludes (`!udp`).
- **Detail**: select a packet to see its header fields and a hexadecimal dump.
- **Save / open**: the capture (what the filter shows) is saved as a classic `.pcap` file that Wireshark opens; `.pcap` files (Ethernet or raw IP) can be opened too.
- The capture keeps running while you use other tabs (run a ping in *Tools* and come back) and stops by itself at 50,000 packets.

It is a quick look, not a replacement for Wireshark. Windows delivers these packets from the IP header on, so there are no Ethernet frames (no ARP, MAC addresses or VLAN tags) and no IPv6 or loopback traffic, and some outgoing packets may be missing. For anything deeper, save the capture and open it in Wireshark, or capture there.

### Hotkeys and WiFi auto-switch

In the profile editor (**Advanced**) you can assign a global hotkey with at least one modifier, and — for WiFi adapters — an SSID that applies the profile automatically when you join that network.

### Command line

```text
IPSwitch.exe [options]

  --apply "Name"   Applies the profile and exits (0 = success, 1 = error, 2 = not found)
  --minimized      Starts hidden in the notification area
  --compact        Starts in the compact view
  --help           Shows the help
```

`--apply` works in scripts and Task Scheduler. If IP Switch is already running, the request is forwarded to it and the exit code is returned. *Create desktop shortcut* (⋯ menu of a profile) builds a shortcut that runs `--apply` for that profile.

### Updates

With *Check for updates* on, IP Switch shows a bar at the top of the window when a new release is published (and a dot on the Settings icon); **Update now** downloads the new `IPSwitch.exe` from GitHub, verifies its SHA-256, replaces the executable in place and restarts — your profiles and settings stay in `%AppData%\IPSwitch`. If anything fails, the current version keeps running unchanged.

### Settings

| Section | Options |
|---|---|
| Appearance | Theme, language, always on top, fade the compact view |
| Profiles page | Visible columns |
| Connection check | On/off, host to check (empty = gateway), time before rolling back |
| System & behavior | Start with Windows, tray click action, close to the notification area, confirm before exiting |
| About | Updates (check at startup, **one-click update**), data folder, **report a bug or suggest an improvement** |

## Data and privacy

| File | Content |
|---|---|
| `%AppData%\IPSwitch\profiles.json` | Profiles |
| `%AppData%\IPSwitch\settings.json` | Settings, including hidden adapters |

- Data is **never** stored next to the executable, so the `.exe` can be replaced or live in a read-only folder. Data from older portable builds (`IPSwitch-data` next to the `.exe`) is copied on first run.
- The `IPSWITCH_DATA_DIR` environment variable overrides the folder (fully portable setups, tests).
- IP Switch collects nothing. The optional update check queries `api.github.com`; a new version is only downloaded when you click *Update now*, and it is installed only if its SHA-256 matches the one published with the release. Feedback opens GitHub in your browser; nothing is sent automatically. The *Public IP* tool contacts `api.ipify.org` only when you run it; the other tools talk only to the hosts you type. Captured packets stay in memory until you clear the list or close the app, and are written only to the `.pcap` file you choose to save.

## Building from source

Requirements: Windows, [.NET SDK](https://dotnet.microsoft.com/download) 8 or later and the .NET Framework 4.8 targeting pack (included with Visual Studio).

```powershell
git clone https://github.com/magancete/IP-Switch.git
cd IP-Switch
./build.ps1          # resource checks + Release build (0 warnings) + tests → artifacts\IPSwitch.exe
```

Open `IPSwitch.slnx` in Visual Studio 2022 17.13+ to work in the IDE. To try the UI without UAC (network changes will fail) and with throwaway data:

```powershell
$env:IPSWITCH_NO_ELEVATION = '1'; $env:IPSWITCH_DATA_DIR = "$env:TEMP\ipswitch-dev"; .\artifacts\IPSwitch.exe
```

### Project layout

```text
IP-Switch/
├── src/IPSwitch/            WPF application (Windows, Pages, Controls, ViewModels, Models, Services, Resources)
├── tests/IPSwitch.Tests/    Unit tests (xUnit)
├── tests/Integration/       Administrator integration tests against a real adapter
├── tools/                   Resource checks and icon export (vector AppIcon.xaml → favicon.ico)
├── docs/                    Architecture and screenshots
├── .github/                 CI workflow, issue forms and pull request template
├── build.ps1                Build, test and package
└── Directory.Build.props    Version and settings shared by every project
```

### Tests

| Type | Command | Coverage |
|---|---|---|
| Unit | `dotnet test` | IP validation, generated `netsh` commands, hotkeys, command line, single instance, data folder, adapter snapshot, profiles, import/export, updates |
| Resources | `./tools/Check-Resources.ps1` | English/Spanish keys match; every text and icon used exists |
| Integration | `tests/Integration/Invoke-AdminIntegrationTests.ps1` | Real changes on a test adapter (static, secondary IP, DNS, DHCP, rollback, enable/disable, startup task, `--apply`, hotkeys), restored at the end |

CI (GitHub Actions) runs the resource checks, the build with warnings as errors and the unit tests on every push and pull request. Pushing a `vX.Y.Z` tag attaches the executable and its SHA-256 to the release.

More detail in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Troubleshooting

| Problem | Solution |
|---|---|
| "Could not apply…" with a `netsh` message | The message comes from Windows. Check that the IP is not used by another adapter and the adapter is enabled. |
| It rolls back although the network works | The gateway does not answer ping. Set another host in *Settings → Host to check* or turn the check off. |
| A hotkey does not work | Another application uses it (you will see a warning). Choose another one. |
| It does not start with Windows, or a profile shortcut fails, after moving the `.exe` | Open it once from the new location: the startup task and the desktop shortcuts are updated automatically. |
| An adapter is missing | It may be hidden (*Show hidden adapters*) or be an excluded virtual adapter. |
| Nothing happens when launching it | It is already running: look for its icon in the notification area. |

## Contributing

Bug reports, ideas and pull requests are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md). From the app, **Settings → About → Report a bug or suggest an improvement** opens the [issue chooser](https://github.com/magancete/IP-Switch/issues/new/choose) with ready-made forms. Security issues: see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE) © 2026 Carlos Magán. Embedded dependencies, all MIT-licensed: [WPF-UI](https://github.com/lepoco/wpfui), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) and [Costura.Fody](https://github.com/Fody/Costura).
