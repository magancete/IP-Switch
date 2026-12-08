using IPSwitch.Controls;
using IPSwitch.Services;
using System.Globalization;
using Xunit;

namespace IPSwitch.Tests
{
    /// <summary>Tests of the pure functions behind the Tools, Routes and Traffic pages.</summary>
    public class NetworkToolsTests
    {
        [Fact]
        public void EnumerateHosts_SkipsNetworkAndBroadcast()
        {
            Assert.True(NetworkTools.EnumerateHosts("192.168.1.37/24", out var hosts));
            Assert.Equal(254, hosts.Count);
            Assert.Equal("192.168.1.1", hosts[0]);
            Assert.Equal("192.168.1.254", hosts[253]);
        }

        [Fact]
        public void EnumerateHosts_AcceptsTheLargestAllowedNetwork()
        {
            Assert.True(NetworkTools.EnumerateHosts("10.0.4.0/22", out var hosts));
            Assert.Equal(NetworkTools.MaxScanHosts, hosts.Count);
            Assert.Equal("10.0.7.254", hosts[hosts.Count - 1]);
        }

        [Theory]
        [InlineData("")]
        [InlineData("192.168.1.0/21")]
        [InlineData("192.168.1.0/31")]
        [InlineData("192.168.1.0/32")]
        [InlineData("not a network")]
        public void EnumerateHosts_RejectsInvalidOrTooLargeNetworks(string text) =>
            Assert.False(NetworkTools.EnumerateHosts(text, out _));

        [Fact]
        public void TryParsePorts_SortsAndRemovesDuplicates()
        {
            Assert.True(NetworkTools.TryParsePorts("443, 80 8000-8002;80", out var ports));
            Assert.Equal(new[] { 80, 443, 8000, 8001, 8002 }, ports);
        }

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("65536")]
        [InlineData("90-80")]
        [InlineData("80-")]
        [InlineData("http")]
        [InlineData("1-2000")]
        public void TryParsePorts_RejectsInvalidText(string text) =>
            Assert.False(NetworkTools.TryParsePorts(text, out _));

        [Theory]
        [InlineData("10.1.2.3/8", "10.0.0.0/8")]
        [InlineData(" 192.168.50.0/24 ", "192.168.50.0/24")]
        [InlineData("172.16.5.9 255.255.0.0", "172.16.0.0/16")]
        [InlineData("default", "0.0.0.0/0")]
        [InlineData("0.0.0.0/0", "0.0.0.0/0")]
        public void TryNormalizePrefix_ReturnsTheNetwork(string text, string expected)
        {
            Assert.True(RouteService.TryNormalizePrefix(text, out string prefix));
            Assert.Equal(expected, prefix);
        }

        [Theory]
        [InlineData("")]
        [InlineData("10.0.0.0/33")]
        [InlineData("300.1.1.1/24")]
        [InlineData("abc")]
        public void TryNormalizePrefix_RejectsInvalidText(string text) =>
            Assert.False(RouteService.TryNormalizePrefix(text, out _));

        [Fact]
        public void BuildAddCommand_QuotesTheInterfaceAndClampsTheMetric()
        {
            Assert.Equal(
                "interface ipv4 add route prefix=10.8.0.0/16 interface=\"Wi-Fi 2\" nexthop=192.168.1.1 metric=1 store=persistent",
                RouteService.BuildAddCommand(" 10.8.0.0/16", "192.168.1.1 ", "Wi-Fi 2", 0, true));
            Assert.EndsWith("metric=25 store=active",
                RouteService.BuildAddCommand("10.8.0.0/16", "192.168.1.1", "Ethernet", 25, false));
        }

        [Fact]
        public void BuildDeleteCommand_TargetsTheStoreOfTheRoute()
        {
            var route = new RouteEntry { Destination = "10.8.0.0/16", Gateway = "192.168.1.1", Interface = "Ethernet", IsPersistent = true };
            Assert.Equal(
                "interface ipv4 delete route prefix=10.8.0.0/16 interface=\"Ethernet\" nexthop=192.168.1.1 store=persistent",
                RouteService.BuildDeleteCommand(route));
        }

        [Theory]
        [InlineData("192.168.1.0/24", "0.0.0.0", true)]
        [InlineData("127.0.0.0/8", "0.0.0.0", true)]
        [InlineData("224.0.0.0/4", "0.0.0.0", true)]
        [InlineData("255.255.255.255/32", "0.0.0.0", true)]
        [InlineData("0.0.0.0/0", "192.168.1.1", false)]
        [InlineData("10.8.0.0/16", "192.168.1.1", false)]
        public void IsSystemRoute_DetectsRoutesMaintainedByWindows(string destination, string gateway, bool expected) =>
            Assert.Equal(expected, RouteService.IsSystemRoute(destination, gateway));

        [Theory]
        [InlineData(0, "0 B")]
        [InlineData(-5, "0 B")]
        [InlineData(1023, "1023 B")]
        [InlineData(1536, "1.50 KB")]
        [InlineData(15360, "15.0 KB")]
        [InlineData(348160, "340 KB")]
        [InlineData(1048576, "1.00 MB")]
        [InlineData(1610612736, "1.50 GB")]
        public void FormatBytes_PicksTheUnitAndPrecision(double bytes, string expected) =>
            Assert.Equal(expected, TrafficMath.FormatBytes(bytes, CultureInfo.InvariantCulture));

        [Theory]
        [InlineData(10240, "10 KB/s")]
        [InlineData(512000, "500 KB/s")]
        [InlineData(1048576, "1 MB/s")]
        public void FormatScale_HasNoDecimals(double maximum, string expected) =>
            Assert.Equal(expected, TrafficMath.FormatScale(maximum, CultureInfo.InvariantCulture));

        [Theory]
        [InlineData(0, "<1 ms")]
        [InlineData(1, "1 ms")]
        [InlineData(48, "48 ms")]
        public void FormatTime_MarksSubMillisecondReplies(long milliseconds, string expected) =>
            Assert.Equal(expected, NetworkTools.FormatTime(milliseconds));

        [Theory]
        [InlineData("4", 1, 9999, true, 4)]
        [InlineData(" 255 ", 1, 255, true, 255)]
        [InlineData("0", 0, 65500, true, 0)]
        [InlineData("256", 1, 255, false, 0)]
        [InlineData("0", 1, 255, false, 0)]
        [InlineData("-5", 0, 100, false, 0)]
        [InlineData("1.5", 0, 100, false, 0)]
        [InlineData("", 0, 100, false, 0)]
        [InlineData("abc", 0, 100, false, 0)]
        public void TryParseOption_AcceptsOnlyNumbersInRange(string text, int minimum, int maximum, bool valid, int expected)
        {
            Assert.Equal(valid, NetworkTools.TryParseOption(text, minimum, maximum, out int value));
            if (valid) Assert.Equal(expected, value);
        }

        [Fact]
        public void FormatRate_AppendsPerSecond() =>
            Assert.Equal("2.00 MB/s", TrafficMath.FormatRate(2 * 1024 * 1024, CultureInfo.InvariantCulture));

        [Theory]
        [InlineData(0, 10240)]
        [InlineData(double.NaN, 10240)]
        [InlineData(10240, 10240)]
        [InlineData(15000, 20480)]
        [InlineData(20481, 51200)]
        [InlineData(70000, 102400)]
        [InlineData(1000000, 1048576)]
        [InlineData(1500000, 2097152)]
        public void NiceMaximum_RoundsUpToAReadableScale(double peak, double expected) =>
            Assert.Equal(expected, TrafficMath.NiceMaximum(peak));
    }
}
