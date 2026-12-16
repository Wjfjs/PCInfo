using System.Runtime.InteropServices;

namespace PCInfo.Windows
{
    // 그래픽 카드 하나 (DXGI)
    internal sealed record GpuAdapter(
        ulong DedicatedMemory, int LuidHigh, uint LuidLow)
    {
        private const uint SoftwareFlag = 2;

        // 전용 메모리가 가장 큰 그래픽 카드를 대표로 쓴다.
        // 내장 그래픽이 함께 있는 PC에서 외장 그래픽을 고르기 위해서다.
        public static GpuAdapter? FindMain() =>
            Enumerate().MaxBy(a => a.DedicatedMemory);

        // 성능 카운터의 인스턴스 이름에 쓰이는 형식
        public string InstanceKey => $"luid_0x{LuidHigh:X8}_0x{LuidLow:X8}_";

        private static unsafe List<GpuAdapter> Enumerate()
        {
            var adapters = new List<GpuAdapter>();
            Guid factoryId = new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1

            Marshal.ThrowExceptionForHR(CreateDXGIFactory1(in factoryId, out nint factory));

            try
            {
                // IDXGIFactory1::EnumAdapters1은 가상 함수 표의 12번
                var enumAdapters = (delegate* unmanaged<nint, uint, nint*, int>)
                    (*(nint**)factory)[12];

                nint adapter;

                for (uint i = 0; enumAdapters(factory, i, &adapter) >= 0; i++)
                {
                    try
                    {
                        // IDXGIAdapter1::GetDesc1은 10번
                        var getDescription = (delegate* unmanaged<nint, Description*, int>)
                            (*(nint**)adapter)[10];

                        Description d;

                        if (getDescription(adapter, &d) < 0 ||
                            (d.Flags & SoftwareFlag) != 0)
                            continue;

                        adapters.Add(new GpuAdapter(
                            d.DedicatedVideoMemory, d.LuidHigh, d.LuidLow));
                    }
                    finally
                    {
                        Marshal.Release(adapter);
                    }
                }
            }
            finally
            {
                Marshal.Release(factory);
            }

            return adapters;
        }

        // DXGI_ADAPTER_DESC1
        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct Description
        {
            public fixed char Name[128];
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public nuint DedicatedVideoMemory;
            public nuint DedicatedSystemMemory;
            public nuint SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }

        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(in Guid id, out nint factory);
    }
}
