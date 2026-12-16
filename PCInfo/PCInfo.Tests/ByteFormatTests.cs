using PCInfo.Core;

namespace PCInfo.Tests
{
    public class ByteFormatTests
    {
        [Theory]
        [InlineData(0UL, "B")]
        [InlineData(1UL << 10, "KB")]
        [InlineData(1UL << 20, "MB")]
        [InlineData(1UL << 30, "GB")]
        [InlineData(1UL << 40, "TB")]
        public void Format_UsesEveryUnit(ulong bytes, string unit)
        {
            string number = (bytes == 0 ? 0.0 : 1.0).ToString("N1");

            Assert.Equal($"{number} {unit}", ByteFormat.Format(bytes));
        }

        [Fact]
        public void Format_StaysInLargestUnit()
        {
            Assert.Equal(
                $"{2048.0:N1} TB", ByteFormat.Format(2048UL << 40));
        }
    }
}
