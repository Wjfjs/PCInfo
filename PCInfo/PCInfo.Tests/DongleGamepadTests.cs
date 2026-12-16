using PCInfo.Core;
using PCInfo.Windows;

namespace PCInfo.Tests
{
    public class DongleGamepadTests
    {
        // 실제 동글이 만드는 장치 목록
        private static readonly string[] Dongle =
        [
            @"USB\VID_413D&PID_2131&IG_00\7&68dd6c5&0&00",
            @"USB\VID_413D&PID_2131&MI_00\6&22ad51d4&0&0000",
            @"USB\VID_413D&PID_2131&MI_01\6&22ad51d4&0&0001",
            @"USB\VID_413D&PID_2131&MI_02\6&22ad51d4&0&0002",
            @"USB\VID_413D&PID_2131\5&209dc5a6&0&3"
        ];

        [Fact]
        public void Parse_ReportsOneConnectedPadWithoutBattery()
        {
            Assert.Equal(
                new WirelessDevice(
                    "usb:413D:2131", "게임 패드", ConnectionType.Dongle, null, true),
                Assert.Single(DongleGamepadProvider.Parse(Dongle)));
        }

        // 다른 포트에 꽂아도 고른 기기가 유지되어야 한다
        [Fact]
        public void Parse_IdDoesNotDependOnPort()
        {
            Assert.Equal(
                DongleGamepadProvider.Parse(Dongle),
                DongleGamepadProvider.Parse([@"USB\VID_413D&PID_2131\6&189725a9&0&4"]));
        }

        [Fact]
        public void Parse_GivesTwoDonglesDifferentIds()
        {
            var ids = DongleGamepadProvider
                .Parse([.. Dongle, @"USB\VID_413D&PID_2131\6&189725a9&0&4"])
                .Select(d => d.Id);

            Assert.Equal(["usb:413D:2131", "usb:413D:2131:6&189725A9&0&4"], ids);
        }

        [Theory]
        [InlineData(@"USB\VID_045E&PID_028E\5&209dc5a6&0&3")] // 동글이 시작될 때 잠깐 나타남
        [InlineData(@"USB\VID_045E&PID_0B12\1234")]
        [InlineData(@"USB\VID_3554&PID_FB16\5&209DC5A6&0&8")]
        public void Parse_IgnoresOtherDevices(string id)
        {
            Assert.Empty(DongleGamepadProvider.Parse([id]));
        }
    }
}
