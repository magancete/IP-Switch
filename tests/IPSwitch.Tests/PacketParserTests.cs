using IPSwitch.Services;
using System.IO;
using System.Text;
using Xunit;

namespace IPSwitch.Tests
{
    /// <summary>Tests of the packet dissector, the quick filter and the pcap files (<see cref="PacketParser"/>, <see cref="PcapFile"/>).</summary>
    public class PacketParserTests
    {
        private static readonly DateTime Time = new(2026, 1, 2, 10, 20, 30, 456);

        /// <summary>Builds an IPv4 packet around a transport payload.</summary>
        internal static byte[] IPv4(int protocol, string source, string destination, byte[] payload, int fragmentOffset = 0)
        {
            var packet = new List<byte> { 0x45, 0, 0, 0, 0x12, 0x34, (byte)(0x40 | (fragmentOffset >> 8)), (byte)fragmentOffset, 64, (byte)protocol, 0, 0 };
            packet.AddRange(System.Net.IPAddress.Parse(source).GetAddressBytes());
            packet.AddRange(System.Net.IPAddress.Parse(destination).GetAddressBytes());
            packet.AddRange(payload);
            packet[2] = (byte)(packet.Count >> 8);
            packet[3] = (byte)packet.Count;
            return packet.ToArray();
        }

        internal static byte[] Tcp(int sourcePort, int destinationPort, byte flags, byte[]? payload = null)
        {
            var segment = new List<byte>
            {
                (byte)(sourcePort >> 8), (byte)sourcePort, (byte)(destinationPort >> 8), (byte)destinationPort,
                0, 0, 0, 100, 0, 0, 0, 200, 0x50, flags, 0x20, 0x00, 0, 0, 0, 0
            };
            segment.AddRange(payload ?? Array.Empty<byte>());
            return segment.ToArray();
        }

        internal static byte[] Udp(int sourcePort, int destinationPort, byte[] payload)
        {
            int length = 8 + payload.Length;
            var datagram = new List<byte>
            {
                (byte)(sourcePort >> 8), (byte)sourcePort, (byte)(destinationPort >> 8), (byte)destinationPort,
                (byte)(length >> 8), (byte)length, 0, 0
            };
            datagram.AddRange(payload);
            return datagram.ToArray();
        }

        private static byte[] DnsName(string name)
        {
            var bytes = new List<byte>();
            foreach (string label in name.Split('.'))
            {
                bytes.Add((byte)label.Length);
                bytes.AddRange(Encoding.ASCII.GetBytes(label));
            }
            bytes.Add(0);
            return bytes.ToArray();
        }

