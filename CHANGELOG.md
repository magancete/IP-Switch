# Changelog

All notable changes to this project are documented in this file.

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[semantic versioning](https://semver.org/).

## [Unreleased]

## [1.0.4] - 2026-12-08

### Fixed

- The compact view could open partly below the screen the first time: it was placed before its adapters were loaded and then grew downwards. It now stays inside the work area as it grows.

### Added

- **Tools tab**: ping (4 times or continuous; advanced settings for source address, count, interval, timeout, packet size, TTL and *don't fragment*), traceroute (source address, timeout, maximum hops, host names), DNS lookup, TCP port check, subnet scan (IP address, MAC address and name of every device that answers) and public IP. The target defaults to the gateway or the local network.
- **Routes tab**: the IPv4 routing table, with **Add route** (destination, gateway, adapter, metric, optionally kept after restart) and delete. System routes are hidden by default.
- **Capture tab**: live list of the IPv4 packets of an adapter (raw socket, no capture driver to install) with protocol summaries (TCP, UDP, ICMP, DNS, DHCP, HTTP, TLS server names…), a quick filter, header fields and hex dump of the selected packet, and opening and saving classic `.pcap` files for Wireshark.
- **Traffic tab**: live download and upload rate of every connected adapter with a graph of the last 60 seconds.
- **VLANs.** Adapters whose driver has the "VLAN ID" property (most Intel, Realtek, Broadcom and VMware drivers) show their VLAN on the home page, with a **VLAN** button to change it. Profiles have an optional *VLAN ID* in *Advanced*: the adapter is moved to that VLAN before the addresses are applied (0 removes it, empty leaves it as it is), the rollback snapshot restores it, and the active-profile detection takes it into account. One VLAN per adapter; the adapter restarts for a few seconds when it changes.

### Changed

- **Cleaner home page.** Each adapter card shows all its data (IP, mask, gateway, DNS, mode, MAC, speed, VLAN) in one responsive grid of up to four columns, and only the main actions as buttons (*Save as profile*, plus *Renew DHCP* or *WiFi networks* when they apply); *Restart*, *Change VLAN*, *Disable* and *Hide* moved to a **⋯** menu, as in Windows Settings. Long adapter names are trimmed instead of covering the status badge.
- The minimum height of the main window is now 530 px (was 420) so the navigation rail fits the new tabs.
- The profile editor now marks the invalid fields as soon as an existing profile with errors is opened, so it is clear why it cannot be saved.
- The secondary DNS column of the profiles table appears only when there is room for its full header.
- Copies started with an isolated data folder (`IPSWITCH_DATA_DIR`, for tests and development) are now a separate single instance, so they can run next to the regular one.

## [1.0.3] - 2026-10-22

### Changed

- **Clearer update notice.** When a new version is found at startup, a bar fixed at the top of the window (on every page) offers **Update now** or **Later**, and the Settings icon shows a dot until the update is installed. When the app is only in the notification area, a Windows notification announces it and clicking it opens the window. The check runs a few seconds after the window appears, so the notice is no longer sent to the tray by mistake.

## [1.0.2] - 2026-10-22

### Fixed

- Desktop shortcuts of profiles (*Create desktop shortcut*) stopped working after moving the executable. When IP Switch starts from a new location, it now points the shortcuts whose executable no longer exists to the new one (shortcuts to another copy that still exists are left alone) and says how many it updated, just as it already did with the *Start with Windows* task.

## [1.0.1] - 2026-10-22

### Added

- **One-click updates**: *Settings → About → Check now → Update now* downloads the new release, verifies its SHA-256 against the published `IPSwitch.exe.sha256`, swaps the executable in place and restarts. If anything fails, the running version is left untouched.
- Additional default gateways per profile, each with an optional metric, as in the Windows advanced TCP/IP settings (*Advanced* section of the editor). "Save as profile" and the rollback snapshot keep them.

### Changed

- The profile editor is laid out horizontally (two columns) and never exceeds the screen work area.
- The main window opens at a size that fits the screen (at most 90 % of the work area, 960 × 640 by default), can be made smaller (minimum 540 × 420) and remembers its last size, position and maximized state.
- The active profile is marked with an "Active" badge (and a bold name) next to its name instead of a green check that overlapped the label color; the invalid-profile warning moved next to the name too.
- On narrow windows the profiles table also hides the adapter and IP columns, and *Add profile* shows only its icon, so the action buttons always fit.

### Fixed

- Opening the `.exe` while the app was running in the tray asked for administrator rights again instead of bringing it to the front. The executable now starts unelevated: it hands the request to the running instance (no UAC prompt) and only restarts elevated when no instance is running. Desktop shortcuts (`--apply`) no longer prompt either while the app is running.
- *Start with Windows* did not always start the app: the scheduled task now has no 72-hour limit, also starts on battery power, waits 10 seconds after sign-in, and is repaired automatically at every start if it is missing or points to an old copy of the executable. Errors when changing the option now show the Windows message.
- The tray icon's right-click menu used the classic WinForms look: it is now a Fluent (Windows 11) menu with icons that follows the app theme.

## [1.0.0] - 2026-10-14

Initial release.

- Portable single executable (~3 MB) on .NET Framework 4.8 for Windows 10 (1903+) and Windows 11.
- IPv4 profiles per adapter: static IP or DHCP, mask, gateway with metric, DNS, additional IP addresses, color and notes.
- Safe apply: connectivity check with an automatic rollback countdown.
- Home page with the state of every adapter and actions to renew DHCP, restart, enable/disable, hide and flush DNS.
- Compact view, tray quick panel and tray menu.
- Global hotkeys, automatic apply per WiFi network, command line (`--apply`, `--minimized`, `--compact`) and desktop shortcuts.
- Import and export of profiles.
- English and Spanish UI; light, dark and system themes.
- Single instance, optional start with Windows, optional update check.
- Data stored in `%AppData%\IPSwitch`.

[Unreleased]: https://github.com/magancete/IP-Switch/compare/v1.0.4...HEAD
[1.0.4]: https://github.com/magancete/IP-Switch/compare/v1.0.3...v1.0.4
[1.0.3]: https://github.com/magancete/IP-Switch/compare/v1.0.2...v1.0.3
[1.0.2]: https://github.com/magancete/IP-Switch/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/magancete/IP-Switch/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/magancete/IP-Switch/releases/tag/v1.0.0
