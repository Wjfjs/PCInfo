namespace PCInfo.Windows
{
    // 보낼 수 있는 명령의 전부. 설정을 바꾸지 않는 조회 명령만 둔다.
    // 같은 채널에 쓰기(7)와 초기화(9) 명령도 있으므로 추가할 때 주의한다.
    internal enum LofreeCommand : byte
    {
        DeviceOnline = 3,
        BatteryLevel = 4
    }

    internal readonly record struct LofreeBattery(int Level, bool IsCharging);

    // Lofree Hypace의 HID 보고서를 만들고 해석한다. 장치와 통신하지 않는다.
    // 명령 형식은 공식 웹 드라이버(www.lofree.tech)와 같다.
    internal static class LofreeProtocol
    {
        public const byte ReportId = 8;
        public const int ReportLength = 17;

        // 전압(mV)별 잔량 표. 한 칸이 5%이다. (공식 웹 드라이버와 같은 값)
        private static readonly int[] VoltageTable =
        {
            3050, 3420, 3480, 3540, 3600, 3660, 3720, 3760, 3800, 3840, 3880,
            3920, 3940, 3960, 3980, 4000, 4020, 4040, 4060, 4080, 4110
        };

        public static byte[] BuildRequest(LofreeCommand command)
        {
            // 숫자를 변환해 만든 다른 명령이 기기로 나가지 않게 한다
            if (!Enum.IsDefined(command))
                throw new ArgumentOutOfRangeException(
                    nameof(command), command, "허용되지 않은 명령입니다.");

            var request = new byte[ReportLength];
            request[0] = ReportId;
            request[1] = (byte)command;
            request[^1] = Checksum(request);

            return request;
        }

        // 다른 명령의 응답이나 상태 변경 알림이 아닌지 확인
        public static bool IsResponseTo(
            ReadOnlySpan<byte> report, LofreeCommand command) =>
            report.Length == ReportLength &&
            report[0] == ReportId &&
            report[1] == (byte)command;

        // 0이 아니면 실패 응답
        public static bool IsSuccess(ReadOnlySpan<byte> response) =>
            response[2] == 0;

        public static bool ParseOnline(ReadOnlySpan<byte> response) =>
            response[6] == 1;

        public static LofreeBattery ParseBattery(ReadOnlySpan<byte> response)
        {
            bool charging = response[7] == 1;
            int voltage = (response[8] << 8) | response[9];

            int level = voltage > 0
                ? VoltageToLevel(voltage, charging)
                : Math.Min((int)response[6], 100);

            return new LofreeBattery(level, charging);
        }

        // 보고서 ID를 포함한 전체 바이트의 합이 0x55가 되도록 하는 값
        internal static byte Checksum(ReadOnlySpan<byte> report)
        {
            int sum = 0;

            foreach (byte value in report[..(ReportLength - 1)])
                sum += value;

            return (byte)(0x55 - sum);
        }

        internal static int VoltageToLevel(int voltage, bool charging)
        {
            if (voltage >= VoltageTable[^1])
                return charging ? 99 : 100;

            int upper = Array.FindIndex(VoltageTable, v => voltage < v);

            if (upper == 0)
                return 1;

            int low = VoltageTable[upper - 1];
            int high = VoltageTable[upper];

            double level =
                5.0 * (upper - 1) + 5.0 * (voltage - low) / (high - low);

            return Math.Max(1, (int)Math.Round(level));
        }
    }
}
