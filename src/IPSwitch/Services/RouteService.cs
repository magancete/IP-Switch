using System.Diagnostics;
using System.Management;
using System.Net;

namespace IPSwitch.Services
{
    /// <summary>An IPv4 route of the Windows routing table.</summary>
    public sealed class RouteEntry
    {
        /// <summary>Destination network as <c>ip/prefix</c> (<c>0.0.0.0/0</c> is the default route).</summary>
        public string Destination { get; set; } = string.Empty;

        /// <summary>Next hop; <c>0.0.0.0</c> means the destination is directly on the link.</summary>
        public string Gateway { get; set; } = string.Empty;

        /// <summary>Name of the adapter the route uses.</summary>
        public string Interface { get; set; } = string.Empty;

        /// <summary>Route metric (lower values win).</summary>
        public int Metric { get; set; }

        /// <summary>Whether the route survives a restart.</summary>
        public bool IsPersistent { get; set; }

        /// <summary>
        /// Whether Windows maintains the route by itself (on-link, loopback, multicast, broadcast): shown only on request.
        /// </summary>
        public bool IsSystem { get; set; }

        /// <summary>Gateway as shown in the table (a localized "on-link" for directly connected destinations).</summary>
        public string GatewayText { get; set; } = string.Empty;
    }

    /// <summary>
    /// Reads the IPv4 routing table and adds or deletes static routes.
    /// </summary>
    /// <remarks>
    /// Reading uses WMI (<c>root\StandardCimv2</c> › <c>MSFT_NetRoute</c>, language-independent, unlike the output of
    /// <c>route print</c>). Changes use <c>netsh interface ipv4 add|delete route</c> and require administrator rights.
    /// Every call queries WMI or runs a process: use a background thread.
    /// </remarks>
    public static class RouteService
    {
        private const string Scope = @"root\StandardCimv2";
        private const int PersistentStore = 0;

        /// <summary>Reads the IPv4 routes: those in use and those saved to survive a restart.</summary>
        /// <returns>Routes ordered by destination and metric; empty if WMI is unavailable.</returns>
        /// <remarks>
        /// <c>MSFT_NetRoute</c> only enumerates the active store unless the <c>PolicyStore</c> operation option asks
        /// for the persistent one (what <c>Get-NetRoute -PolicyStore PersistentStore</c> does), so both are read and
        /// merged: a persistent route is usually in both, and only in the persistent store while its adapter is down.
        /// </remarks>
        public static List<RouteEntry> GetRoutes()
        {
            var routes = new Dictionary<string, RouteEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Read(routes, null);

                var persistent = new EnumerationOptions();
                persistent.Context.Add("PolicyStore", "PersistentStore");
                Read(routes, persistent);
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                Debug.WriteLine($"[RouteService] {ex.Message}");
            }

