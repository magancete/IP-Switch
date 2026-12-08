# IP Switch architecture

This document describes how the application is organized, its main flows and its design decisions. For usage, see the [README](../README.md).

## Goals and constraints

1. **A single small portable executable (~3 MB)** that runs on any Windows 10 (1903+) / 11 without installing anything.
2. **Safe network changes**: never leave the user offline because of a configuration mistake.
3. **No unnecessary dependencies**: every NuGet package grows the executable.

These drive the technical decisions:

| Decision | Reason | Rejected alternative |
|---|---|---|
| **.NET Framework 4.8** (`net48`) | Preinstalled on Windows 10 1903+ and 11. | .NET 8/10 self-contained (~70 MB) or framework-dependent (requires installing the runtime). |
| **Costura.Fody** | Embeds WPF-UI and CommunityToolkit.Mvvm into the `.exe` → a single file. | Shipping several DLLs. |
| `JavaScriptSerializer` | Included in .NET Framework. | System.Text.Json (+ ~1 MB of dependencies). |
| `System.Windows.Forms.NotifyIcon` | Included in .NET Framework. | WPF-UI.Tray (pulls System.Drawing.Common on net48). |
| `netsh` / `ipconfig` / `schtasks` | Standard Windows tools, no complex P/Invoke. | IP Helper API (much more code). |
| WMI (`Win32_NetworkAdapter`) | The only simple, language-independent way to list **disabled** adapters. | Parsing the localized output of `netsh`. |
| Native WLAN API | Language-independent connected SSID. | Parsing `netsh wlan show interfaces`. |
| Named `Mutex` + named pipe | Single instance and command forwarding with BCL types only. | WCF / remoting / third-party IPC. |
| `LangVersion=latest` | Modern C# on net48. | The BCL is still net48's: see [Limitations](#net48-limitations). |
| Costura **compression on** | 3.3 MB executable; measured the same startup time and ~20 MB less memory than uncompressed (7.6 MB). | `DisableCompression`. |

## Repository layout

| Path | Content |
|---|---|
| `src/IPSwitch/` | The WPF application (`IPSwitch.csproj`) |
| `tests/IPSwitch.Tests/` | Unit tests (xUnit, net48) |
| `tests/Integration/` | Administrator integration tests against a real adapter |
| `tools/` | `Check-Resources.ps1` (localization keys and icons) and `Export-Icon.ps1` (renders `Resources/AppIcon.xaml` into `favicon.ico`) |
| `Directory.Build.props` | Version, target framework and settings shared by every project |
| `build.ps1` | Restore, checks, Release build with warnings as errors, tests, `artifacts\IPSwitch.exe` + SHA-256 |
| `.github/` | CI workflow, issue forms (bug, feature, documentation, question) and pull request template |

## Layers

```mermaid
flowchart TB
    subgraph UI["Presentation (WPF + WPF-UI)"]
        App[App.xaml.cs<br/>startup, CLI, single instance]
        MW[MainWindow<br/>coordinator: tray, views, shortcuts]
        CW[CompactWindow]
        TF[TrayFlyoutWindow]
        RP[RevertPromptWindow]
        AE[AddEditWindow]
        Pages[Pages: Dashboard, Network, Tools, Routes, Traffic, Capture, Settings]
        QP[Controls/QuickPanel]
    end
    subgraph VM["ViewModels (CommunityToolkit.Mvvm)"]
        DVM[DashboardPageViewModel]
        AVM[AddEditWindowViewModel]
        QVM[QuickPanelViewModel]
    end
    subgraph SV["Services"]
        SI[SingleInstance<br/>mutex + pipe]
        PA[ProfileApplier<br/>apply + verify + roll back]
        PS[ProfileService<br/>shared collection + persistence]
        NS[NetworkService<br/>netsh, ipconfig, ping, capture]
        NC[NetshCommands<br/>pure function]
        AS[AdapterService<br/>WMI, enable, hide, WiFi]
        HK[HotkeyService]
        AU[AutoSwitchService + WlanApi]
        ST[StartupService]
        UP[UpdateService]
        LOC[Loc]
        JS[JsonStore + AppPaths]
    end
    subgraph M["Models"]
        IP[IPProfile]
        SETS[AppSettings]
    end
    App --> SI
    App --> MW
    MW --> CW & TF & RP & Pages
    Pages --> DVM & AE
    AE --> AVM
    CW & TF --> QP --> QVM
    MW --> PA & HK & AU
    PA --> PS --> NS --> NC
    DVM --> AS & NS
    PS & SETS --> JS
```

