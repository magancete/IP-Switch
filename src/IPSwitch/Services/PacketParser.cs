using System.Net;
using System.Text;

namespace IPSwitch.Services
{
    /// <summary>One captured packet, already summarized for the packet list.</summary>
    public sealed class CapturedPacket
    {
        /// <summary>Position in the capture, starting at 1.</summary>
        public int Number { get; set; }

        /// <summary>Local time at which the packet was captured.</summary>
        public DateTime Time { get; set; }

        /// <summary>Time of day with milliseconds, for the list.</summary>
        public string TimeText => Time.ToString("HH:mm:ss.fff");

        /// <summary>Source address (IP, or MAC for non-IP frames).</summary>
        public string Source { get; set; } = string.Empty;

        /// <summary>Destination address.</summary>
        public string Destination { get; set; } = string.Empty;

        /// <summary>Highest protocol recognized (DNS, TLS, TCP…).</summary>
        public string Protocol { get; set; } = "?";

        /// <summary>Transport protocol (TCP, UDP, ICMP…), which may differ from <see cref="Protocol"/>.</summary>
        public string Transport { get; set; } = string.Empty;

        /// <summary>Source port of TCP and UDP packets.</summary>
        public int? SourcePort { get; set; }

        /// <summary>Destination port of TCP and UDP packets.</summary>
        public int? DestinationPort { get; set; }

        /// <summary>Captured length in bytes.</summary>
        public int Length => Data.Length;

        /// <summary>One-line summary.</summary>
        public string Info { get; set; } = string.Empty;

        /// <summary>Bytes as captured (including the link header when <see cref="LinkType"/> is Ethernet).</summary>
        public byte[] Data { get; set; } = Array.Empty<byte>();

        /// <summary>pcap link type of <see cref="Data"/>.</summary>
        public int LinkType { get; set; } = PacketParser.LinkRawIp;
    }

    /// <summary>
    /// Dissects captured packets (pure functions, testable): IPv4/IPv6, TCP, UDP, ICMP, ARP and a summary of the usual
    /// application protocols (DNS, DHCP, HTTP, TLS…). Field names and summaries are in English, as protocol
    /// terminology, like the output of <c>netsh</c>.
    /// </summary>
    public static class PacketParser
    {
        /// <summary>pcap link type of Ethernet frames.</summary>
        public const int LinkEthernet = 1;

        /// <summary>pcap link type of packets that start at the IP header.</summary>
        public const int LinkRawIp = 101;

        private static readonly string[] HttpStarts =
            { "GET ", "POST ", "PUT ", "HEAD ", "DELETE ", "OPTIONS ", "PATCH ", "CONNECT ", "HTTP/1." };