        internal static byte[] DnsQuery(string name)
        {
            var message = new List<byte> { 0xAB, 0xCD, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            message.AddRange(DnsName(name));
            message.AddRange(new byte[] { 0, 1, 0, 1 });
            return message.ToArray();
        }

        internal static byte[] DnsResponse(string name, string address)
        {
            var message = new List<byte> { 0xAB, 0xCD, 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0 };
            message.AddRange(DnsName(name));
            message.AddRange(new byte[] { 0, 1, 0, 1 });
            // Answer: pointer to the name at offset 12, type A, class IN, TTL 60, 4 bytes
            message.AddRange(new byte[] { 0xC0, 0x0C, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4 });
            message.AddRange(System.Net.IPAddress.Parse(address).GetAddressBytes());
            return message.ToArray();
        }

        internal static byte[] ClientHello(string serverName)
        {
            byte[] name = Encoding.ASCII.GetBytes(serverName);
            var extension = new List<byte> { 0, 0, 0, (byte)(name.Length + 5), 0, (byte)(name.Length + 3), 0, 0, (byte)name.Length };
            extension.AddRange(name);

            var body = new List<byte> { 3, 3 };
            body.AddRange(new byte[32]);
            body.Add(0);
            body.AddRange(new byte[] { 0, 2, 0x13, 0x01 });
            body.AddRange(new byte[] { 1, 0 });
            body.AddRange(new byte[] { 0, (byte)extension.Count });
            body.AddRange(extension);

            var record = new List<byte> { 22, 3, 1, 0, (byte)(body.Count + 4), 1, 0, 0, (byte)body.Count };
            record.AddRange(body);
            return record.ToArray();
        }

        private static CapturedPacket Parse(byte[] data, int linkType = PacketParser.LinkRawIp) => PacketParser.Parse(data, linkType, Time);

        [Fact]
        public void Parse_TcpSyn()
        {
            var packet = Parse(IPv4(6, "192.168.1.10", "93.184.216.34", Tcp(50123, 443, 0x02)));
            Assert.Equal("TCP", packet.Protocol);
            Assert.Equal("192.168.1.10", packet.Source);
            Assert.Equal("93.184.216.34", packet.Destination);
            Assert.Equal(50123, packet.SourcePort);
            Assert.Equal(443, packet.DestinationPort);
            Assert.Equal("50123 → 443 [SYN] Seq=100 Ack=200 Win=8192 Len=0", packet.Info);
            Assert.Equal("10:20:30.456", packet.TimeText);
        }

        [Fact]
        public void Parse_Http()
        {
            var packet = Parse(IPv4(6, "10.0.0.2", "10.0.0.1", Tcp(50000, 80, 0x18, Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\n\r\n"))));
            Assert.Equal("HTTP", packet.Protocol);
            Assert.Equal("TCP", packet.Transport);
            Assert.Equal("GET /index.html HTTP/1.1", packet.Info);
        }

        [Fact]
        public void Parse_TlsClientHello_ShowsTheServerName()
        {
            var packet = Parse(IPv4(6, "10.0.0.2", "1.2.3.4", Tcp(50000, 443, 0x18, ClientHello("example.com"))));
            Assert.Equal("TLS", packet.Protocol);
            Assert.Equal("Client Hello (SNI=example.com)", packet.Info);
        }

        [Fact]
        public void Parse_DnsQueryAndResponse()
        {
            var query = Parse(IPv4(17, "10.0.0.2", "8.8.8.8", Udp(53000, 53, DnsQuery("www.example.com"))));
            Assert.Equal("DNS", query.Protocol);
            Assert.Equal("UDP", query.Transport);
            Assert.Equal("Query A www.example.com", query.Info);

            var response = Parse(IPv4(17, "8.8.8.8", "10.0.0.2", Udp(53, 53000, DnsResponse("www.example.com", "93.184.216.34"))));
            Assert.Equal("Response A www.example.com → 93.184.216.34", response.Info);
        }

        [Fact]
        public void Parse_IcmpEcho()
        {
            var packet = Parse(IPv4(1, "10.0.0.2", "10.0.0.1", new byte[] { 8, 0, 0, 0, 0, 1, 0, 7, 1, 2, 3, 4 }));
            Assert.Equal("ICMP", packet.Protocol);
            Assert.Equal("Echo request id=1 seq=7", packet.Info);
            Assert.Null(packet.SourcePort);
        }

        [Fact]
        public void Parse_PlainUdpAndFragments()
        {
            var udp = Parse(IPv4(17, "10.0.0.2", "10.0.0.9", Udp(40000, 9999, new byte[5])));
            Assert.Equal("UDP", udp.Protocol);
            Assert.Equal("40000 → 9999 Len=5", udp.Info);

            var fragment = Parse(IPv4(17, "10.0.0.2", "10.0.0.9", new byte[20], fragmentOffset: 185));
            Assert.Equal("IP fragment (offset 1480)", fragment.Info);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(10)]
        [InlineData(22)]
        [InlineData(30)]
        public void Parse_NeverThrowsOnTruncatedPackets(int length)
        {
            byte[] full = IPv4(6, "10.0.0.2", "10.0.0.1", Tcp(1, 2, 0x10));
            var packet = Parse(full.Take(length).ToArray());
            Assert.Contains("runcated", packet.Info);
            Assert.NotNull(PacketParser.Describe(packet));
        }

        [Fact]
        public void Parse_EthernetArpAndIp()
        {
            byte[] arp =
            {
                0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x08, 0x06,
                0, 1, 8, 0, 6, 4, 0, 1, 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 10, 0, 0, 2, 0, 0, 0, 0, 0, 0, 10, 0, 0, 1
            };
            var request = Parse(arp, PacketParser.LinkEthernet);
            Assert.Equal("ARP", request.Protocol);
            Assert.Equal("Who has 10.0.0.1? Tell 10.0.0.2", request.Info);

            byte[] header = { 1, 2, 3, 4, 5, 6, 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x08, 0x00 };
            var ip = Parse(header.Concat(IPv4(1, "10.0.0.2", "10.0.0.1", new byte[] { 0, 0, 0, 0, 0, 1, 0, 7 })).ToArray(), PacketParser.LinkEthernet);
            Assert.Equal("Echo reply id=1 seq=7", ip.Info);
            Assert.Contains("Ethernet: 00:11:22:33:44:55 → 01:02:03:04:05:06", PacketParser.Describe(ip));
        }

        [Fact]
        public void Describe_ListsHeadersAndHexDump()
        {
            var packet = Parse(IPv4(6, "192.168.1.10", "93.184.216.34", Tcp(50123, 443, 0x12)));
            string text = PacketParser.Describe(packet);
            Assert.Contains("IPv4: 192.168.1.10 → 93.184.216.34", text);
            Assert.Contains("TTL 64, protocol 6 (TCP)", text);
            Assert.Contains("Flags [SYN, ACK], window 8192", text);
            Assert.Contains("0000  45 00 00 28 12 34 40 00", text);
        }

        [Fact]
        public void HexDump_ShowsOffsetsBytesAndText()
        {
            string dump = PacketParser.HexDump(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost"));
            string[] lines = dump.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal("0000  47 45 54 20 2F 20 48 54  54 50 2F 31 2E 31 0D 0A  GET / HTTP/1.1..", lines[0]);
            Assert.StartsWith("0010  48 6F 73 74 ", lines[1]);
            Assert.EndsWith(" Host", lines[1]);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("dns", true)]
        [InlineData("UDP", true)]
        [InlineData("tcp", false)]
        [InlineData("53", true)]
        [InlineData("443", false)]
        [InlineData("8.8.8.8", true)]
        [InlineData("10.0.", true)]
        [InlineData("192.168.", false)]
        [InlineData("example", true)]
        [InlineData("dns 8.8.8.8", true)]
        [InlineData("dns 443", false)]
        [InlineData("!dns", false)]
        [InlineData("!tcp udp", true)]
        public void Matches_AppliesEveryWordOfTheFilter(string filter, bool expected)
        {
            var packet = Parse(IPv4(17, "10.0.0.2", "8.8.8.8", Udp(53000, 53, DnsQuery("www.example.com"))));
            Assert.Equal(expected, PacketParser.Matches(packet, filter));
        }

        [Fact]
        public void PcapFile_RoundTrip()
        {
            var packets = new List<CapturedPacket>
            {
                Parse(IPv4(17, "10.0.0.2", "8.8.8.8", Udp(53000, 53, DnsQuery("example.com")))),
                Parse(IPv4(6, "10.0.0.2", "1.2.3.4", Tcp(50000, 443, 0x02)))
            };

            using var stream = new MemoryStream();
            PcapFile.Write(stream, packets, PacketParser.LinkRawIp);
            stream.Position = 0;
            Assert.Equal(0xA1B2C3D4, new BinaryReader(stream).ReadUInt32());

            stream.Position = 0;
            var read = PcapFile.Read(stream, 100);
            Assert.NotNull(read);
            Assert.Equal(2, read!.Count);
            Assert.Equal("Query A example.com", read[0].Info);
            Assert.Equal(2, read[1].Number);
            Assert.Equal(Time, read[1].Time);
            Assert.Equal(packets[1].Data, read[1].Data);
        }

        [Fact]
        public void PcapFile_RejectsOtherFormatsAndHonorsTheMaximum()
        {
            Assert.Null(PcapFile.Read(new MemoryStream(new byte[] { 0x0A, 0x0D, 0x0D, 0x0A, 0, 0, 0, 0 }), 10));
            Assert.Null(PcapFile.Read(new MemoryStream(new byte[2]), 10));

            using var stream = new MemoryStream();
            PcapFile.Write(stream, Enumerable.Repeat(Parse(IPv4(1, "10.0.0.2", "10.0.0.1", new byte[8])), 5), PacketParser.LinkRawIp);
            stream.Position = 0;
            Assert.Equal(3, PcapFile.Read(stream, 3)!.Count);
        }
    }
}
