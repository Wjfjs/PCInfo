using PCInfo.Core;
using PCInfo.Windows;

namespace PCInfo.Tests
{
    public class WirelessDeviceMonitorTests
    {
        private const string WiredXbox = @"USB\VID_045E&PID_0B12\1234";

        private static WirelessDevice Bluetooth(
            string name, bool connected, int? level = 50) =>
            new(name, ConnectionType.Bluetooth, level, connected);

        [Fact]
        public void Combine_PutsConnectedFirstThenSortsByName()
        {
            var result = WirelessDeviceMonitor.Combine(
                [Bluetooth("C", false), Bluetooth("B", true), Bluetooth("A", true)],
                []);

            Assert.Equal(["A", "B", "C"], result.Select(d => d.Name));
        }

        [Fact]
        public void Combine_WiredXboxReplacesDisconnectedBluetoothEntry()
        {
            var result = WirelessDeviceMonitor.Combine(
                [Bluetooth("Xbox Wireless Controller", false)], [WiredXbox]);

            WirelessDevice device = Assert.Single(result);
            Assert.Equal(ConnectionType.Wired, device.Connection);
            Assert.True(device.IsConnected);
            Assert.Null(device.Level);
        }

        [Fact]
        public void Combine_KeepsConnectedBluetoothXboxWhenAnotherIsWired()
        {
            var result = WirelessDeviceMonitor.Combine(
                [Bluetooth("Xbox Wireless Controller", true)], [WiredXbox]);

            Assert.Equal(2, result.Count);
        }

        [Theory]
        [InlineData(@"USB\VID_045E&PID_028E\1234")] // 유선 전용 Xbox 360
        [InlineData(@"USB\VID_045E&PID_02FF&IG_00\1234")] // 가상 하위 장치
        [InlineData(@"USB\VID_3554&PID_FB16\1234")]
        public void Combine_IgnoresOtherUsbDevices(string id)
        {
            Assert.Empty(WirelessDeviceMonitor.Combine([], [id]));
        }
    }
}