        /// <summary>Summarizes a packet for the list.</summary>
        /// <param name="data">Bytes as captured.</param>
        /// <param name="linkType"><see cref="LinkEthernet"/> or <see cref="LinkRawIp"/>.</param>
        /// <param name="time">Capture time.</param>
        /// <returns>The packet; truncated or unknown data never throws.</returns>
        public static CapturedPacket Parse(byte[] data, int linkType, DateTime time)
        {
            var packet = new CapturedPacket { Data = data, LinkType = linkType, Time = time };
            try
            {
                int offset = 0;
                if (linkType == LinkEthernet)
                {
                    int type = U16(data, 12);
                    offset = 14;
                    if (type == 0x8100)
                    {
                        type = U16(data, 16);
                        offset = 18;
                    }

                    if (type == 0x0806)
                    {
                        ParseArp(packet, data, offset);
                        return packet;
                    }
                    if (type != 0x0800 && type != 0x86DD)
                    {
                        packet.Protocol = "Ethernet";
                        packet.Source = Mac(data, 6);
                        packet.Destination = Mac(data, 0);
                        packet.Info = $"EtherType 0x{type:X4}";
                        return packet;
                    }
                }

                int version = data[offset] >> 4;
                if (version == 4) ParseIPv4(packet, data, offset);
                else if (version == 6) ParseIPv6(packet, data, offset);
                else packet.Info = "Unknown packet";
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
            {
                packet.Info = packet.Info.Length > 0 ? packet.Info + " [truncated]" : "Truncated packet";
            }
            return packet;
        }

        private static void ParseIPv4(CapturedPacket packet, byte[] data, int offset)
        {
            int headerLength = (data[offset] & 0x0F) * 4;
            int total = U16(data, offset + 2);
            int fragment = U16(data, offset + 6) & 0x1FFF;
            int protocol = data[offset + 9];
            packet.Source = Ip(data, offset + 12, 4);
            packet.Destination = Ip(data, offset + 16, 4);

            // Total length is 0 when the adapter segments the packet itself (TCP offload)
            int end = total == 0 ? data.Length : Math.Min(data.Length, offset + total);
            if (fragment != 0)
            {
                packet.Protocol = packet.Transport = ProtocolName(protocol);
                packet.Info = $"IP fragment (offset {fragment * 8})";
                return;
            }
            ParseTransport(packet, data, protocol, offset + headerLength, end);
        }

        private static void ParseIPv6(CapturedPacket packet, byte[] data, int offset)
        {
            packet.Source = Ip(data, offset + 8, 16);
            packet.Destination = Ip(data, offset + 24, 16);
            ParseTransport(packet, data, data[offset + 6], offset + 40, Math.Min(data.Length, offset + 40 + U16(data, offset + 4)));
        }

        private static void ParseArp(CapturedPacket packet, byte[] data, int offset)
        {
            packet.Protocol = packet.Transport = "ARP";
            string senderIp = Ip(data, offset + 14, 4), targetIp = Ip(data, offset + 24, 4);
            packet.Source = senderIp;
            packet.Destination = targetIp;
            packet.Info = U16(data, offset + 6) == 1
                ? $"Who has {targetIp}? Tell {senderIp}"
                : $"{senderIp} is at {Mac(data, offset + 8)}";
        }

        private static void ParseTransport(CapturedPacket packet, byte[] data, int protocol, int start, int end)
        {
            packet.Protocol = packet.Transport = ProtocolName(protocol);
            switch (protocol)
            {
                case 6:
                    ParseTcp(packet, data, start, end);
                    break;
                case 17:
                    ParseUdp(packet, data, start, end);
                    break;
                case 1:
                    packet.Info = IcmpInfo(data[start], data[start + 1]) +
                        (data[start] is 0 or 8 ? $" id={U16(data, start + 4)} seq={U16(data, start + 6)}" : string.Empty);
                    break;
                case 58:
                    packet.Info = Icmp6Info(data[start]);
                    break;
                default:
                    packet.Info = $"{end - start} bytes";
                    break;
            }
        }

        private static void ParseTcp(CapturedPacket packet, byte[] data, int start, int end)
        {
            int sourcePort = U16(data, start), destinationPort = U16(data, start + 2);
            packet.SourcePort = sourcePort;
            packet.DestinationPort = destinationPort;
            int payload = start + (data[start + 12] >> 4) * 4;
            int length = Math.Max(0, end - payload);
            packet.Info = $"{sourcePort} → {destinationPort} [{TcpFlags(data[start + 13])}] Seq={U32(data, start + 4)} " +
                $"Ack={U32(data, start + 8)} Win={U16(data, start + 14)} Len={length}";
            if (length == 0) return;

            string text = Ascii(data, payload, Math.Min(length, 120));
            if (HttpStarts.Any(s => text.StartsWith(s, StringComparison.Ordinal)))
            {
                packet.Protocol = "HTTP";
                packet.Info = FirstLine(text);
            }
            else if (length >= 6 && data[payload] is >= 20 and <= 23 && data[payload + 1] == 3 && data[payload + 2] <= 4)
            {
                packet.Protocol = "TLS";
                packet.Info = TlsInfo(data, payload, end);
            }
        }

        private static void ParseUdp(CapturedPacket packet, byte[] data, int start, int end)
        {
            int sourcePort = U16(data, start), destinationPort = U16(data, start + 2);
            packet.SourcePort = sourcePort;
            packet.DestinationPort = destinationPort;
            int payload = start + 8;
            int length = Math.Max(0, end - payload);
            packet.Info = $"{sourcePort} → {destinationPort} Len={length}";

            bool Port(int port) => sourcePort == port || destinationPort == port;
            string? application = Port(53) ? "DNS" : Port(5353) ? "mDNS" : Port(5355) ? "LLMNR" : null;
            if (application != null && length >= 12)
            {
                packet.Protocol = application;
                packet.Info = DnsInfo(data, payload, end);
            }
            else if ((Port(67) || Port(68)) && length >= 240)
            {
                packet.Protocol = "DHCP";
                packet.Info = DhcpInfo(data, payload, end);
            }
            else if (Port(1900) && length > 0)
            {
                packet.Protocol = "SSDP";
                packet.Info = FirstLine(Ascii(data, payload, Math.Min(length, 120)));
            }
            else if (Port(123)) packet.Protocol = "NTP";
            else if (Port(137)) packet.Protocol = "NBNS";
            else if (Port(443)) packet.Protocol = "QUIC";
        }

        private static string DnsInfo(byte[] data, int start, int end)
        {
            int flags = U16(data, start + 2), questions = U16(data, start + 4), answers = U16(data, start + 6);
            bool response = (flags & 0x8000) != 0;
            int position = start + 12;
            string name = string.Empty, type = string.Empty;
            if (questions > 0)
            {
                name = DnsName(data, start, position, out position);
                type = DnsType(U16(data, position));
                position += 4;
            }
            if (!response) return $"Query {type} {name}";

            int code = flags & 0x000F;
            if (code != 0) return $"Response {type} {name}: {(code == 3 ? "no such name" : "error " + code)}";

            var values = new List<string>();
            for (int i = 0; i < answers && values.Count < 3 && position + 10 < end; i++)
            {
                DnsName(data, start, position, out position);
                int recordType = U16(data, position), length = U16(data, position + 8);
                position += 10;
                if (recordType == 1 && length == 4) values.Add(Ip(data, position, 4));
                else if (recordType == 28 && length == 16) values.Add(Ip(data, position, 16));
                else if (recordType is 5 or 12) values.Add(DnsName(data, start, position, out _));
                position += length;
            }
            return $"Response {type} {name}" + (values.Count > 0 ? " → " + string.Join(", ", values) : string.Empty);
        }

        /// <summary>Reads a DNS name, following compression pointers (relative to the start of the message).</summary>
        private static string DnsName(byte[] data, int message, int position, out int next)
        {
            var name = new StringBuilder();
            next = -1;
            for (int jumps = 0; jumps < 16;)
            {
                int length = data[position];
                if (length == 0)
                {
                    if (next < 0) next = position + 1;
                    break;
                }
                if ((length & 0xC0) == 0xC0)
                {
                    if (next < 0) next = position + 2;
                    position = message + (((length & 0x3F) << 8) | data[position + 1]);
                    jumps++;
                    continue;
                }

                if (name.Length > 0) name.Append('.');
                name.Append(Ascii(data, position + 1, length));
                position += length + 1;
            }
            if (next < 0) next = position;
            return name.ToString();
        }

        private static string DnsType(int type) => type switch
        {
            1 => "A", 2 => "NS", 5 => "CNAME", 6 => "SOA", 12 => "PTR", 15 => "MX", 16 => "TXT", 28 => "AAAA", 33 => "SRV",
            65 => "HTTPS", 255 => "ANY", _ => "TYPE" + type
        };

        private static string DhcpInfo(byte[] data, int start, int end)
        {
            string[] names = { "", "Discover", "Offer", "Request", "Decline", "ACK", "NAK", "Release", "Inform" };
            string type = data[start] == 1 ? "Request" : "Reply";
            for (int position = start + 240; position + 2 < end && data[position] != 255;)
            {
                if (data[position] == 0)
                {
                    position++;
                    continue;
                }
                if (data[position] == 53 && data[position + 2] < names.Length) type = names[data[position + 2]];
                position += 2 + data[position + 1];
            }

            string assigned = Ip(data, start + 16, 4);
            return "DHCP " + type + (assigned != "0.0.0.0" ? " " + assigned : string.Empty);
        }

        private static string TlsInfo(byte[] data, int start, int end)
        {
            switch (data[start])
            {
                case 20: return "Change cipher spec";
                case 21: return "Alert";
                case 23: return "Application data";
            }

            int handshake = data[start + 5];
            if (handshake != 1) return handshake == 2 ? "Server Hello" : "Handshake";
            try
            {
                int position = start + 43;
                position += 1 + data[position];
                position += 2 + U16(data, position);
                position += 1 + data[position];
                int extensionsEnd = Math.Min(end, position + 2 + U16(data, position));
                position += 2;
                while (position + 4 <= extensionsEnd)
                {
                    int type = U16(data, position), length = U16(data, position + 2);
                    if (type == 0) return "Client Hello (SNI=" + Ascii(data, position + 9, U16(data, position + 7)) + ")";
                    position += 4 + length;
                }
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
            {
                // Client Hello split across segments: no server name in this one
            }
            return "Client Hello";
        }

        private static string IcmpInfo(int type, int code) => type switch
        {
            0 => "Echo reply",
            3 => code switch { 0 => "Network unreachable", 1 => "Host unreachable", 3 => "Port unreachable", 4 => "Fragmentation needed", _ => "Destination unreachable" },
            5 => "Redirect",
            8 => "Echo request",
            11 => "Time to live exceeded",
            _ => $"Type {type} code {code}"
        };

        private static string Icmp6Info(int type) => type switch
        {
            1 => "Destination unreachable", 2 => "Packet too big", 3 => "Time exceeded", 128 => "Echo request", 129 => "Echo reply",
            133 => "Router solicitation", 134 => "Router advertisement", 135 => "Neighbor solicitation", 136 => "Neighbor advertisement",
            _ => "Type " + type
        };

        private static string ProtocolName(int protocol) => protocol switch
        {
            1 => "ICMP", 2 => "IGMP", 6 => "TCP", 17 => "UDP", 41 => "IPv6", 47 => "GRE", 50 => "ESP", 58 => "ICMPv6", 89 => "OSPF",
            _ => "IP " + protocol
        };

        private static string TcpFlags(int flags)
        {
            string[] names = { "FIN", "SYN", "RST", "PSH", "ACK", "URG" };
            return string.Join(", ", names.Where((_, bit) => (flags & (1 << bit)) != 0));
        }

        /// <summary>Header fields of a packet followed by its hexadecimal dump, for the detail pane.</summary>
        /// <param name="packet">Packet to describe.</param>
        /// <returns>Multi-line text.</returns>
        public static string Describe(CapturedPacket packet)
        {
            byte[] data = packet.Data;
            var text = new StringBuilder();
            text.AppendLine($"Packet {packet.Number}: {data.Length} bytes, captured at {packet.Time:HH:mm:ss.fff}");
            try
            {
                int offset = 0;
                if (packet.LinkType == LinkEthernet)
                {
                    int type = U16(data, 12);
                    offset = type == 0x8100 ? 18 : 14;
                    text.AppendLine($"Ethernet: {Mac(data, 6)} → {Mac(data, 0)}, type 0x{type:X4}" +
                        (type == 0x8100 ? $", VLAN {U16(data, 14) & 0x0FFF}" : string.Empty));
                    if (type == 0x8100) type = U16(data, 16);
                    if (type != 0x0800 && type != 0x86DD)
                    {
                        if (packet.Info.Length > 0) text.AppendLine(packet.Protocol + ": " + packet.Info);
                        offset = -1;
                    }
                }

                if (offset >= 0 && data[offset] >> 4 == 4)
                {
                    int headerLength = (data[offset] & 0x0F) * 4, flags = U16(data, offset + 6), protocol = data[offset + 9];
                    text.AppendLine($"IPv4: {packet.Source} → {packet.Destination}");
                    text.AppendLine($"    Header length {headerLength}, total length {U16(data, offset + 2)}, DSCP {data[offset + 1] >> 2}, " +
                        $"identification {U16(data, offset + 4)}");
                    text.AppendLine($"    Flags{((flags & 0x4000) != 0 ? " DF" : string.Empty)}{((flags & 0x2000) != 0 ? " MF" : string.Empty)}, " +
                        $"fragment offset {(flags & 0x1FFF) * 8}, TTL {data[offset + 8]}, protocol {protocol} ({ProtocolName(protocol)}), " +
                        $"checksum 0x{U16(data, offset + 10):X4}");
                    if ((flags & 0x1FFF) == 0) DescribeTransport(text, packet, data, protocol, offset + headerLength);
                }
                else if (offset >= 0 && data[offset] >> 4 == 6)
                {
                    text.AppendLine($"IPv6: {packet.Source} → {packet.Destination}");
                    text.AppendLine($"    Payload length {U16(data, offset + 4)}, next header {data[offset + 6]} ({ProtocolName(data[offset + 6])}), " +
                        $"hop limit {data[offset + 7]}");
                    DescribeTransport(text, packet, data, data[offset + 6], offset + 40);
                }
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
            {
                text.AppendLine("[truncated packet]");
            }

            text.AppendLine();
            text.Append(HexDump(data));
            return text.ToString();
        }

        private static void DescribeTransport(StringBuilder text, CapturedPacket packet, byte[] data, int protocol, int start)
        {
            switch (protocol)
            {
                case 6:
                    text.AppendLine($"TCP: port {U16(data, start)} → {U16(data, start + 2)}");
                    text.AppendLine($"    Sequence {U32(data, start + 4)}, acknowledgment {U32(data, start + 8)}, " +
                        $"header length {(data[start + 12] >> 4) * 4}");
                    text.AppendLine($"    Flags [{TcpFlags(data[start + 13])}], window {U16(data, start + 14)}, " +
                        $"checksum 0x{U16(data, start + 16):X4}");
                    break;
                case 17:
                    text.AppendLine($"UDP: port {U16(data, start)} → {U16(data, start + 2)}, length {U16(data, start + 4)}, " +
                        $"checksum 0x{U16(data, start + 6):X4}");
                    break;
                case 1:
                case 58:
                    text.AppendLine($"{ProtocolName(protocol)}: type {data[start]}, code {data[start + 1]}, checksum 0x{U16(data, start + 2):X4}");
                    break;
            }
            if (packet.Protocol != packet.Transport || protocol is 1 or 58) text.AppendLine(packet.Protocol + ": " + packet.Info);
        }

        /// <summary>Classic hexadecimal dump: offset, 16 bytes and their printable characters per line.</summary>
        /// <param name="data">Bytes to dump.</param>
        /// <returns>Multi-line text.</returns>
        public static string HexDump(byte[] data)
        {
            var text = new StringBuilder(data.Length * 5);
            for (int line = 0; line < data.Length; line += 16)
            {
                text.Append(line.ToString("X4")).Append("  ");
                for (int i = 0; i < 16; i++)
                {
                    text.Append(line + i < data.Length ? data[line + i].ToString("X2") : "  ").Append(i == 7 ? "  " : " ");
                }
                text.Append(' ');
                for (int i = 0; i < 16 && line + i < data.Length; i++)
                {
                    byte value = data[line + i];
                    text.Append(value is >= 32 and < 127 ? (char)value : '.');
                }
                text.AppendLine();
            }
            return text.ToString();
        }

        /// <summary>
        /// Whether a packet passes the quick filter: words separated by spaces that must all match. A word is a protocol
        /// (<c>tcp</c>, <c>dns</c>), a port (<c>443</c>), an address or its beginning (<c>192.168.1.</c>) or a text of
        /// the summary; <c>!</c> in front excludes instead.
        /// </summary>
        /// <param name="packet">Packet to test.</param>
        /// <param name="filter">Filter text; empty matches everything.</param>
        /// <returns><see langword="true"/> if the packet is shown.</returns>
        public static bool Matches(CapturedPacket packet, string? filter)
        {
            foreach (string word in (filter ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                bool exclude = word.Length > 1 && word[0] == '!';
                string term = exclude ? word.Substring(1) : word;
                if (MatchesTerm(packet, term) == exclude) return false;
            }
            return true;
        }

        private static bool MatchesTerm(CapturedPacket packet, string term)
        {
            if (int.TryParse(term, out int port)) return packet.SourcePort == port || packet.DestinationPort == port;

            const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
            return packet.Protocol.Equals(term, ignoreCase) || packet.Transport.Equals(term, ignoreCase) ||
                packet.Source.StartsWith(term, ignoreCase) || packet.Destination.StartsWith(term, ignoreCase) ||
                packet.Info.IndexOf(term, ignoreCase) >= 0;
        }

        private static int U16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

        private static uint U32(byte[] data, int offset) =>
            ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

        private static string Ip(byte[] data, int offset, int length)
        {
            if (offset + length > data.Length) throw new IndexOutOfRangeException();
            byte[] bytes = new byte[length];
            Buffer.BlockCopy(data, offset, bytes, 0, length);
            return new IPAddress(bytes).ToString();
        }

        private static string Mac(byte[] data, int offset) =>
            string.Join(":", Enumerable.Range(offset, 6).Select(i => data[i].ToString("X2")));

        private static string Ascii(byte[] data, int offset, int length)
        {
            if (offset + length > data.Length) throw new IndexOutOfRangeException();
            return Encoding.ASCII.GetString(data, offset, length);
        }

        private static string FirstLine(string text)
        {
            int end = text.IndexOfAny(new[] { '\r', '\n' });
            return end >= 0 ? text.Substring(0, end) : text;
        }
    }
}
