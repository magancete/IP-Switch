using IPSwitch.Models;
using IPSwitch.Services;
using System.Web.Script.Serialization;
using Xunit;

namespace IPSwitch.Tests
{
    /// <summary>Tests of VLAN parsing, profile validation and persistence (<see cref="VlanService"/>, <see cref="IPProfile.VlanId"/>).</summary>
    public class VlanTests
    {
        [Theory]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData("0", 0)]
        [InlineData("20", 20)]
        [InlineData(" 4094 ", 4094)]
        public void TryParse_AcceptsEmptyAndValidIds(string text, int? expected)
        {
            Assert.True(VlanService.TryParse(text, out int? id));
            Assert.Equal(expected, id);
        }

        [Theory]
        [InlineData("4095")]
        [InlineData("-1")]
        [InlineData("+5")]
        [InlineData("1.5")]
        [InlineData("abc")]
        [InlineData("10 20")]
        public void TryParse_RejectsInvalidText(string text) =>
            Assert.False(VlanService.TryParse(text, out _));

        [Theory]
        [InlineData(new object[] { new[] { "20" }, 20 })]
        [InlineData(new object[] { new[] { "0" }, 0 })]
        [InlineData(new object[] { new string[0], 0 })]
        [InlineData(new object[] { new[] { "garbage" }, 0 })]
        [InlineData(new object[] { new[] { "5000" }, 0 })]
        public void ParseRegistryValue_ReadsTheDriverValue(string[] value, int expected) =>
            Assert.Equal(expected, VlanService.ParseRegistryValue(value));

        [Fact]
        public void ParseRegistryValue_ToleratesNull() =>
            Assert.Equal(0, VlanService.ParseRegistryValue(null));

        [Theory]
        [InlineData("{afbbb3e5-374a-49ba-a1d4-32d8887f5d74}::VlanId", "{AFBBB3E5-374A-49BA-A1D4-32D8887F5D74}")]
        [InlineData("{AFBBB3E5-374A-49BA-A1D4-32D8887F5D74}", "{AFBBB3E5-374A-49BA-A1D4-32D8887F5D74}")]
        [InlineData("not-a-guid::VlanId", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void ParseInstanceGuid_ExtractsTheAdapterGuid(string? instanceId, string? expected) =>
            Assert.Equal(expected, VlanService.ParseInstanceGuid(instanceId));

        [Fact]
        public void Profile_ValidatesTheVlanRange()
        {
            var profile = new IPProfile { Name = "x", Interface = "Ethernet", VlanId = 20 };
            Assert.Null(profile.GetValidationErrorKey());

            profile.VlanId = 4095;
            Assert.Equal("Val_VlanInvalid", profile.GetValidationErrorKey());

            profile.VlanId = null;
            Assert.Null(profile.GetValidationErrorKey());
        }

        [Fact]
        public void Profile_VlanSurvivesCloneAndJson()
        {
            var original = new IPProfile { Name = "Office", Interface = "Ethernet", VlanId = 30 };
            Assert.Equal(30, original.Clone().VlanId);

            var serializer = new JavaScriptSerializer();
            var restored = serializer.Deserialize<IPProfile>(serializer.Serialize(original));
            Assert.Equal(30, restored.VlanId);

            // Profiles saved by older versions have no VlanId: the adapter's VLAN is left alone
            var old = serializer.Deserialize<IPProfile>(@"{ ""Name"": ""Old"", ""Interface"": ""Ethernet"" }");
            Assert.Null(old.VlanId);
        }

        [Fact]
        public void GetAll_ReturnsAValidRangeForEverySupportedAdapter()
        {
            // Read-only WMI query: on machines without VLAN-capable drivers the dictionary is simply empty
            foreach (var info in VlanService.GetAll().Values)
            {
                Assert.False(string.IsNullOrEmpty(info.Adapter));
                Assert.InRange(info.Current, info.Minimum, info.Maximum);
                Assert.True(info.Maximum <= VlanService.MaximumId);
            }
        }
    }
}
