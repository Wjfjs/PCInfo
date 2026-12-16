using PCInfo.Windows;

namespace PCInfo.Tests
{
    public class LofreeProtocolTests
    {
        // 실제 기기에서 받은 응답 (연결 응답의 기기 주소 3바이트는 0으로 바꿈)
        private static readonly byte[] OnlineResponse =
            Convert.FromHexString("0803000000010100000000000000000048");
        private static readonly byte[] BatteryResponse =
            Convert.FromHexString("08040000000237000F55000000000000AC");

        [Theory]
        [InlineData(3, "080300000000000000000000000000004A")]
        [InlineData(4, "0804000000000000000000000000000049")]
        public void BuildRequest_MatchesOfficialFormat(byte command, string expected)
        {
            byte[] request = LofreeProtocol.BuildRequest((LofreeCommand)command);

            Assert.Equal(expected, Convert.ToHexString(request));
        }

        // 안전 규칙: 쓰기(7)와 초기화(9)를 포함한 다른 명령은 만들 수 없다
        [Fact]
        public void BuildRequest_RejectsEverythingExceptReadCommands()
        {
            for (int command = 0; command <= byte.MaxValue; command++)
            {
                if (command is 3 or 4)
                    continue;

                Assert.Throws<ArgumentOutOfRangeException>(
                    () => LofreeProtocol.BuildRequest((LofreeCommand)command));
            }
        }

        [Fact]
        public void Checksum_MatchesRealResponses()
        {
            Assert.Equal(OnlineResponse[^1], LofreeProtocol.Checksum(OnlineResponse));
            Assert.Equal(BatteryResponse[^1], LofreeProtocol.Checksum(BatteryResponse));
        }

        [Fact]
        public void IsResponseTo_IgnoresOtherReports()
        {
            Assert.True(LofreeProtocol.IsResponseTo(
                BatteryResponse, LofreeCommand.BatteryLevel));
            Assert.False(LofreeProtocol.IsResponseTo(
                BatteryResponse, LofreeCommand.DeviceOnline));
            Assert.False(LofreeProtocol.IsResponseTo(
                BatteryResponse.AsSpan(0, 10), LofreeCommand.BatteryLevel));
            Assert.False(LofreeProtocol.IsResponseTo([], LofreeCommand.BatteryLevel));
        }

        [Fact]
        public void IsSuccess_ChecksStatusByte()
        {
            byte[] failed = [.. BatteryResponse];
            failed[2] = 1;

            Assert.True(LofreeProtocol.IsSuccess(BatteryResponse));
            Assert.False(LofreeProtocol.IsSuccess(failed));
        }

        [Fact]
        public void ParseOnline_ReadsConnectionFlag()
        {
            byte[] offline = [.. OnlineResponse];
            offline[6] = 0;

            Assert.True(LofreeProtocol.ParseOnline(OnlineResponse));
            Assert.False(LofreeProtocol.ParseOnline(offline));
        }

        [Fact]
        public void ParseBattery_UsesVoltage()
        {
            // 기기가 보고한 값은 55%, 전압 3925mV의 환산값은 56%
            Assert.Equal(
                new LofreeBattery(56, false),
                LofreeProtocol.ParseBattery(BatteryResponse));
        }

        [Theory]
        [InlineData(80, 80)]
        [InlineData(200, 100)]
        public void ParseBattery_WithoutVoltage_UsesReportedLevel(
            byte reported, int expected)
        {
            byte[] response = [.. BatteryResponse];
            response[6] = reported;
            response[7] = 1;
            response[8] = response[9] = 0;

            Assert.Equal(
                new LofreeBattery(expected, true),
                LofreeProtocol.ParseBattery(response));
        }

        [Theory]
        [InlineData(1, false, 1)]
        [InlineData(3050, false, 1)]
        [InlineData(3420, false, 5)]
        [InlineData(3880, false, 50)]
        [InlineData(4080, false, 95)]
        [InlineData(4110, false, 100)]
        [InlineData(4110, true, 99)]
        [InlineData(5000, false, 100)]
        public void VoltageToLevel_FollowsTable(
            int voltage, bool charging, int expected)
        {
            Assert.Equal(expected, LofreeProtocol.VoltageToLevel(voltage, charging));
        }

        [Fact]
        public void VoltageToLevel_NeverDecreasesAsVoltageRises()
        {
            int previous = 0;

            for (int voltage = 3000; voltage <= 4200; voltage++)
            {
                int level = LofreeProtocol.VoltageToLevel(voltage, false);

                Assert.InRange(level, Math.Max(1, previous), 100);
                previous = level;
            }
        }
    }
}
