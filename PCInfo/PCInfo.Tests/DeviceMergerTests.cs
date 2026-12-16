using PCInfo.Core;
using PCInfo.Windows;

namespace PCInfo.Tests
{
    public class DeviceMergerTests
    {
        private static readonly IReadOnlyList<WirelessDevice> WiredXbox =
            XboxWiredDeviceProvider.Parse([@"USB\VID_045E&PID_0B12\1234"]);

        private static WirelessDevice Bluetooth(
            string name, bool connected, int? level = 50) =>
            new(name, ConnectionType.Bluetooth, level, connected);

        [Fact]
        public void Merge_PutsConnectedFirstThenSortsByName()
        {
            var result = DeviceMerger.Merge(
                [Bluetooth("C", false), Bluetooth("B", true), Bluetooth("A", true)]);

            Assert.Equal(["A", "B", "C"], result.Select(d => d.Name));
        }

        [Fact]
        public void Merge_WiredXboxReplacesDisconnectedBluetoothEntry()
        {
            var result = DeviceMerger.Merge(
                [Bluetooth("Xbox 내 컨트롤러", false), .. WiredXbox]);

            WirelessDevice device = Assert.Single(result);
            Assert.Equal("Xbox 내 컨트롤러", device.Name);
            Assert.Equal(ConnectionType.Wired, device.Connection);
            Assert.True(device.IsConnected);
            Assert.Null(device.Level);
        }

        [Fact]
        public void Merge_TwoWiredXboxReplaceTwoBluetoothEntries()
        {
            var result = DeviceMerger.Merge(
                [
                    Bluetooth("Xbox 1", false), Bluetooth("Xbox 2", false),
                    .. WiredXbox, .. WiredXbox
                ]);

            Assert.Equal(["Xbox 1", "Xbox 2"], result.Select(d => d.Name));
            Assert.All(result, d => Assert.Equal(ConnectionType.Wired, d.Connection));
        }

        [Fact]
        public void Merge_KeepsConnectedBluetoothXboxWhenAnotherIsWired()
        {
            Assert.Equal(2, DeviceMerger.Merge(
                [Bluetooth("Xbox Wireless Controller", true), .. WiredXbox]).Count);
        }

        [Fact]
        public void Merge_WiredDeviceWithoutPrefixReplacesNothing()
        {
            Assert.Equal(2, DeviceMerger.Merge(
                [
                    Bluetooth("Lofree", false),
                    new WirelessDevice("Lofree", ConnectionType.Wired, 50, true)
                ]).Count);
        }

        [Theory]
        [InlineData(@"USB\VID_045E&PID_028E\1234")] // 유선 전용 Xbox 360
        [InlineData(@"USB\VID_045E&PID_02FF&IG_00\1234")] // 가상 하위 장치
        [InlineData(@"USB\VID_3554&PID_FB16\1234")]
        public void XboxParse_IgnoresOtherUsbDevices(string id)
        {
            Assert.Empty(XboxWiredDeviceProvider.Parse([id]));
        }
    }
}
