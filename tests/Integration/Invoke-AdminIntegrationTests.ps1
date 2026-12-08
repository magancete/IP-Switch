<#
.SYNOPSIS
    IP Switch integration tests that change the real network (administrator required).

.DESCRIPTION
    Loads IPSwitch.exe itself into Windows PowerShell 5.1 (.NET Framework) and runs its real code
    against ONE test adapter, verifying the result with the Windows networking cmdlets:

      - Applying a static profile (IP + secondary IP + DNS) and DHCP through netsh.
      - Capturing the current configuration (basis of "save as profile" and of the rollback).
      - Connectivity check (unreachable / reachable host).
      - Automatic rollback when there is no connectivity (ProfileApplier).
      - Disabling, listing as disabled, enabling and restarting the adapter.
      - Startup scheduled task: elevated, no time limit, battery-proof (only if the user does not already have one).
      - Command line: --apply with exit codes 0 / 2.
      - Global hotkey registration and WLAN query.
      - Static routes (Routes tab): add active and persistent routes, read them back and delete them.
      - Packet capture (Capture tab): raw-socket capture of a ping to the gateway, saved and re-read as .pcap.

    WARNING: it temporarily changes the configuration of the given adapter (if it is the active
    connection, the computer is offline for 1-2 minutes). At the start it captures its configuration
    (IP and DNS, static or automatic) and at the end it ALWAYS leaves it enabled with that same
    configuration. It also writes a readable copy to "<Log>.original-config.txt" in case it has to be
    restored by hand.

    Application data (profiles and settings) goes to an isolated "<Log folder>\it-data" folder through
    IPSWITCH_DATA_DIR, so the user's real profiles in %AppData%\IPSwitch are never touched.

.PARAMETER Exe
    Path of IPSwitch.exe (preferably a copy in a test folder).

.PARAMETER Adapter
    Name of the test adapter.

.PARAMETER VlanAdapter
    Optional adapter whose driver has the "VLAN ID" property, to test changing the VLAN (it is set to 123 and
    back to its original value). It can be a virtual adapter (e.g. "VMware Network Adapter VMnet1"); leave it
    empty to skip the VLAN tests.

.PARAMETER Log
    File the results are written to (PASS/FAIL per test).

.EXAMPLE
    Start-Process powershell.exe -Verb RunAs -Wait -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File .\tests\Integration\Invoke-AdminIntegrationTests.ps1 -Exe C:\Temp\ipswitch-test\IPSwitch.exe -Adapter "VMware Network Adapter VMnet1" -Log C:\Temp\ipswitch-test\it.log'
#>
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Adapter,
    [Parameter(Mandatory)][string]$Log,
    [string]$VlanAdapter = ''
)

$ErrorActionPreference = 'Stop'
$results = New-Object System.Collections.Generic.List[string]
$failures = 0

function Write-Result([bool]$ok, [string]$name, [string]$detail = '') {
    $line = '{0}  {1}{2}' -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $name, $(if ($detail) { "  ($detail)" } else { '' })
    $results.Add($line)
    if (-not $ok) { $script:failures++ }
}

function Wait-Until([scriptblock]$condition, [int]$seconds = 20) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 500 }
    return $false
}

function Get-IPv4([string]$name) { @(Get-NetIPAddress -InterfaceAlias $name -AddressFamily IPv4 -ErrorAction SilentlyContinue | ForEach-Object { $_.IPAddress }) }
function Get-Dhcp([string]$name) { (Get-NetIPInterface -InterfaceAlias $name -AddressFamily IPv4).Dhcp -eq 'Enabled' }
function Get-Dns([string]$name) { @((Get-DnsClientServerAddress -InterfaceAlias $name -AddressFamily IPv4).ServerAddresses) }

