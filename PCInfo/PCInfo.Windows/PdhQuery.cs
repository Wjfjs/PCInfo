using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PCInfo.Windows
{
    // Windows 성능 카운터(PDH) 조회.
    // 비율 값은 두 번 수집해야 계산되므로 첫 Collect는 false를 돌려준다.
    internal sealed unsafe class PdhQuery : IDisposable
    {
        public delegate void ValueHandler(ReadOnlySpan<char> instance, double value);

        // 너무 짧은 구간은 부정확하고, 오래 쉰 뒤의 평균은 현재 값이 아니다
        private const long MinGapMs = 200;
        private const long MaxGapMs = 5000;

        private const uint MoreData = 0x800007D2;
        private const uint FormatDouble = 0x200;
        private const uint NoCap100 = 0x8000;

        private nint query;
        private long? lastCollect;
        private byte[] buffer = [];

        public PdhQuery() => Check(PdhOpenQueryW(null, 0, out query));

        // 경로는 Windows 언어와 관계없이 영어로 쓴다
        public nint Add(string path)
        {
            Check(PdhAddEnglishCounterW(query, path, 0, out nint counter));
            return counter;
        }

        // 값을 읽을 수 있으면 true
        public bool Collect()
        {
            long now = Environment.TickCount64;
            long? gap = now - lastCollect;

            if (gap < MinGapMs)
                return false;

            Check(PdhCollectQueryData(query));
            lastCollect = now;

            return gap <= MaxGapMs;
        }

        // 와일드카드 카운터의 인스턴스별 값
        public void Read(nint counter, ValueHandler handler)
        {
            uint size = (uint)buffer.Length;
            uint count;
            uint status;

            // 필요한 크기를 묻는 사이에 인스턴스가 늘 수 있어 다시 시도한다
            while (true)
            {
                fixed (byte* pointer = buffer)
                    status = PdhGetFormattedCounterArrayW(
                        counter, FormatDouble | NoCap100, ref size, out count, pointer);

                if (status != MoreData)
                    break;

                buffer = new byte[size + size / 4];
                size = (uint)buffer.Length;
            }

            Check(status);

            fixed (byte* pointer = buffer)
            {
                var items = (Item*)pointer;

                for (uint i = 0; i < count; i++)
                {
                    // 0과 1만 올바른 값이다 (그 사이 끝난 프로세스 등은 제외)
                    if (items[i].Value.Status <= 1)
                        handler(
                            MemoryMarshal.CreateReadOnlySpanFromNullTerminated(items[i].Name),
                            items[i].Value.Double);
                }
            }
        }

        public void Dispose()
        {
            if (query != 0)
                _ = PdhCloseQuery(query);

            query = 0;
        }

        private static void Check(uint status)
        {
            if (status != 0)
                throw new Win32Exception(
                    (int)status, $"성능 카운터 오류 0x{status:X8}");
        }

        // PDH_FMT_COUNTERVALUE_ITEM_W
        [StructLayout(LayoutKind.Sequential)]
        private struct Item
        {
            public char* Name;
            public ItemValue Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ItemValue
        {
            public uint Status;
            public double Double;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(
            string? source, nint userData, out nint query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(
            nint query, string path, nint userData, out nint counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(nint query);

        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterArrayW(
            nint counter, uint format, ref uint size, out uint count, byte* items);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(nint query);
    }
}
