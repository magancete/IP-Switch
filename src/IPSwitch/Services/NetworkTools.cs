using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace IPSwitch.Services
{
    /// <summary>One result line of a network tool (up to four columns).</summary>
    public sealed class ToolRow
    {
        /// <summary>Creates a row.</summary>
        /// <param name="isOk">Whether the line is a success (a reply, an open port…).</param>
        /// <param name="columns">Column texts, in order.</param>
        public ToolRow(bool isOk, params string[] columns)
        {
            IsOk = isOk;
            Col1 = columns.Length > 0 ? columns[0] : string.Empty;
            Col2 = columns.Length > 1 ? columns[1] : string.Empty;
            Col3 = columns.Length > 2 ? columns[2] : string.Empty;
            Col4 = columns.Length > 3 ? columns[3] : string.Empty;
        }

        /// <summary>First column.</summary>
        public string Col1 { get; }

        /// <summary>Second column.</summary>
        public string Col2 { get; }

        /// <summary>Third column.</summary>
        public string Col3 { get; }

        /// <summary>Fourth column.</summary>
        public string Col4 { get; }

        /// <summary>Whether the line is a success.</summary>
        public bool IsOk { get; }

        /// <summary>Order of the row among the results (numeric IP address in the subnet scan).</summary>
        public uint SortKey { get; set; }
    }

    /// <summary>
    /// Diagnostic tools of the Tools page: ping, traceroute, DNS lookup, TCP port check, subnet scan and public IP.
    /// </summary>
    /// <remarks>
    /// Everything uses what .NET Framework and Windows ship (<see cref="Ping"/>, <see cref="Dns"/>,
    /// <see cref="TcpClient"/>, <c>SendARP</c>): no extra dependencies. The methods are asynchronous and report rows
    /// through a callback on the caller's context, so the page stays responsive and can cancel them.
    /// Only <see cref="GetPublicIpAsync"/> contacts an Internet service, and only when the user asks for it.
    /// </remarks>
    public static class NetworkTools
    {
        /// <summary>Largest number of hosts a subnet scan accepts (a /22).</summary>
        public const int MaxScanHosts = 1022;

        /// <summary>Largest number of ports checked in one run.</summary>
        public const int MaxPorts = 1024;

        /// <summary>Service that returns the caller's public IP address as plain text.</summary>
        public const string PublicIpService = "https://api.ipify.org";

        private const int PortTimeoutMs = 1500;

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(uint destinationIp, uint sourceIp, byte[] macAddress, ref int length);

        /// <summary>Pings sent by a ping that is not continuous, as the Windows <c>ping</c> command does.</summary>
        public const int DefaultPingCount = 4;

        /// <summary>Pings a host a number of times or until cancelled.</summary>
        /// <param name="host">Host name or IP address.</param>
        /// <param name="report">Receives a row per attempt: sequence, address, time and status.</param>
        /// <param name="token">Cancels the loop.</param>
        /// <param name="describe">Translates a reply status for the user; the enumeration name if omitted.</param>
        /// <param name="settings">Source address, count, interval, timeout, size, TTL and fragmenting; defaults if omitted.</param>
        /// <returns>Replies received and attempts made.</returns>
        public static async Task<(int Received, int Sent)> PingAsync(string host, Action<ToolRow> report, CancellationToken token,
            Func<IPStatus, string>? describe = null, PingSettings? settings = null)
        {
            describe ??= status => status.ToString();
            settings ??= new PingSettings();
            int sent = 0, received = 0;

            IPAddress destination;
            try
            {
                destination = await IcmpProbe.ResolveAsync(host);
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException)
            {
                report(new ToolRow(false, "1", host, "—", ex.Message));
                return (0, 1);
            }

            while (!token.IsCancellationRequested)
            {
                sent++;
                var reply = await IcmpProbe.SendAsync(destination, settings.Source, settings.TimeoutMs, settings.PacketSize,
                    settings.Ttl, settings.DontFragment);
                bool ok = reply.Status == IPStatus.Success;
                if (ok) received++;
                report(new ToolRow(ok, sent.ToString(), (reply.Address ?? destination).ToString(),
                    ok ? FormatTime(reply.RoundTripMs) : "—", reply.Error ?? describe(reply.Status)));

                if (settings.Count > 0 && sent >= settings.Count) break;
                try { await Task.Delay(Math.Max(0, settings.IntervalMs), token); } catch (TaskCanceledException) { break; }
            }
            return (received, sent);
        }

        /// <summary>Traces the route to a host, one hop per row.</summary>
        /// <param name="host">Host name or IP address.</param>
        /// <param name="report">Receives a row per hop: hop number, address, time and name or status.</param>
        /// <param name="token">Cancels the trace.</param>
        /// <param name="describe">Translates a reply status for the user; the enumeration name if omitted.</param>
        /// <param name="settings">Source address, maximum hops, timeout and name resolution; defaults if omitted.</param>
        /// <returns><see langword="true"/> if the destination answered.</returns>
        public static async Task<bool> TracerouteAsync(string host, Action<ToolRow> report, CancellationToken token,
            Func<IPStatus, string>? describe = null, TraceSettings? settings = null)
        {
            describe ??= status => status.ToString();
            settings ??= new TraceSettings();

            IPAddress destination;
            try
            {
                destination = await IcmpProbe.ResolveAsync(host);
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException)
            {
                report(new ToolRow(false, "1", ex.Message));
                return false;
            }

            for (int ttl = 1; ttl <= settings.MaxHops && !token.IsCancellationRequested; ttl++)
            {
                var watch = Stopwatch.StartNew();
                var reply = await IcmpProbe.SendAsync(destination, settings.Source, settings.TimeoutMs, 32, ttl, true);
                watch.Stop();

                if (reply.Error != null)
                {
                    report(new ToolRow(false, ttl.ToString(), reply.Error));
                    return false;
                }

                bool answered = reply.Address != null && reply.Status is IPStatus.Success or IPStatus.TtlExpired or IPStatus.TimeExceeded;
                string detail = answered ? string.Empty : describe(reply.Status);
                if (answered && settings.ResolveNames) detail = await ResolveNameAsync(reply.Address!);

                report(new ToolRow(answered, ttl.ToString(),
                    answered ? reply.Address!.ToString() : "*",
                    answered ? FormatTime(watch.ElapsedMilliseconds) : "—", detail));

                if (reply.Status == IPStatus.Success) return true;
            }
            return false;
        }

        /// <summary>Host name of an address, or empty if it has none or the lookup takes more than two seconds.</summary>
        private static async Task<string> ResolveNameAsync(IPAddress address)
        {
            try
            {
                var lookup = Dns.GetHostEntryAsync(address);
                if (await Task.WhenAny(lookup, Task.Delay(2000)) != lookup)
                {
                    _ = lookup.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    return string.Empty;
                }
                string name = (await lookup).HostName;
                return name == address.ToString() ? string.Empty : name;
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException)
            {
                return string.Empty;
            }
        }

        /// <summary>Parses a whole number within a range, as typed in the advanced settings (pure function, testable).</summary>
        /// <param name="text">Text typed by the user.</param>
        /// <param name="minimum">Lowest value accepted.</param>
        /// <param name="maximum">Highest value accepted.</param>
        /// <param name="value">Parsed value.</param>
        /// <returns><see langword="true"/> if the text is a number within the range.</returns>
        public static bool TryParseOption(string? text, int minimum, int maximum, out int value) =>
            int.TryParse((text ?? string.Empty).Trim(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out value) && value >= minimum && value <= maximum;

        /// <summary>Formats a round-trip time as <c>12 ms</c>, or <c>&lt;1 ms</c> below one millisecond (pure function, testable).</summary>
        /// <param name="milliseconds">Round-trip time.</param>
        /// <returns>The formatted time.</returns>
        public static string FormatTime(long milliseconds) => milliseconds < 1 ? "<1 ms" : milliseconds + " ms";

        /// <summary>Resolves a host name to its addresses, or an IP address to its host name.</summary>
        /// <param name="query">Host name or IP address.</param>
        /// <param name="report">Receives a row per result: record type and value.</param>
        /// <returns><see langword="true"/> if something was found.</returns>
        public static async Task<bool> ResolveAsync(string query, Action<ToolRow> report)
        {
            try
            {
                if (IPAddress.TryParse(query, out var address))
                {
                    var entry = await Dns.GetHostEntryAsync(address);
                    report(new ToolRow(true, "PTR", entry.HostName));
                    return true;
                }

                var addresses = await Dns.GetHostAddressesAsync(query);
                foreach (var item in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
                    report(new ToolRow(true, item.AddressFamily == AddressFamily.InterNetwork ? "A" : "AAAA", item.ToString()));
                return addresses.Length > 0;
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException)
            {
                report(new ToolRow(false, "—", ex.Message));
                return false;
            }
        }

        /// <summary>Checks whether TCP ports of a host accept connections.</summary>
        /// <param name="host">Host name or IP address.</param>
        /// <param name="ports">Ports to check.</param>
        /// <param name="openText">Text for an open port.</param>
        /// <param name="closedText">Text for a closed or filtered port.</param>
        /// <param name="report">Receives a row per port: port, state and connection time.</param>
        /// <param name="token">Cancels the check.</param>
        /// <returns>Number of open ports.</returns>
        public static async Task<int> CheckPortsAsync(string host, IReadOnlyList<int> ports, string openText, string closedText,
            Action<ToolRow> report, CancellationToken token)
        {
            int open = 0;
            foreach (int port in ports)
            {
                if (token.IsCancellationRequested) break;

                var watch = Stopwatch.StartNew();
                bool isOpen = false;
                using (var client = new TcpClient())
                {
                    try
                    {
                        var connect = client.ConnectAsync(host, port);
                        isOpen = await Task.WhenAny(connect, Task.Delay(PortTimeoutMs)) == connect && client.Connected;
                        // Observe a late failure so it is not reported as an unobserved exception
                        _ = connect.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    }
                    catch (Exception ex) when (ex is SocketException or ArgumentException or ObjectDisposedException)
                    {
                        isOpen = false;
                    }
                }

                watch.Stop();
                if (isOpen) open++;
                report(new ToolRow(isOpen, port.ToString(), isOpen ? openText : closedText,
                    isOpen ? watch.ElapsedMilliseconds + " ms" : "—"));
            }
            return open;
        }

        /// <summary>Finds the devices of a subnet (ping + ARP), reporting each one as soon as it answers.</summary>
        /// <param name="hosts">Addresses to probe (see <see cref="EnumerateHosts"/>).</param>
        /// <param name="report">Receives a row per device found: IP, MAC, host name and latency.</param>
        /// <param name="progress">Receives the number of addresses probed so far.</param>
        /// <param name="token">Cancels the scan.</param>
        /// <returns>Number of devices found.</returns>
        public static async Task<int> ScanAsync(IReadOnlyList<string> hosts, Action<ToolRow> report, Action<int> progress,
            CancellationToken token)
        {
            int found = 0, done = 0;
            using var gate = new SemaphoreSlim(48);

            async Task Probe(string host)
            {
                try { await gate.WaitAsync(token); } catch (OperationCanceledException) { return; }
                try
                {
                    var address = IPAddress.Parse(host);
                    long time = -1;
                    try
                    {
                        using var ping = new Ping();
                        var reply = await ping.SendPingAsync(address, 1000);
                        if (reply.Status == IPStatus.Success) time = reply.RoundtripTime;
                    }
                    catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException)
                    {
                        // Treated as "no reply": ARP below may still find the device
                    }

                    // Devices that block ping still answer ARP on the local network
                    string mac = await Task.Run(() => GetMacAddress(address));
                    if (time < 0 && mac.Length == 0) return;

                    string name = string.Empty;
                    try
                    {
                        var lookup = Dns.GetHostEntryAsync(address);
                        if (await Task.WhenAny(lookup, Task.Delay(1500)) == lookup) name = lookup.Result.HostName;
                        else _ = lookup.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    }
                    catch (Exception ex) when (ex is SocketException or AggregateException)
                    {
                        // No reverse DNS: the name stays empty
                    }

                    if (token.IsCancellationRequested) return;
                    found++;
                    report(new ToolRow(true, host, mac.Length > 0 ? mac : "—", name, time >= 0 ? time + " ms" : "—")
                    {
                        SortKey = ToUInt32(address)
                    });
                }
                finally
                {
                    gate.Release();
                    progress(++done);
                }
            }

            await Task.WhenAll(hosts.Select(Probe));
            return found;
        }

        /// <summary>Asks <see cref="PublicIpService"/> for the public IP address of this connection.</summary>
        /// <returns>The address, or <see langword="null"/> if it could not be obtained.</returns>
        public static async Task<string?> GetPublicIpAsync()
        {
            try
            {
                string text = (await UpdateService.DownloadStringAsync(PublicIpService)).Trim();
                return IPAddress.TryParse(text, out _) ? text : null;
            }
            catch (Exception ex) when (ex is WebException or IOException or InvalidOperationException)
            {
                Debug.WriteLine($"[NetworkTools] {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Lists the usable host addresses of a network given as <c>ip/prefix</c> or <c>ip mask</c> (pure function,
        /// testable). Network and broadcast addresses are skipped.
        /// </summary>
        /// <param name="network">Network, e.g. <c>192.168.1.0/24</c> (any address inside it works).</param>
        /// <param name="hosts">Resulting addresses, in order.</param>
        /// <returns><see langword="false"/> if the text is invalid or the network has more than <see cref="MaxScanHosts"/> hosts.</returns>
        public static bool EnumerateHosts(string? network, out List<string> hosts)
        {
            hosts = new List<string>();
            if (!IpUtils.TryParseAddressWithMask(network, out string address, out string mask) ||
                !IpUtils.TryMaskToPrefix(mask, out int prefix) || prefix > 30)
                return false;

            long count = (1L << (32 - prefix)) - 2;
            if (count > MaxScanHosts) return false;

            uint maskBits = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
            uint first = (ToHostOrder(IPAddress.Parse(address)) & maskBits) + 1;
            for (uint i = 0; i < count; i++)
                hosts.Add(FromHostOrder(first + i));
            return true;
        }

        /// <summary>Parses a port list such as <c>80, 443, 8000-8010</c> (pure function, testable).</summary>
        /// <param name="text">Ports and ranges separated by commas or spaces.</param>
        /// <param name="ports">Distinct ports in ascending order.</param>
        /// <returns><see langword="false"/> if the text is empty, invalid or lists more than <see cref="MaxPorts"/> ports.</returns>
        public static bool TryParsePorts(string? text, out List<int> ports)
        {
            ports = new List<int>();
            var set = new SortedSet<int>();
            foreach (string part in (text ?? string.Empty).Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] range = part.Split('-');
                if (range.Length is < 1 or > 2 ||
                    !int.TryParse(range[0], out int from) || from < 1 || from > 65535)
                    return false;

                int to = from;
                if (range.Length == 2 && (!int.TryParse(range[1], out to) || to < from || to > 65535)) return false;

                for (int port = from; port <= to; port++)
                {
                    set.Add(port);
                    if (set.Count > MaxPorts) return false;
                }
            }

            ports = set.ToList();
            return ports.Count > 0;
        }

        /// <summary>MAC address of a device on the local network (ARP), or empty if it does not answer.</summary>
        private static string GetMacAddress(IPAddress address)
        {
            byte[] mac = new byte[6];
            int length = mac.Length;
            if (SendARP(BitConverter.ToUInt32(address.GetAddressBytes(), 0), 0, mac, ref length) != 0 || length < 6)
                return string.Empty;
            return string.Join(":", mac.Select(b => b.ToString("X2")));
        }

        private static uint ToUInt32(IPAddress address) => ToHostOrder(address);

        private static uint ToHostOrder(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        private static string FromHostOrder(uint value) =>
            $"{value >> 24}.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}";
    }
}
