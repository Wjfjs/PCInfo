using PCInfo.Core;
using PCInfo.Windows;

namespace PCInfo.Tests
{
    public class KeyLinkerTests
    {
        [Theory]
        [InlineData(100, 4, "4/4칸", false)]
        [InlineData(50, 4, "2/4칸", false)]
        [InlineData(25, 4, "1/4칸", true)]
        [InlineData(25, null, "25%", false)]
        [InlineData(20, null, "20%", true)]
        public void LevelText_ShowsStepsInsteadOfPercent(
            int level, int? steps, string text, bool low)
        {
            var device = new WirelessDevice("id", "A", ConnectionType.Dongle, level, true)
            {
                LevelSteps = steps
            };

            Assert.Equal(text, device.LevelText);
            Assert.Equal(low, device.IsLow);
        }

        // 실제 패드(TITAN GP7)가 보낸 응답
        private const string DongleInfo =
            "81F90101135D45085A5850435F4150500801100620221B01";
        private const string CableStatus =
            "81F901000F76D67C4C8429E507929D4A08024FCA20221B0130619630F3D4145441" +
            "1554C7799C333663FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF";

        private static byte[] Report(string hex)
        {
            var report = new byte[KeyLinkerProtocol.ReportLength];
            Convert.FromHexString(hex).CopyTo(report, 0);
            return report;
        }

        // 같은 내용이 매번 다르게 가려져 온다. 난수에 따라 쓰는 표도 다르다.
        [Theory]
        [InlineData("81F901000FBDEBB301CF62283CFF888047DF08EF", 1)]
        [InlineData("81F903000F66A64C7C94399577B2E44BF8127F74", 3)]
        [InlineData("81F905000F633FF537AF9B6B603C911B7201769D", 5)]
        [InlineData("81F907000F34F28EC278445E57F1574C49548DF3", 7)]
        [InlineData("81F90B000F906E2266DCE83A336DC628A53029BD", 11)]
        [InlineData("81F90F000F227A00B050F559B36E190FB4AEBB4E", 15)]
        public void ParseStatus_ReadsFullPadOnDongle(string hex, byte sequence)
        {
            Assert.Equal(
                new KeyLinkerStatus(4, IsCharging: false, IsWired: false),
                KeyLinkerProtocol.ParseStatus(Report(hex), sequence));
        }

        [Fact]
        public void ParseStatus_ReadsChargingPadOnCable()
        {
            Assert.Equal(
                new KeyLinkerStatus(4, IsCharging: true, IsWired: true),
                KeyLinkerProtocol.ParseStatus(Report(CableStatus), 1));
        }

        // 실제 응답(상태 8A)의 상태 값을 바꿔 다른 단계를 만든다
        [Theory]
        [InlineData(0x0A, 1, false)]
        [InlineData(0x2A, 2, false)]
        [InlineData(0x4A, 3, false)]
        [InlineData(0x8A, 4, false)]
        [InlineData(0x5A, 3, true)]
        public void ParseStatus_ReadsSteps(byte state, int steps, bool charging)
        {
            byte[] report = Report("81F901000FBDEBB301CF62283CFF888047DF08EF");
            report[13] ^= (byte)(0x8A ^ state);

            Assert.Equal(
                new KeyLinkerStatus(steps, charging, IsWired: false),
                KeyLinkerProtocol.ParseStatus(report, 1));
        }

        [Theory]
        [InlineData("81F901000FBDEBB301CF62283CFF888047DF08EF", 2)] // 다른 요청의 응답
        [InlineData("81F9010001BD", 1)] // 다른 종류의 응답
        [InlineData("81F901000FBCEBB301CF62283CFF888047DF08EF", 1)] // 풀리지 않음
        [InlineData(DongleInfo, 1)]
        [InlineData("", 0)]
        public void ParseStatus_RejectsOtherReports(string hex, byte sequence)
        {
            Assert.Null(KeyLinkerProtocol.ParseStatus(Report(hex), sequence));
        }

        [Fact]
        public void ParseModel_ReadsFirmwareNameAndId()
        {
            Assert.Equal(
                "ZXPC_APP:10062022", KeyLinkerProtocol.ParseModel(Report(DongleInfo)));
        }

        [Theory]
        [InlineData("81F90101135D45FF")] // 이름이 보고서보다 김
        [InlineData("81F901000FBDEBB301CF62283CFF888047DF08EF")]
        public void ParseModel_RejectsOtherReports(string hex)
        {
            Assert.Null(KeyLinkerProtocol.ParseModel(Report(hex)));
        }

        // 설정 변경이나 초기화 명령이 섞이지 않도록 보내는 내용을 고정한다
        [Fact]
        public void Requests_AreOnlyTheTwoKnownQueries()
        {
            Assert.Equal(Report("80F901010130"), KeyLinkerProtocol.BuildInfoRequest());
            Assert.Equal(
                Report("80F907000B66BE40709C3598732ED859"),
                KeyLinkerProtocol.BuildStatusRequest(7));
        }

        [Fact]
        public void Find_ReturnsOnlyTheCommandInterface()
        {
            const string command =
                @"\\?\HID#VID_413D&PID_2131&MI_01#7&22ca8d64&0&0000#{4d1e55b2}";

            Assert.Equal(
                [("7&22CA8D64&0&0000", command)],
                KeyLinkerGamepadProvider.Find(
                [
                    @"\\?\HID#VID_413D&PID_2131&MI_02&Col02#7&3a8e19a9&0&0001#{4d1e55b2}\KBD",
                    @"\\?\HID#VID_413D&PID_2131&IG_00#8&169282b&0&0000#{4d1e55b2}",
                    @"\\?\HID#VID_3554&PID_FB16&MI_01&Col05#7&15b0bc1e&0&0004#{4d1e55b2}",
                    command
                ]));
        }

        // 고르지 않은 패드와는 통신하지 않는다
        [Fact]
        public void Read_SkipsPadsThatAreNotAllowed()
        {
            Assert.Empty(new KeyLinkerGamepadProvider().Read(new HashSet<string> { "other" }));
        }
    }
}