- **Models**: plain persistable data. `IPProfile` contains its own validation (`GetValidationErrorKey`) so the rules live in one testable place.
- **Services**: logic with no view dependencies. The pure parts (`IpUtils`, `NetshCommands`, `HotkeyService.TryParse/Format`, `CommandLineOptions`, `SingleInstance.BuildApplyCommand/TryParseApplyCommand`, `UpdateService.TryParseVersion`, `ProfileTransferService`, `WidthToColumnsConverter.Calculate`) are covered by unit tests.
- **ViewModels / views**: MVVM where it pays off (forms with validation, lists), code-behind for one-off interactions (dialogs, menus).
- **MainWindow** is the coordinator of the running application: it is the only one that knows the tray, both views, the shortcuts and the WiFi auto-switch.

## Flow: startup and single instance

```mermaid
flowchart TD
    S[OnStartup] --> L[Loc.Apply: language]
    L --> O[Parse command line]
    O -->|--help / error| H[Show help, exit]
    O --> M{SingleInstance.TryAcquire<br/>Global\IPSwitch.SingleInstance}
    M -->|already owned| F[Send 'show' or 'apply&lt;TAB&gt;name'<br/>over pipe IPSwitch.Commands]
    F --> X[Exit with the code returned by the owner]
    M -->|owner| A{--apply?}
    A -->|yes| HA[Headless apply, exit code 0/1/2]
    A -->|no| G[MainWindow + StartServer]
    G --> C[Pipe commands → Dispatcher:<br/>show → ShowFromTray<br/>apply → ApplyProfileAsync]
```

- The mutex lives in the `Global\` namespace, so only one instance runs per computer even across sessions. Copies run with `IPSWITCH_DATA_DIR` add a hash of their data folder to the mutex and pipe names (`SingleInstance.InstanceSuffix`), so test and development copies run next to the regular instance.
- **Elevation** (`Elevation`): the manifest is `asInvoker`, so opening the `.exe` never prompts by itself. An unelevated launch first sends its request over the pipe (granted to the same Windows user, elevated or not) and calls `AllowSetForegroundWindow` for the instance; only when nothing answers does it restart itself with `runas` — one UAC prompt — and, for `--apply`, wait for and return the elevated run's exit code. `IPSWITCH_NO_ELEVATION=1` keeps the process unelevated for UI tests.
- **Start with Windows** (`StartupService`): `AppSettings.StartWithWindows` holds the choice and the `IPSwitch` scheduled task is registered from a full XML definition (logon trigger with a 10 s delay, `HighestAvailable`, no execution time limit, runs on battery). At every start the task is re-synchronized in the background, so moving or updating the `.exe` does not break it. The desktop shortcuts of the profiles are repaired the same way (`ShortcutService.RepairDesktopShortcuts`): an IP Switch `--apply` shortcut whose executable no longer exists is pointed to the running one; shortcuts to another existing copy are left alone. Copies run with `IPSWITCH_DATA_DIR` skip both repairs.
- The pipe server handles one command at a time and replies with the outcome; the second process turns it into its exit code. If the owner does not answer (e.g. it is closing), the second process exits with an error instead of starting a second UI.
- `ShutdownMode=OnExplicitShutdown`: the app can stay alive in the tray with no visible windows. Only `MainWindow.ExitApplication` closes it (releasing the tray, shortcuts, services and the instance).

## Flow: applying a profile

```mermaid
sequenceDiagram
    participant U as User / shortcut / WiFi / tray / pipe
    participant MW as MainWindow.ApplyProfileAsync
    participant PA as ProfileApplier
    participant NS as NetworkService
    participant RP as RevertPromptWindow
    U->>MW: profile
    MW->>PA: ApplyAsync(profile, settings, confirmKeep)
    PA->>PA: valid? another apply in progress?
    PA->>NS: CaptureCurrentConfig (snapshot)
    PA->>NS: ApplyProfile → netsh (address, extra IPs, DNS)
    PA->>NS: WaitForConnectivityAsync (ping gateway / host)
    alt Answer received
        PA-->>MW: Applied
    else No answer
        PA->>RP: Keep? (countdown)
        alt Keep
            PA-->>MW: AppliedWithoutConnectivity
        else Revert / timeout
            PA->>NS: ApplyProfile(snapshot)
            PA-->>MW: RolledBack
        end
    end
    MW->>U: notification (Snackbar or tray balloon) + ApplyOutcome