function New-Profile([string]$name, [string]$ip = 'DHCP', [string]$mask = 'DHCP', [string]$gateway = 'DHCP',
                     [string]$dns1 = 'DHCP', [string]$dns2 = 'DHCP', [string[]]$secondary = @()) {
    $p = New-Object IPSwitch.Models.IPProfile
    $p.Name = $name; $p.Interface = $Adapter
    $p.IPAddress = $ip; $p.SubnetMask = $mask; $p.Gateway = $gateway
    $p.PrimaryDNS = $dns1; $p.SecondaryDNS = $dns2
    $list = New-Object 'System.Collections.Generic.List[string]'
    foreach ($s in $secondary) { $list.Add($s) }
    $p.SecondaryAddresses = $list
    return $p
}

Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase, System.Web.Extensions
# Compiled "do not keep changes" delegate (script blocks cannot run on thread-pool threads)
Add-Type -TypeDefinition @'
using System.Threading.Tasks;
public static class ItHelper { public static Task<bool> NeverKeep(int seconds) { return Task.FromResult(false); } }
'@

$dhcpProfile = $null
$original = $null
# Isolated data folder: inherited by the CLI child processes and read by AppPaths when the assembly loads
$dataDir = Join-Path (Split-Path -Parent ([IO.Path]::GetFullPath($Log))) 'it-data'
New-Item -ItemType Directory -Force $dataDir | Out-Null
$env:IPSWITCH_DATA_DIR = $dataDir

