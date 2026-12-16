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
            new("bt:" + name, name, ConnectionType.Bluetooth, level, connected);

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

        // 블루투스로 고른 컨트롤러를 케이블로 꽂아도 같은 기기로 남아야 한다
        [Fact]
        public void Merge_WiredXboxKeepsSelectedBluetoothId()
        {
            WirelessDevice device = Assert.Single(DeviceMerger.Merge(
                [Bluetooth("Xbox A", false), Bluetooth("마우스", true), .. WiredXbox],
                new HashSet<string> { "bt:Xbox A" }));

            Assert.Equal("bt:Xbox A", device.Id);
            Assert.Equal(ConnectionType.Wired, device.Connection);
        }

        // 고르지 않은 컨트롤러를 꽂았을 때 다른 컨트롤러로 나타나면 안 된다
        [Fact]
        public void Merge_UnselectedWiredXboxIsHidden()
        {
            Assert.Empty(DeviceMerger.Merge(
                WiredXbox, new HashSet<string> { "usb:3554:FB16" }));
        }

        [Fact]
        public void Merge_SameNameDevicesHaveStableOrderById()
        {
            WirelessDevice a = Bluetooth("Xbox", true) with { Id = "bt:1" };
            WirelessDevice b = a with { Id = "bt:2" };

            Assert.Equal(DeviceMerger.Merge([a, b]), DeviceMerger.Merge([b, a]));
        }

        [Fact]
        public void XboxParse_UsesModelAndInstanceAsId()
        {
            Assert.Equal("usb:045E:0B12:1234", Assert.Single(WiredXbox).Id);
        }

        // 장치를 열지 않고 바로 끝나야 한다 (이 ID로 실제 기기를 찾으면 안 됨)
        [Fact]
        public void Providers_SkipDevicesThatAreNotAllowed()
        {
            var allowed = new HashSet<string> { "other" };

            Assert.Empty(new LofreeDeviceProvider().Read(allowed));
            Assert.Empty(new BluetoothDeviceProvider().Read(allowed));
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
                    new WirelessDevice("usb:1", "Lofree", ConnectionType.Wired, 50, true)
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
