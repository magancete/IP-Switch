using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace IPSwitch.Services
{
    /// <summary>
    /// Live capture of the IPv4 packets of one local address, with what Windows ships: a raw socket in "receive all"
    /// mode (<c>SIO_RCVALL</c>). It needs administrator rights but no capture driver.
    /// </summary>
    /// <remarks>
    /// Limits of the technique: packets start at the IP header (no Ethernet frame, so no ARP, MAC addresses or VLAN
    /// tags), only IPv4, one address per capture, and Windows may not deliver every outgoing packet. Packets are
    /// queued by a background thread; the page drains <see cref="Packets"/> on a timer.
    /// </remarks>
    public sealed class PacketCapture : IDisposable
    {
        private readonly Socket _socket;
        private readonly Thread _thread;
        private volatile bool _stopped;

        private PacketCapture(Socket socket)
        {
            _socket = socket;
            _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "PacketCapture" };
            _thread.Start();
        }

        /// <summary>Packets captured and not yet taken by the consumer: bytes from the IP header and capture time.</summary>
        public ConcurrentQueue<(byte[] Data, DateTime Time)> Packets { get; } = new();

        /// <summary>Starts capturing on a local IPv4 address.</summary>
        /// <param name="localAddress">Address of the adapter to listen on.</param>
        /// <returns>The running capture.</returns>
        /// <exception cref="SocketException">Not running as administrator, or the address is not usable.</exception>
        public static PacketCapture Start(IPAddress localAddress)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.IP);
            try
            {
                socket.ReceiveBufferSize = 4 * 1024 * 1024;
                socket.Bind(new IPEndPoint(localAddress, 0));
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.HeaderIncluded, true);
                socket.IOControl(IOControlCode.ReceiveAll, BitConverter.GetBytes(1), new byte[4]);
                return new PacketCapture(socket);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        private void ReceiveLoop()
        {
            byte[] buffer = new byte[65536];
            while (!_stopped)
            {
                try
                {
                    int length = _socket.Receive(buffer);
                    if (length <= 0) continue;

                    byte[] data = new byte[length];
                    Buffer.BlockCopy(buffer, 0, data, 0, length);
                    Packets.Enqueue((data, DateTime.Now));
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    // Closing the socket is how the capture is stopped; a real error ends it too
                    return;
                }
            }
        }

        /// <summary>Stops the capture.</summary>
        public void Dispose()
        {
            _stopped = true;
            _socket.Dispose();
        }
    }

    /// <summary>
    /// Reads and writes captures in the classic <c>.pcap</c> format, the one every analyzer (Wireshark, tcpdump) opens.
    /// </summary>
    public static class PcapFile
    {
        private const uint Magic = 0xA1B2C3D4, MagicNanoseconds = 0xA1B23C4D;
        private static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Writes packets that share a link type.</summary>
        /// <param name="stream">Destination.</param>
        /// <param name="packets">Packets, in order.</param>
        /// <param name="linkType">pcap link type of the packets.</param>
        public static void Write(Stream stream, IEnumerable<CapturedPacket> packets, int linkType)
        {
            var writer = new BinaryWriter(stream);
            writer.Write(Magic);
            writer.Write((ushort)2);
            writer.Write((ushort)4);
            writer.Write(0);
            writer.Write(0u);
            writer.Write(65535u);
            writer.Write((uint)linkType);

            foreach (var packet in packets)
            {
                long ticks = (packet.Time.ToUniversalTime() - Epoch).Ticks;
                writer.Write((uint)(ticks / TimeSpan.TicksPerSecond));
                writer.Write((uint)(ticks % TimeSpan.TicksPerSecond / 10));
                writer.Write((uint)packet.Data.Length);
                writer.Write((uint)packet.Data.Length);
                writer.Write(packet.Data);
            }
            writer.Flush();
        }

        /// <summary>Reads a capture file.</summary>
        /// <param name="stream">Source.</param>
        /// <param name="maximum">Packets to read at most.</param>
        /// <returns>
        /// The packets, or <see langword="null"/> if the file is not a classic pcap of Ethernet or raw IP packets
        /// (pcapng, for instance).
        /// </returns>
        public static List<CapturedPacket>? Read(Stream stream, int maximum)
        {
            var reader = new BinaryReader(stream);
            try
            {
                uint magic = reader.ReadUInt32();
                bool swapped = magic is 0xD4C3B2A1 or 0x4D3CB2A1;
                if (swapped) magic = Swap(magic);
                if (magic != Magic && magic != MagicNanoseconds) return null;

                uint Next() => swapped ? Swap(reader.ReadUInt32()) : reader.ReadUInt32();
                reader.ReadBytes(16);
                int linkType = (int)Next();
                if (linkType != PacketParser.LinkEthernet && linkType != PacketParser.LinkRawIp) return null;

                long fractionTicks = magic == MagicNanoseconds ? 1 : 10 * 100;
                var packets = new List<CapturedPacket>();
                while (packets.Count < maximum && stream.Position + 16 <= stream.Length)
                {
                    uint seconds = Next(), fraction = Next(), length = Next();
                    Next();
                    if (length > 262144 || stream.Position + length > stream.Length) break;

                    var time = Epoch.AddSeconds(seconds).AddTicks(fraction * fractionTicks / 100).ToLocalTime();
                    var packet = PacketParser.Parse(reader.ReadBytes((int)length), linkType, time);
                    packet.Number = packets.Count + 1;
                    packets.Add(packet);
                }
                return packets;
            }
            catch (EndOfStreamException)
            {
                return null;
            }
        }

        private static uint Swap(uint value) =>
            (value >> 24) | ((value >> 8) & 0xFF00) | ((value << 8) & 0xFF0000) | (value << 24);
    }
}
