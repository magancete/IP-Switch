using IPSwitch.Services;
using Xunit;

namespace IPSwitch.Tests
{
    /// <summary>Tests of the command protocol between launches (<see cref="SingleInstance"/>).</summary>
    public class SingleInstanceTests
    {
        [Fact]
        public void ApplyCommand_RoundTrips()
        {
            string command = SingleInstance.BuildApplyCommand("Office LAN");

            Assert.Equal("apply\tOffice LAN", command);
            Assert.True(SingleInstance.TryParseApplyCommand(command, out string name));
            Assert.Equal("Office LAN", name);
        }

        [Fact]
        public void ApplyCommand_RemovesSeparatorsFromTheName()
        {
            string command = SingleInstance.BuildApplyCommand("Bad\tName\r\nX");

            Assert.True(SingleInstance.TryParseApplyCommand(command, out string name));
            Assert.Equal("Bad Name  X", name);
            Assert.DoesNotContain("\n", command);
        }

        [Theory]
        [InlineData("show")]
        [InlineData("apply")]
        [InlineData("apply\t")]
        [InlineData("apply Office")]
        [InlineData("")]
        public void TryParseApplyCommand_RejectsOtherCommands(string command) =>
            Assert.False(SingleInstance.TryParseApplyCommand(command, out _));

        [Fact]
        public void MutexIsMachineWide() =>
            Assert.StartsWith(@"Global\", SingleInstance.MutexName);

        [Fact]
        public void RegularInstance_HasNoSuffix() =>
            Assert.Equal(string.Empty, SingleInstance.BuildInstanceSuffix(null));

        [Fact]
        public void IsolatedDataFolders_GetAStableSeparateInstance()
        {
            string a = SingleInstance.BuildInstanceSuffix(@"C:\Temp\ipswitch-test");
            Assert.Matches(@"^\.[0-9A-F]{8}$", a);
            Assert.Equal(a, SingleInstance.BuildInstanceSuffix(@"c:\temp\IPSWITCH-TEST\"));
            Assert.NotEqual(a, SingleInstance.BuildInstanceSuffix(@"C:\Temp\other"));
        }
    }
}