            return routes.Values
                .OrderBy(r => SortKey(r.Destination))
                .ThenBy(r => r.Metric)
                .ThenBy(r => r.Interface, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>Adds the routes of one store to <paramref name="routes"/>, merging those already there.</summary>
        /// <param name="routes">Routes by destination, next hop and adapter.</param>
        /// <param name="options">Enumeration options (persistent store), or <see langword="null"/> for the active store.</param>
        private static void Read(Dictionary<string, RouteEntry> routes, EnumerationOptions? options)
        {
            const string query = "SELECT DestinationPrefix, NextHop, RouteMetric, InterfaceAlias, Store FROM MSFT_NetRoute WHERE AddressFamily = 2";
            using var searcher = options == null
                ? new ManagementObjectSearcher(Scope, query)
                : new ManagementObjectSearcher(new ManagementScope(Scope), new ObjectQuery(query), options);

            foreach (ManagementObject item in searcher.Get())
            {
                using (item)
                {
                    string destination = item["DestinationPrefix"] as string ?? string.Empty;
                    string gateway = item["NextHop"] as string ?? string.Empty;
                    string alias = item["InterfaceAlias"] as string ?? string.Empty;
                    if (destination.Length == 0) continue;

                    string key = destination + "|" + gateway + "|" + alias;
                    bool isNew = !routes.TryGetValue(key, out var route);
                    if (isNew)
                    {
                        route = new RouteEntry
                        {
                            Destination = destination,
                            Gateway = gateway,
                            Interface = alias,
                            IsSystem = IsSystemRoute(destination, gateway)
                        };
                        routes[key] = route;
                    }

                    // The active store has the metric in use; the persistent one only fills it for routes not active now
                    if ((isNew || options == null) && int.TryParse(item["RouteMetric"]?.ToString(), out int metric)) route!.Metric = metric;
                    if (int.TryParse(item["Store"]?.ToString(), out int store) && store == PersistentStore) route!.IsPersistent = true;
                }
            }
        }

        /// <summary>Adds a static route.</summary>
        /// <param name="destination">Destination as <c>ip/prefix</c> (see <see cref="TryNormalizePrefix"/>).</param>
        /// <param name="gateway">Next hop.</param>
        /// <param name="interfaceName">Adapter name.</param>
        /// <param name="metric">Route metric (1–9999).</param>
        /// <param name="persistent">Whether the route survives a restart.</param>
        /// <returns>The command result.</returns>
        public static Task<CommandResult> AddAsync(string destination, string gateway, string interfaceName, int metric, bool persistent) =>
            NetworkService.RunNetshAsync(BuildAddCommand(destination, gateway, interfaceName, metric, persistent));

        /// <summary>Deletes a route.</summary>
        /// <param name="route">Route to delete.</param>
        /// <returns>The command result.</returns>
        public static Task<CommandResult> DeleteAsync(RouteEntry route) =>
            NetworkService.RunNetshAsync(BuildDeleteCommand(route));

        /// <summary>Builds the <c>netsh</c> arguments that add a route (pure function, testable).</summary>
        /// <param name="destination">Destination as <c>ip/prefix</c>.</param>
        /// <param name="gateway">Next hop.</param>
        /// <param name="interfaceName">Adapter name.</param>
        /// <param name="metric">Route metric.</param>
        /// <param name="persistent">Whether the route survives a restart.</param>
        /// <returns>netsh arguments.</returns>
        public static string BuildAddCommand(string destination, string gateway, string interfaceName, int metric, bool persistent) =>
            $"interface ipv4 add route prefix={destination.Trim()} interface={NetshCommands.QuoteName(interfaceName)} " +
            $"nexthop={gateway.Trim()} metric={Math.Max(1, metric)} store={(persistent ? "persistent" : "active")}";

        /// <summary>Builds the <c>netsh</c> arguments that delete a route (pure function, testable).</summary>
        /// <param name="route">Route to delete.</param>
        /// <returns>netsh arguments.</returns>
        public static string BuildDeleteCommand(RouteEntry route) =>
            $"interface ipv4 delete route prefix={route.Destination.Trim()} interface={NetshCommands.QuoteName(route.Interface)} " +
            $"nexthop={route.Gateway.Trim()} store={(route.IsPersistent ? "persistent" : "active")}";

        /// <summary>
        /// Normalizes a destination typed by the user to the network form <c>ip/prefix</c> (pure function, testable):
        /// <c>10.1.2.3/8</c> becomes <c>10.0.0.0/8</c>; <c>default</c> or <c>0.0.0.0/0</c> is the default route.
        /// </summary>
        /// <param name="text">Destination as <c>ip/prefix</c> or <c>ip mask</c>.</param>
        /// <param name="prefix">Normalized destination.</param>
        /// <returns><see langword="true"/> if the text is valid.</returns>
        public static bool TryNormalizePrefix(string? text, out string prefix)
        {
            prefix = string.Empty;
            string value = (text ?? string.Empty).Trim();
            if (value.Equals("default", StringComparison.OrdinalIgnoreCase) || value == "0.0.0.0/0" || value == "0.0.0.0 0.0.0.0")
            {
                prefix = "0.0.0.0/0";
                return true;
            }

            if (!IpUtils.TryParseAddressWithMask(value, out string address, out string mask) ||
                !IpUtils.TryMaskToPrefix(mask, out int bits))
                return false;

            byte[] a = IPAddress.Parse(address).GetAddressBytes();
            byte[] m = IPAddress.Parse(mask).GetAddressBytes();
            prefix = $"{a[0] & m[0]}.{a[1] & m[1]}.{a[2] & m[2]}.{a[3] & m[3]}/{bits}";
            return true;
        }

        /// <summary>Whether Windows maintains the route by itself (pure function, testable).</summary>
        /// <param name="destination">Destination prefix.</param>
        /// <param name="gateway">Next hop.</param>
        /// <returns><see langword="true"/> for on-link, loopback, multicast and broadcast routes.</returns>
        public static bool IsSystemRoute(string destination, string gateway) =>
            gateway == "0.0.0.0" || gateway.Length == 0 ||
            destination.StartsWith("127.", StringComparison.Ordinal) ||
            destination.StartsWith("224.", StringComparison.Ordinal) ||
            destination.StartsWith("255.", StringComparison.Ordinal);

        /// <summary>Numeric order of a destination (default route first, then by address and prefix length).</summary>
        private static ulong SortKey(string destination)
        {
            string[] parts = destination.Split('/');
            if (!IPAddress.TryParse(parts[0], out var address)) return ulong.MaxValue;

            byte[] b = address.GetAddressBytes();
            ulong ip = ((ulong)b[0] << 24) | ((ulong)b[1] << 16) | ((ulong)b[2] << 8) | b[3];
            int bits = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : 32;
            return (ip << 8) | (uint)bits;
        }
    }
}
