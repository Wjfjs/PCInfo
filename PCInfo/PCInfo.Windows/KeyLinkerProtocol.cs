using System.Text;

namespace PCInfo.Windows
{
    // 패드가 알려준 상태. 잔량은 25, 50, 75, 100% 중 하나로만 나온다.
    internal sealed record KeyLinkerStatus(int Level, bool IsCharging, bool IsWired);

    // KeyLinker 계열 게임 패드(413D:2131)가 쓰는 보고서의 형식.
    // 보낼 수 있는 것은 아래의 조회 두 가지뿐이다. 같은 채널에 설정 변경과 초기화
    // 명령도 있으므로 다른 명령을 추가하지 않는다.
    internal static class KeyLinkerProtocol
    {
        public const int ReportLength = 64;

        // 패드가 알려주는 가장 낮은 잔량
        public const int LowestLevel = 25;

        private const byte OutputId = 0x80;
        private const byte InputId = 0x81;
        private const byte Marker = 0xF9;

        // 내용은 [5]부터 시작하고 길이는 [4]에 있다
        private const int HeaderLength = 5;
        private const int StatusLength = 15;

        // 상태 조회. 이미 가려진 형태이며, 제조사 프로그램이 주기적으로 보내는 것과 같다
        private static readonly byte[] StatusQuery =
            Convert.FromHexString("66BE40709C3598732ED859");

        // 응답은 매번 다른 난수로 가려져 온다. 난수에서 만든 값에 자리마다 다른 수를
        // 더하고(Add) XOR하면 원래 값이 나온다. 표는 두 벌이고 난수가 정한다.
        private sealed record Table(
            byte Mask, (byte Add, byte Xor)[] Header, (byte Add, byte Xor) State);

        private static readonly Table[] Tables =
        [
            new(24, [(47, 0xF5), (104, 0x6A), (65, 0xE9)], (8, 0x54)),
            new(40, [(79, 0x0D), (18, 0x0E), (61, 0xA9)], (114, 0x27))
        ];

        public static byte[] BuildInfoRequest() =>
            BuildReport([OutputId, Marker, 1, 1, 1, 0x30]);

        public static byte[] BuildStatusRequest(byte sequence) =>
            BuildReport(
                [OutputId, Marker, sequence, 0, (byte)StatusQuery.Length, .. StatusQuery]);

        // 모델을 구분하는 값. 장치 정보 응답이 아니면 null
        public static string? ParseModel(ReadOnlySpan<byte> report)
        {
            // [5] 머리말 2바이트, 이름 길이, 이름, 버전 2바이트, 제조사와 모델 4바이트
            if (report.Length != ReportLength ||
                report[0] != InputId || report[1] != Marker || report[3] != 1)
                return null;

            int nameLength = report[7];
            int model = 8 + nameLength + 2;

            if (model + 4 > HeaderLength + report[4] || model + 4 > ReportLength)
                return null;

            return Encoding.ASCII.GetString(report.Slice(8, nameLength)) + ":" +
                Convert.ToHexString(report.Slice(model, 4));
        }

        // sequence로 보낸 상태 조회의 응답이 아니거나 풀리지 않으면 null
        public static KeyLinkerStatus? ParseStatus(
            ReadOnlySpan<byte> report, byte sequence)
        {
            if (report.Length != ReportLength ||
                report[0] != InputId || report[1] != Marker ||
                report[2] != sequence || report[4] != StatusLength)
                return null;

            ReadOnlySpan<byte> data = report.Slice(HeaderLength, StatusLength);
            byte random = data[3];
            Table table = Tables[(random >> 1) & 1];

            byte Decode(byte value, (byte Add, byte Xor) key) =>
                (byte)(value ^ (byte)((random ^ table.Mask) + key.Add) ^ key.Xor);

            // 명령, 길이, 일련번호는 항상 같다. 0이 아니면 형식이 다른 패드이다
            for (int i = 0; i < table.Header.Length; i++)
            {
                if (Decode(data[i], table.Header[i]) != 0)
                    return null;
            }

            byte state = Decode(data[8], table.State);

            // 위의 세 비트가 네 단계를 뜻한다. 제조사 프로그램과 같은 퍼센트로 바꾼다
            int level =
                (state & 0x80) != 0 ? 100 :
                (state & 0x40) != 0 ? 75 :
                (state & 0x20) != 0 ? 50 : LowestLevel;

            // 동글은 남는 자리를 0으로 채우지만, 케이블로 연결한 패드는 채우지 않는다
            bool wired = report[(HeaderLength + StatusLength)..].ContainsAnyExcept((byte)0);

            return new KeyLinkerStatus(level, (state & 0x10) != 0, wired);
        }

        private static byte[] BuildReport(ReadOnlySpan<byte> content)
        {
            var report = new byte[ReportLength];
            content.CopyTo(report);
            return report;
        }
    }
}