try {
    $assembly = [System.Reflection.Assembly]::LoadFile($Exe)
    # Dependencies are embedded with Costura: hook its loader before using any type
    $attach = $assembly.GetType('Costura.AssemblyLoader').GetMethods([Reflection.BindingFlags]'Static,Public,NonPublic') |
        Where-Object Name -eq 'Attach' | Select-Object -First 1
    if ($attach.GetParameters().Count -eq 1) { [void]$attach.Invoke($null, @($true)) } else { [void]$attach.Invoke($null, $null) }
    $dhcpProfile = New-Profile 'IT-DHCP'

    # 0. Initial state (saved to restore it exactly at the end)
    $nic = Get-NetAdapter -Name $Adapter
    Write-Result ($nic.Status -eq 'Up') 'Adapter present and up' $nic.InterfaceDescription
    $original = [IPSwitch.Services.NetworkService]::CaptureCurrentConfig($Adapter)
    Write-Result ($null -ne $original) 'CaptureCurrentConfig (initial)' $(if ($original) {
        "ip={0} mask={1} gw={2} dns={3},{4}" -f $original.IPAddress, $original.SubnetMask, $original.Gateway, $original.PrimaryDNS, $original.SecondaryDNS } else { 'null' })
    # Readable copy in case it has to be restored by hand
    $backup = "$Log.original-config.txt"
    @("Adapter: $Adapter", "IP: $($original.IPAddress)", "Mask: $($original.SubnetMask)", "Gateway: $($original.Gateway)",
      "DNS1: $($original.PrimaryDNS)", "DNS2: $($original.SecondaryDNS)") | Set-Content $backup -Encoding UTF8

    # 1. Static profile with secondary IP and DNS
    $static = New-Profile 'IT-Static' '192.168.250.10' '255.255.255.0' 'DHCP' '1.1.1.1' '9.9.9.9' @('192.168.251.10/24')
    Write-Result $static.IsValid 'Static profile is valid'
    $r = [IPSwitch.Services.NetworkService]::ApplyProfile($static).GetAwaiter().GetResult()
    Write-Result $r.Success 'ApplyProfile static' $r.Message
    $ok = Wait-Until { (Get-IPv4 $Adapter) -contains '192.168.250.10' -and (Get-IPv4 $Adapter) -contains '192.168.251.10' }
    Write-Result $ok 'Static: primary and secondary IPs set' ((Get-IPv4 $Adapter) -join ', ')
    Write-Result (-not (Get-Dhcp $Adapter)) 'Static: DHCP disabled'
    $dns = Get-Dns $Adapter
    Write-Result ($dns[0] -eq '1.1.1.1' -and $dns[1] -eq '9.9.9.9') 'Static: DNS servers in order' ($dns -join ', ')

    # 2. Capture of the static configuration
    $captured = [IPSwitch.Services.NetworkService]::CaptureCurrentConfig($Adapter)
    $okCapture = $captured.IPAddress -eq '192.168.250.10' -and $captured.SubnetMask -eq '255.255.255.0' -and
                 ($captured.SecondaryAddresses -contains '192.168.251.10/24') -and $captured.PrimaryDNS -eq '1.1.1.1' -and $captured.SecondaryDNS -eq '9.9.9.9'
    Write-Result $okCapture 'CaptureCurrentConfig (static)' ("{0} {1} sec={2} dns={3},{4}" -f $captured.IPAddress, $captured.SubnetMask, ($captured.SecondaryAddresses -join ';'), $captured.PrimaryDNS, $captured.SecondaryDNS)

    # 2b. Additional gateways (as in the Windows advanced TCP/IP settings)
    $gw = New-Profile 'IT-Gateways' '192.168.250.10' '255.255.255.0' '192.168.250.1'
    $gw.GatewayMetric = 5
    $gwList = New-Object 'System.Collections.Generic.List[string]'
    $gwList.Add('192.168.250.2 30'); $gwList.Add('192.168.250.3')
    $gw.AdditionalGateways = $gwList
    Write-Result $gw.IsValid 'Gateways profile is valid'
    $r = [IPSwitch.Services.NetworkService]::ApplyProfile($gw).GetAwaiter().GetResult()
    Write-Result $r.Success 'ApplyProfile with additional gateways' $r.Message
    $hops = { @(Get-NetRoute -InterfaceAlias $Adapter -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | ForEach-Object { $_.NextHop }) }
    $ok = Wait-Until { $h = & $hops; $h -contains '192.168.250.1' -and $h -contains '192.168.250.2' -and $h -contains '192.168.250.3' }
    Write-Result $ok 'Gateways: three default routes' ((& $hops) -join ', ')
    $captured = [IPSwitch.Services.NetworkService]::CaptureCurrentConfig($Adapter)
    $okCapture = $captured.Gateway -eq '192.168.250.1' -and $captured.GatewayMetric -eq 5 -and
                 ($captured.AdditionalGateways -contains '192.168.250.2 30') -and ($captured.AdditionalGateways -contains '192.168.250.3 5')
    Write-Result $okCapture 'CaptureCurrentConfig (gateways)' ("gw={0} metric={1} extra={2}" -f $captured.Gateway, $captured.GatewayMetric, ($captured.AdditionalGateways -join ';'))

    # 3. Back to DHCP
    $r = [IPSwitch.Services.NetworkService]::ApplyProfile($dhcpProfile).GetAwaiter().GetResult()
    Write-Result $r.Success 'ApplyProfile DHCP' $r.Message
    Write-Result (Wait-Until { Get-Dhcp $Adapter }) 'DHCP: enabled again'
    Write-Result (Wait-Until { (Get-IPv4 $Adapter) -notcontains '192.168.251.10' }) 'DHCP: secondary IP removed'
    Write-Result ((Get-Dns $Adapter).Count -eq 0 -or -not ((Get-Dns $Adapter) -contains '9.9.9.9')) 'DHCP: static DNS removed'

    # 4. Connectivity
    $unreachable = New-Profile 'IT-NoGw' '192.168.250.10' '255.255.255.0' '192.168.250.254'
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $reach = [IPSwitch.Services.NetworkService]::WaitForConnectivityAsync($unreachable, '', [TimeSpan]::FromSeconds(4)).GetAwaiter().GetResult()
    Write-Result (-not $reach) 'WaitForConnectivity: unreachable gateway -> false' ("{0:N1}s" -f $sw.Elapsed.TotalSeconds)
    $reach = [IPSwitch.Services.NetworkService]::WaitForConnectivityAsync($unreachable, '127.0.0.1', [TimeSpan]::FromSeconds(4)).GetAwaiter().GetResult()
    Write-Result $reach 'WaitForConnectivity: custom host 127.0.0.1 -> true'

    # 5. Automatic rollback: profile without connectivity and the user does not confirm
    $settings = New-Object IPSwitch.Models.AppSettings
    $settings.VerifyConnectivity = $true
    $settings.VerifyHost = ''
    $settings.RevertTimeoutSeconds = 5
    $neverKeep = [Delegate]::CreateDelegate([Func[int, System.Threading.Tasks.Task[bool]]], [ItHelper].GetMethod('NeverKeep'))
    $outcome = [IPSwitch.Services.ProfileApplier]::ApplyAsync($unreachable, $settings, $neverKeep).GetAwaiter().GetResult()
    Write-Result ($outcome.Item1.ToString() -eq 'RolledBack') 'ProfileApplier: rolls back without connectivity' ("{0} {1}" -f $outcome.Item1, $outcome.Item2)
    Write-Result (Wait-Until { Get-Dhcp $Adapter }) 'Rollback restored DHCP'

    # 6. Disable / enable / restart
    $r = [IPSwitch.Services.AdapterService]::SetEnabledAsync($Adapter, $false).GetAwaiter().GetResult()
    Write-Result $r.Success 'Disable adapter' $r.Message
    Write-Result (Wait-Until { (Get-NetAdapter -Name $Adapter).Status -eq 'Disabled' }) 'Adapter reported Disabled by Windows'
    $disabled = [IPSwitch.Services.AdapterService]::GetDisabledAdapters() | ForEach-Object { $_.Name }
    Write-Result ($disabled -contains $Adapter) 'GetDisabledAdapters lists it (WMI)' ($disabled -join ', ')
    $r = [IPSwitch.Services.AdapterService]::SetEnabledAsync($Adapter, $true).GetAwaiter().GetResult()
    Write-Result $r.Success 'Enable adapter' $r.Message
    Write-Result (Wait-Until { (Get-NetAdapter -Name $Adapter).Status -eq 'Up' } 30) 'Adapter back Up'
    $r = [IPSwitch.Services.NetworkService]::RestartAdapterAsync($Adapter).GetAwaiter().GetResult()
    Write-Result $r.Success 'Restart adapter' $r.Message
    Write-Result (Wait-Until { (Get-NetAdapter -Name $Adapter).Status -eq 'Up' } 30) 'Adapter Up after restart'

    # 7. Startup task (left untouched if the user already has one)
    if ([IPSwitch.Services.StartupService]::IsEnabled()) {
        Write-Result $true 'Startup task' 'SKIPPED: an IPSwitch task already exists'
    } else {
        $r = [IPSwitch.Services.StartupService]::SetEnabled($true)
        Write-Result $r.Success 'Startup task created' $r.Message
        $xml = [xml](schtasks /Query /TN IPSwitch /XML | Out-String)
        $runLevel = $xml.Task.Principals.Principal.RunLevel
        $arguments = $xml.Task.Actions.Exec.Arguments
        Write-Result ($runLevel -eq 'HighestAvailable' -and $arguments -match '--minimized') 'Startup task: elevated, --minimized' "$runLevel $arguments"
        $settings = $xml.Task.Settings
        $ok = $settings.ExecutionTimeLimit -eq 'PT0S' -and $settings.DisallowStartIfOnBatteries -eq 'false' -and
              $settings.StopIfGoingOnBatteries -eq 'false' -and $xml.Task.Triggers.LogonTrigger.Enabled -eq 'true'
        Write-Result $ok 'Startup task: no time limit, runs on battery, logon trigger' ("limit={0} battery={1}" -f $settings.ExecutionTimeLimit, $settings.DisallowStartIfOnBatteries)
        Write-Result ([IPSwitch.Services.StartupService]::GetTaskExecutable() -eq [IPSwitch.Services.AppPaths]::ExecutablePath) 'Startup task: points to this executable'
        $r = [IPSwitch.Services.StartupService]::SetEnabled($false)
        Write-Result ($r.Success -and -not [IPSwitch.Services.StartupService]::IsEnabled()) 'Startup task removed' $r.Message
    }

    # 8. Command line
    $dataFile = Join-Path $dataDir 'profiles.json'
    $serializer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
    $existing = if (Test-Path $dataFile) { [System.Collections.ArrayList]$serializer.DeserializeObject((Get-Content $dataFile -Raw)) } else { New-Object System.Collections.ArrayList }
    $existing = [System.Collections.ArrayList]@($existing | Where-Object { $_['Name'] -notlike 'IT-CLI-*' })
    foreach ($p in @(
        @{ Name = 'IT-CLI-Static'; IPAddress = '192.168.250.20'; SubnetMask = '255.255.255.0'; Gateway = 'DHCP'; PrimaryDNS = 'DHCP'; SecondaryDNS = 'DHCP'; Interface = $Adapter },
        @{ Name = 'IT-CLI-DHCP'; IPAddress = 'DHCP'; SubnetMask = 'DHCP'; Gateway = 'DHCP'; PrimaryDNS = 'DHCP'; SecondaryDNS = 'DHCP'; Interface = $Adapter })) { [void]$existing.Add($p) }
    New-Item -ItemType Directory -Force (Split-Path $dataFile) | Out-Null
    Set-Content -Path $dataFile -Value $serializer.Serialize($existing) -Encoding UTF8

    $cli = Start-Process $Exe -ArgumentList '--apply "IT-CLI-Static"' -Wait -PassThru
    Write-Result ($cli.ExitCode -eq 0) 'CLI --apply static: exit 0' "exit $($cli.ExitCode)"
    Write-Result (Wait-Until { (Get-IPv4 $Adapter) -contains '192.168.250.20' }) 'CLI static IP applied'
    $cli = Start-Process $Exe -ArgumentList '--apply "it-cli-dhcp"' -Wait -PassThru
    Write-Result ($cli.ExitCode -eq 0) 'CLI --apply (case-insensitive) DHCP: exit 0' "exit $($cli.ExitCode)"
    Write-Result (Wait-Until { Get-Dhcp $Adapter }) 'CLI DHCP applied'
    $cli = Start-Process $Exe -ArgumentList '--apply "IT-Does-Not-Exist"' -Wait -PassThru
    Write-Result ($cli.ExitCode -eq 2) 'CLI unknown profile: exit 2' "exit $($cli.ExitCode)"

    # 8b. VLAN through the driver's "VLAN ID" property (optional, on its own adapter)
    if ($VlanAdapter) {
        $info = [IPSwitch.Services.VlanService]::Get($VlanAdapter)
        Write-Result ($null -ne $info) 'VLAN: adapter supports it' $(if ($info) { "current=$($info.Current) range=$($info.Minimum)-$($info.Maximum)" } else { 'no VLAN ID property' })
        if ($info) {
            $originalVlan = $info.Current
            try {
                $r = [IPSwitch.Services.VlanService]::Set($VlanAdapter, 123)
                Write-Result $r.Success 'VLAN: set to 123' $r.Message
                $now = (Get-NetAdapterAdvancedProperty -Name $VlanAdapter -RegistryKeyword VlanID).RegistryValue -join ''
                Write-Result ($now -eq '123') 'VLAN: Windows reports 123' "RegistryValue=$now"
                Write-Result ([IPSwitch.Services.VlanService]::Get($VlanAdapter).Current -eq 123) 'VLAN: VlanService reads 123'
                $r = [IPSwitch.Services.VlanService]::Set($VlanAdapter, 5000)
                Write-Result (-not $r.Success) 'VLAN: rejects 5000' $r.Message
            }
            finally {
                $r = [IPSwitch.Services.VlanService]::Set($VlanAdapter, $originalVlan)
                Write-Result ($r.Success -and [IPSwitch.Services.VlanService]::Get($VlanAdapter).Current -eq $originalVlan) 'VLAN: original value restored' "back to $originalVlan"
            }
        }
    }

    # 8c. Routes and packet capture (they need the adapter's gateway: after the CLI tests it is on DHCP, so wait for a lease)
    $getGateway = { @(Get-NetRoute -InterfaceAlias $Adapter -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
        Sort-Object RouteMetric | ForEach-Object { $_.NextHop } | Where-Object { $_ -ne '0.0.0.0' }) | Select-Object -First 1 }
    [void](Wait-Until { $null -ne (& $getGateway) -and @(Get-IPv4 $Adapter | Where-Object { $_ -notlike '169.254.*' }).Count -gt 0 } 45)
    $gateway = @(Get-NetRoute -InterfaceAlias $Adapter -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
        Sort-Object RouteMetric | ForEach-Object { $_.NextHop } | Where-Object { $_ -ne '0.0.0.0' }) | Select-Object -First 1
    $localIp = Get-IPv4 $Adapter | Where-Object { $_ -notlike '169.254.*' } | Select-Object -First 1
    if (-not $gateway -or -not $localIp) {
        Write-Result $false 'Routes and capture: adapter has an IPv4 address and a gateway' "ip=$localIp gw=$gateway"
    } else {
        $testRoutes = @(@{ Prefix = '198.51.100.0/24'; Persistent = $false }, @{ Prefix = '198.51.101.0/24'; Persistent = $true })
        # Leftovers of an interrupted run would make the additions fail
        foreach ($t in $testRoutes) {
            foreach ($store in 'ActiveStore', 'PersistentStore') {
                Remove-NetRoute -DestinationPrefix $t.Prefix -PolicyStore $store -Confirm:$false -ErrorAction SilentlyContinue
            }
        }
        try {
            foreach ($t in $testRoutes) {
                $kind = $(if ($t.Persistent) { 'persistent' } else { 'active' })
                $r = [IPSwitch.Services.RouteService]::AddAsync($t.Prefix, $gateway, $Adapter, 7, $t.Persistent).GetAwaiter().GetResult()
                Write-Result $r.Success "Routes: add $kind $($t.Prefix) via $gateway" $r.Message
                $store = $(if ($t.Persistent) { 'PersistentStore' } else { 'ActiveStore' })
                $seen = @(Get-NetRoute -DestinationPrefix $t.Prefix -InterfaceAlias $Adapter -PolicyStore $store -ErrorAction SilentlyContinue)
                Write-Result ($seen.Count -gt 0 -and $seen[0].NextHop -eq $gateway) "Routes: Windows has the $kind route" (($seen | ForEach-Object { "$($_.NextHop) m=$($_.RouteMetric)" }) -join '; ')
                $entry = [IPSwitch.Services.RouteService]::GetRoutes() | Where-Object { $_.Destination -eq $t.Prefix -and $_.Interface -eq $Adapter } | Select-Object -First 1
                Write-Result ($null -ne $entry -and $entry.Gateway -eq $gateway -and $entry.IsPersistent -eq $t.Persistent -and -not $entry.IsSystem) "Routes: RouteService lists the $kind route" $(if ($entry) { "gw=$($entry.Gateway) metric=$($entry.Metric) persistent=$($entry.IsPersistent)" } else { 'not listed' })
                if ($entry) {
                    $r = [IPSwitch.Services.RouteService]::DeleteAsync($entry).GetAwaiter().GetResult()
                    $gone = Wait-Until { @(Get-NetRoute -DestinationPrefix $t.Prefix -InterfaceAlias $Adapter -ErrorAction SilentlyContinue).Count -eq 0 -and
                        @(Get-NetRoute -DestinationPrefix $t.Prefix -InterfaceAlias $Adapter -PolicyStore PersistentStore -ErrorAction SilentlyContinue).Count -eq 0 } 10
                    Write-Result ($r.Success -and $gone) "Routes: delete the $kind route" $r.Message
                }
            }
        }
        finally {
            foreach ($t in $testRoutes) {
                foreach ($store in 'ActiveStore', 'PersistentStore') {
                    Remove-NetRoute -DestinationPrefix $t.Prefix -PolicyStore $store -Confirm:$false -ErrorAction SilentlyContinue
                }
            }
        }

        $capture = $null
        try {
            $capture = [IPSwitch.Services.PacketCapture]::Start([Net.IPAddress]::Parse($localIp))
            Write-Result $true "Capture: raw socket started on $localIp"
            $pinger = New-Object System.Net.NetworkInformation.Ping
            for ($i = 0; $i -lt 3; $i++) { [void]$pinger.Send($gateway, 1000); Start-Sleep -Milliseconds 300 }
            $pinger.Dispose()
            Start-Sleep -Seconds 1
            $packets = New-Object 'System.Collections.Generic.List[IPSwitch.Services.CapturedPacket]'
            # ToArray instead of TryDequeue: PowerShell cannot pass a ValueTuple by reference
            foreach ($item in $capture.Packets.ToArray()) {
                $packet = [IPSwitch.Services.PacketParser]::Parse($item.Item1, [IPSwitch.Services.PacketParser]::LinkRawIp, $item.Item2)
                $packet.Number = $packets.Count + 1
                $packets.Add($packet)
            }
            $icmp = @($packets | Where-Object { $_.Protocol -eq 'ICMP' -and ($_.Source -eq $gateway -or $_.Destination -eq $gateway) })
            $requests = @($icmp | Where-Object { $_.Info -like 'Echo request*' }).Count
            $replies = @($icmp | Where-Object { $_.Info -like 'Echo reply*' }).Count
            $protocols = ($packets | Group-Object Protocol | Sort-Object Count -Descending | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' '
            Write-Result ($packets.Count -gt 0) 'Capture: packets received' "$($packets.Count) packets: $protocols"
            Write-Result ($replies -ge 3) 'Capture: incoming echo replies from the gateway' "$replies replies"
            # Windows does not always hand outgoing packets to a raw socket: reported, never a failure
            Write-Result $true 'Capture: outgoing echo requests (informative)' "$requests of 3 requests seen"

            $pcap = Join-Path $dataDir 'it-capture.pcap'
            $stream = [IO.File]::Create($pcap)
            try { [IPSwitch.Services.PcapFile]::Write($stream, $packets, [IPSwitch.Services.PacketParser]::LinkRawIp) } finally { $stream.Dispose() }
            $stream = [IO.File]::OpenRead($pcap)
            try { $read = [IPSwitch.Services.PcapFile]::Read($stream, 100000) } finally { $stream.Dispose() }
            Write-Result ($null -ne $read -and $read.Count -eq $packets.Count) 'Capture: saved and re-read as .pcap' "$($read.Count) packets, $((Get-Item $pcap).Length) bytes"
        }
        catch {
            Write-Result $false 'Capture: raw socket capture' $_.Exception.InnerException.Message
        }
        finally {
            if ($capture) { $capture.Dispose() }
        }
    }

    # 9. Global hotkeys and WLAN (no network changes)
    $window = New-Object System.Windows.Window
    $hotkeys = New-Object IPSwitch.Services.HotkeyService($window, [Action[IPSwitch.Models.IPProfile]] { param($p) })
    $hk = New-Profile 'IT-Hotkey'; $hk.Hotkey = 'Ctrl+Alt+Shift+F11'
    $failed = $hotkeys.RegisterAll([IPSwitch.Models.IPProfile[]]@($hk))
    Write-Result ($failed.Count -eq 0) 'HotkeyService registers Ctrl+Alt+Shift+F11'
    $hotkeys.Dispose()
    $ssids = [IPSwitch.Services.WlanApi]::GetConnectedSsids()
    Write-Result $true 'WlanApi.GetConnectedSsids runs' ("{0} connected WiFi adapter(s)" -f $ssids.Count)
}
catch {
    Write-Result $false 'Unexpected exception' $_.Exception.ToString()
}
finally {
    # ALWAYS restore: adapter enabled and with the configuration captured at the start
    netsh interface set interface name="$Adapter" admin=enabled | Out-Null
    [void](Wait-Until { (Get-NetAdapter -Name $Adapter).Status -eq 'Up' } 30)
    $restored = $false
    if ($original) {
        try {
            $r = [IPSwitch.Services.NetworkService]::ApplyProfile($original).GetAwaiter().GetResult()
            $restored = $r.Success
        } catch { $restored = $false }
    }
    if (-not $restored) {
        netsh interface ip set address name="$Adapter" source=dhcp | Out-Null
        netsh interface ip set dns name="$Adapter" source=dhcp | Out-Null
    }
    if ($original) {
        $okRestore = Wait-Until {
            $isDhcp = Get-Dhcp $Adapter
            $dnsNow = Get-Dns $Adapter
            $ipOk = if ($original.IPAddress -eq 'DHCP') { $isDhcp } else { (Get-IPv4 $Adapter) -contains $original.IPAddress }
            $dnsOk = if ($original.PrimaryDNS -eq 'DHCP') { $true } else { $dnsNow.Count -gt 0 -and $dnsNow[0] -eq $original.PrimaryDNS }
            $ipOk -and $dnsOk -and (Get-NetAdapter -Name $Adapter).Status -eq 'Up'
        } 30
        Write-Result $okRestore 'Final state restored to the original configuration' ("dhcp={0} ip={1} dns={2}" -f (Get-Dhcp $Adapter), ((Get-IPv4 $Adapter) -join ','), ((Get-Dns $Adapter) -join ','))
    } else {
        Write-Result ((Get-Dhcp $Adapter) -and (Get-NetAdapter -Name $Adapter).Status -eq 'Up') 'Final state restored (enabled + DHCP)'
    }
    $results.Add(("SUMMARY: {0} passed, {1} failed" -f ($results.Count - $failures), $failures))
    $results | Set-Content -Path $Log -Encoding UTF8
}
exit $failures