```

- `ProfileApplier` uses a `SemaphoreSlim` to prevent simultaneous applies (shortcut pressed repeatedly, auto-switch and a click at the same time); a busy apply returns `Busy`.
- From the command line (`--apply`) in a headless process there is no UI to ask, so connectivity is not verified.
- `NetshCommands.QuoteName` strips quotes from adapter names to prevent argument injection.

## Persistence

| File | Type | Written by |
|---|---|---|
| `profiles.json` | `List<IPProfile>` | `ProfileService.Save()` (raises `Saved`) |
| `settings.json` | `AppSettings` | `AppSettings.Save()` |

- `AppPaths` picks the folder: `%AppData%\IPSwitch`, or the value of `IPSWITCH_DATA_DIR` if set. Data is never written next to the executable. On first run it copies the files of older portable builds (`IPSwitch-data` next to the `.exe`) if the target has none.
- `JsonStore` writes **atomically** (temporary file + `File.Replace`) so a power cut cannot corrupt data.
- Compatibility: every new property has a default value and null lists are normalized on load. Computed properties carry `[ScriptIgnore]` so they are not persisted.
- The sentinel value `"DHCP"` (`NetworkService.Dhcp`) means "automatic" in address fields.

## Application icon

The icon is vector: `Resources/AppIcon.xaml` holds two `DrawingImage` resources on a 256 px grid (Fluent style), `AppIconImage` (full detail) and `AppIconSmallImage` (simplified for 16–24 px). Title bars and the tray panel use them directly, so they stay sharp at any DPI. Windows needs a raster `.ico` for the executable, taskbar and notification area: `tools/Export-Icon.ps1` renders both drawings at 256/64/48/32 px and 24/16 px and writes `Resources/favicon.ico`. `docs/images/icon.svg` is the same artwork for the README.

## Localization

- Texts live in `Resources/Strings.{en,es}.xaml` as `sys:String`. XAML binds them with `{DynamicResource Key}`; code uses `Loc.Get` / `Loc.Format`.
- `Loc.Apply` swaps the dictionary in `Application.Resources`, so everything changes instantly. What does not support `DynamicResource` (`DataGridColumn` headers, texts built in code) subscribes to `Loc.LanguageChanged`.
- Default language: Spanish if Windows (`CurrentUICulture`) is Spanish, English otherwise.
- `tools/Check-Resources.ps1` ensures both languages have the same keys and that every key used exists.

## Threading and performance

- The whole UI lives on the Dispatcher thread. Network events (`NetworkChange`) arrive on system threads: they are marshalled to the Dispatcher and coalesced with a `DispatcherTimer` (debounce) before refreshing.
- Slow operations (`netsh`, ping, WMI, WLAN, `schtasks`) run with `Task.Run` and are awaited.
- **Adapter enumeration is expensive**: `NetworkInterface.GetAllNetworkInterfaces()` takes ~400 ms on machines with many virtual adapters and the WMI query for disabled adapters ~250 ms. Therefore:
  - Both queries run off the UI thread, once per refresh; localized strings are captured on the UI thread beforehand.
  - `NetworkService.GetAllInterfaces` keeps a **shared snapshot** for up to 2 s, so the home page, compact view, tray tooltip, active-profile detection and WLAN lookup reuse one enumeration after a network change. It is discarded on every `NetworkChange` event and after every `netsh`/`ipconfig` run; capturing the configuration before applying a profile (`FindInterface`) never uses it.
  - Every refresh has a version counter, so only the latest result is applied when refreshes overlap.
  - `ProfileService.DetectActiveProfilesAsync` computes the active flags in the background and saves only when something changed.
  - The editor queries the adapters once and looks up disabled WiFi adapters lazily.
- **Memory**: when the app is only in the notification area, `PerformanceTuning.TrimWorkingSet` releases the WPF working set to Windows (~120 MB → ~43 MB measured).
- **Measured and discarded**: multicore JIT (`ProfileOptimization`) did not improve startup (~1.1 s, dominated by WPF initialization) and added ~30 MB; disabling Costura compression did not either.
- **Navigation**: pages are cached (`NavigationCacheMode="Enabled"`) instead of being recreated on every switch, and the transition is a 150 ms fade. Switching tabs went from ~200 ms (peaks of ~480 ms) to under ~100 ms, which is essentially WPF layout and rendering.
- Process output is read using the **OEM** code page (e.g. 850 in Spanish) to show Windows' localized messages correctly. Standard error is read asynchronously to avoid deadlocks.

## Windows and responsive layout

| Window | Behavior |
|---|---|
| `MainWindow` | Minimum size 540 × 530 (the navigation rail needs that height for its seven items). Home: grid of 3/2/1 columns (`WidthToColumnsConverter`) and wrapping buttons. Profiles: hides DNS below 900 px and mask/gateway below 700 px. |
| `CompactWindow` | Resizable; profile buttons wrap (`WrapPanel`). Minimum width 350 so the title-bar buttons never collapse; maximum height computed from the content so it shows exactly all adapters. Remembers size and position. |
| `TrayFlyoutWindow` | Positioned next to the notification area and hidden when it loses focus. |
| `AddEditWindow` | Resizable in width; scrollable content. |

The extra title-bar buttons (pin, compact view, refresh) use the `TitleBarGlyphButton` style (`App.xaml`): 44×30 px and *Segoe Fluent Icons* glyphs, like minimize, maximize and close. The icon font is set inside the template so tooltips keep the normal font.

## net48 limitations

The syntax is modern C#, but the BCL is .NET Framework 4.8's:

- No `string.Contains(string/char, StringComparison)` or `Contains(char)`: use `IndexOf(...) >= 0`.
- No `Environment.ProcessPath`: use `Process.GetCurrentProcess().MainModule.FileName` (`AppPaths.ExecutablePath`).
- No `record`/`init` (missing `IsExternalInit`).
- `NotifyIcon.Text` accepts at most 63 characters (`MainWindow.BuildTrayText` truncates it).
- TLS 1.2 must be enabled explicitly for HTTPS requests (`UpdateService`).

## Quality

- Mandatory XML documentation (`GenerateDocumentationFile`): the build warns (CS1591) about any undocumented public member. CI builds with warnings as errors.
- Code comments and technical documentation are in English; `README.es.md` is the Spanish user guide.
- Tests: [README › Tests](../README.md#tests). The integration tests use an isolated `IPSWITCH_DATA_DIR`.

## VLANs

`VlanService` reads the driver's `VlanID` advanced property through WMI (`root\StandardCimv2` › `MSFT_NetAdapterAdvancedPropertySettingData`, the same class as `Get-NetAdapterAdvancedProperty`), so no PowerShell process is needed. Writing through WMI `Put` over DCOM is refused by that class when the optional value is not set yet, so it does what `Set-NetAdapterAdvancedProperty` does underneath: it writes the value in the driver's subkey of the network adapter class key (matched by the GUID in the property's `InstanceID`) and restarts the adapter (`NetworkService.RestartAdapterAsync`). One VLAN per adapter, 0–4094 (drivers that report 4095 are capped: 802.1Q reserves it). `IPProfile.VlanId` is nullable: `null` leaves the adapter alone, 0 removes the VLAN. `NetworkService.ApplyProfile` sets the VLAN first (the driver restarts the adapter, which would drop addresses set before) and waits for the adapter to come back before running `netsh`; `CaptureCurrentConfig` stores the current VLAN so a rollback restores it; the active-profile detection compares it (WMI is only queried when some profile sets a VLAN). Multiple simultaneous VLANs (virtual adapters) would need Hyper-V or vendor tools and are out of scope.

## Tools, routes, traffic and capture

Four pages after *Profiles*, all cached and all doing their work off the UI thread:

- **Tools** (`ToolsPage` + `NetworkTools`): ping (4 times or continuous) and traceroute (a ping per TTL) through `IcmpProbe`, which calls `IcmpSendEcho2Ex` because `System.Net.NetworkInformation.Ping` cannot choose the source address (IPv6 targets fall back to `Ping`); `PingSettings`/`TraceSettings` carry the advanced settings (source, count, interval, timeout, size, TTL, don't fragment; maximum hops, name resolution), DNS lookup (`Dns`), TCP port check (`TcpClient`, 32 at a time), subnet scan (ping + `SendARP` + reverse DNS, 48 at a time, capped at 1022 hosts) and public IP (`api.ipify.org`, only on request). Every tool reports `ToolRow`s (up to four text columns) into one grid whose headers change with the tool; one `CancellationTokenSource` stops whatever is running, also when leaving the page. `EnumerateHosts` and `TryParsePorts` are pure and tested.
- **Routes** (`RoutesPage` + `RouteService`): reads `MSFT_NetRoute` (WMI `root\StandardCimv2`, IPv4; the persistent store marks routes that survive a restart) and writes with `netsh interface ipv4 add|delete route` through `NetworkService.RunNetshAsync`. `BuildAddCommand`, `BuildDeleteCommand`, `TryNormalizePrefix` and `IsSystemRoute` are pure and tested. The add dialog validates when accepting (a disabled primary button is hidden by the WPF-UI dialog template).
- **Traffic** (`TrafficPage` + `TrafficAdapter` + `Controls/TrafficGraph`): one sample per second of `GetIPv4Statistics` per connected adapter, taken on the thread pool only while the page is loaded. `TrafficGraph` is a `FrameworkElement` drawn in `OnRender` (no chart library): filled download area, upload line, 60 samples, scale from `TrafficMath.NiceMaximum`.

- **Capture** (`CapturePage` + `PacketCapture` + `PacketParser` + `PcapFile`): a raw socket bound to one local IPv4 address with `SIO_RCVALL` (`IOControlCode.ReceiveAll`), which needs elevation but no capture driver; that is why packets start at the IP header (pcap link type 101) and there is no ARP, MAC, VLAN, IPv6 or loopback. A background thread queues packets; a 250 ms `DispatcherTimer` moves up to 2000 per tick into the list (capped at 50,000), so the capture survives page changes without flooding the UI thread. `PacketParser` (pure, tested with hand-built packets) summarizes IPv4/IPv6, TCP, UDP, ICMP, ARP, DNS, DHCP, HTTP, TLS (SNI) and renders the detail text and hex dump; its `Matches` is the quick filter. `PcapFile` reads and writes classic pcap (Ethernet or raw IP; not pcapng). The page sets `ScrollViewer.CanContentScroll="False"` to opt out of the navigation view's outer scroll viewer: otherwise the grid gets infinite height and realizes every row.

## Updates

`UpdateService` reads the latest GitHub release (`tag_name`, `html_url` and the `IPSwitch.exe` / `IPSwitch.exe.sha256` assets). `SelfUpdater` installs it only when the user clicks *Update now*:

1. Downloads the executable next to the current one (`IPSwitch.exe.download`, same volume).
2. Verifies its SHA-256 against the release checksum; on mismatch it is deleted and nothing changes.
3. Renames the running executable to `IPSwitch.exe.old` (Windows allows renaming, not overwriting, a running file) and moves the download into place; on failure the original name is restored.
4. Releases the single-instance mutex and pipe, starts the new executable (it inherits the elevation) and exits. The new process deletes the `.old` file and, because `AppSettings.LastRunVersion` changed, says it was updated.

`IPSWITCH_UPDATE_FEED` points the check to another URL to test the whole flow locally. Copies running with `IPSWITCH_DATA_DIR` do not touch the startup task.

## Feedback

*Settings → About* has a single **Report a bug or suggest an improvement** button (`IssueReporter`). It opens the GitHub issue chooser, where the user picks the category (bug, feature request, documentation, question; each form applies its label), and copies a one-line summary (app version, Windows version, language — never network data) to the clipboard to paste into the form.
