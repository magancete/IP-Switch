using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace IPSwitch.Services
{
    /// <summary>Advanced settings of a ping (<see cref="NetworkTools.PingAsync"/>).</summary>
    public sealed class PingSettings
    {
        /// <summary>Local IPv4 address to send from, or <see langword="null"/> to let Windows choose.</summary>
        public string? Source { get; set; }

        /// <summary>Pings to send; 0 keeps pinging until cancelled.</summary>
        public int Count { get; set; } = NetworkTools.DefaultPingCount;

        /// <summary>Pause between pings, in milliseconds.</summary>
        public int IntervalMs { get; set; } = 1000;

        /// <summary>Time to wait for each reply, in milliseconds.</summary>
        public int TimeoutMs { get; set; } = 2000;

        /// <summary>Bytes of data in each echo request.</summary>
        public int PacketSize { get; set; } = 32;

        /// <summary>Time to live of the packets (routers they may cross).</summary>
        public int Ttl { get; set; } = 128;

        /// <summary>Forbids routers to fragment the packet (useful to find the path MTU).</summary>
        public bool DontFragment { get; set; }
    }

    /// <summary>Advanced settings of a traceroute (<see cref="NetworkTools.TracerouteAsync"/>).</summary>
    public sealed class TraceSettings
    {
        /// <summary>Local IPv4 address to send from, or <see langword="null"/> to let Windows choose.</summary>
        public string? Source { get; set; }

        /// <summary>Hops after which the trace gives up.</summary>
        public int MaxHops { get; set; } = 30;

        /// <summary>Time to wait for each hop, in milliseconds.</summary>
        public int TimeoutMs { get; set; } = 2000;

        /// <summary>Whether the host name of every hop is looked up (slower).</summary>
        public bool ResolveNames { get; set; }
    }

    /// <summary>Outcome of one ICMP echo request.</summary>
    public sealed class ProbeResult
    {
        /// <summary>Status of the reply.</summary>
        public IPStatus Status { get; set; } = IPStatus.Unknown;

        /// <summary>Address that answered (the destination, or a router when the TTL expired).</summary>
        public IPAddress? Address { get; set; }

        /// <summary>Round-trip time in milliseconds.</summary>
        public long RoundTripMs { get; set; }

        /// <summary>System message when the request could not be sent at all (e.g. the source address is not usable).</summary>
        public string? Error { get; set; }
    }

    /// <summary>
    /// ICMP echo with a selectable source address. <see cref="Ping"/> cannot choose the address it sends from, so IPv4
    /// requests go through <c>IcmpSendEcho2Ex</c> (the API behind <c>ping -S</c>); IPv6 targets fall back to
    /// <see cref="Ping"/>, where the source is chosen by Windows.
    /// </summary>
    public static class IcmpProbe
    {
        private const byte DontFragmentFlag = 0x2;
        private const int FirstIpStatus = 11000, LastIpStatus = 11050;

        [StructLayout(LayoutKind.Sequential)]
        private struct IpOptionInformation
        {
            public byte Ttl;
            public byte Tos;
            public byte Flags;
            public byte OptionsSize;
            public IntPtr OptionsData;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern IntPtr IcmpCreateFile();

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern bool IcmpCloseHandle(IntPtr handle);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint IcmpSendEcho2Ex(IntPtr handle, IntPtr eventHandle, IntPtr apcRoutine, IntPtr apcContext,
            uint sourceAddress, uint destinationAddress, byte[] requestData, ushort requestSize,
            ref IpOptionInformation options, IntPtr replyBuffer, uint replySize, uint timeout);

        /// <summary>Resolves a host to the address to probe, preferring IPv4 (the only family that supports a source).</summary>
        /// <param name="host">Host name or IP address.</param>
        /// <returns>The address.</returns>
        /// <exception cref="SocketException">The name cannot be resolved.</exception>
        public static async Task<IPAddress> ResolveAsync(string host)
        {
            if (IPAddress.TryParse(host, out var literal)) return literal;

            var addresses = await Dns.GetHostAddressesAsync(host);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault()
                ?? throw new SocketException((int)SocketError.HostNotFound);
        }

        /// <summary>Sends one echo request and waits for its reply (on the thread pool: the native call blocks).</summary>
        /// <param name="destination">Address to probe.</param>
        /// <param name="source">Local IPv4 address to send from, or <see langword="null"/>.</param>
        /// <param name="timeoutMs">Time to wait for the reply.</param>
        /// <param name="packetSize">Bytes of data.</param>
        /// <param name="ttl">Time to live.</param>
        /// <param name="dontFragment">Whether fragmenting is forbidden.</param>
        /// <returns>The outcome; never throws for network errors.</returns>
        public static Task<ProbeResult> SendAsync(IPAddress destination, string? source, int timeoutMs, int packetSize, int ttl, bool dontFragment)
        {
            byte[] data = new byte[Math.Max(0, Math.Min(packetSize, 65500))];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)('a' + i % 23);

            if (destination.AddressFamily != AddressFamily.InterNetwork)
                return SendManagedAsync(destination, timeoutMs, data, ttl, dontFragment);

            uint sourceBits = 0;
            if (!string.IsNullOrWhiteSpace(source) && IPAddress.TryParse(source, out var sourceAddress) &&
                sourceAddress.AddressFamily == AddressFamily.InterNetwork)
                sourceBits = BitConverter.ToUInt32(sourceAddress.GetAddressBytes(), 0);

            uint destinationBits = BitConverter.ToUInt32(destination.GetAddressBytes(), 0);
            return Task.Run(() => SendNative(sourceBits, destinationBits, timeoutMs, data, ttl, dontFragment));
        }

        private static ProbeResult SendNative(uint source, uint destination, int timeoutMs, byte[] data, int ttl, bool dontFragment)
        {
            IntPtr handle = IcmpCreateFile();
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                return new ProbeResult { Error = new Win32Exception(Marshal.GetLastWin32Error()).Message };

            // Room for ICMP_ECHO_REPLY, the echoed data, an ICMP error (8 bytes) and an IO_STATUS_BLOCK
            int replySize = data.Length + 128;
            IntPtr reply = Marshal.AllocHGlobal(replySize);
            try
            {
                var options = new IpOptionInformation
                {
                    Ttl = (byte)Math.Max(1, Math.Min(ttl, 255)),
                    Flags = dontFragment ? DontFragmentFlag : (byte)0
                };
                uint replies = IcmpSendEcho2Ex(handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, source, destination,
                    data, (ushort)data.Length, ref options, reply, (uint)replySize, (uint)timeoutMs);

                if (replies == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    return error is >= FirstIpStatus and <= LastIpStatus
                        ? new ProbeResult { Status = (IPStatus)error }
                        : new ProbeResult { Error = new Win32Exception(error).Message };
                }

                // ICMP_ECHO_REPLY starts with Address, Status and RoundTripTime (4 bytes each)
                return new ProbeResult
                {
                    Address = new IPAddress(BitConverter.GetBytes(Marshal.ReadInt32(reply, 0))),
                    Status = (IPStatus)Marshal.ReadInt32(reply, 4),
                    RoundTripMs = (uint)Marshal.ReadInt32(reply, 8)
                };
            }
            finally
            {
                Marshal.FreeHGlobal(reply);
                IcmpCloseHandle(handle);
            }
        }

        private static async Task<ProbeResult> SendManagedAsync(IPAddress destination, int timeoutMs, byte[] data, int ttl, bool dontFragment)
        {
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(destination, timeoutMs, data, new PingOptions(Math.Max(1, Math.Min(ttl, 255)), dontFragment));
                return new ProbeResult { Status = reply.Status, Address = reply.Address, RoundTripMs = reply.RoundtripTime };
            }
            catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException or ArgumentException)
            {
                return new ProbeResult { Error = (ex.InnerException ?? ex).Message };
            }
        }
    }
}
