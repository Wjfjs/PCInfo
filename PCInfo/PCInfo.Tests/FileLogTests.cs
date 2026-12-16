using PCInfo.Core.Logging;

namespace PCInfo.Tests
{
    public sealed class FileLogTests : IDisposable
    {
        private readonly string directory = Path.Combine(
            Path.GetTempPath(), "PCInfo.Tests-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }

        private string Current => Path.Combine(directory, "pcinfo.log");

        [Fact]
        public void Write_CreatesDirectoryAndIncludesException()
        {
            new FileLog(directory).Write(
                "ERROR", "조회 실패", new IOException("원인"));

            string text = File.ReadAllText(Current);
            Assert.Contains("[ERROR] 조회 실패", text);
            Assert.Contains("원인", text);
        }

        [Fact]
        public void Write_SkipsConsecutiveDuplicates()
        {
            var log = new FileLog(directory);

            log.Write("WARN", "같은 오류");
            log.Write("WARN", "같은 오류");
            log.Write("INFO", "다른 내용");
            log.Write("WARN", "같은 오류");

            Assert.Equal(3, File.ReadAllLines(Current).Length);
        }

        [Fact]
        public void Write_LimitsFileSizeAndCount()
        {
            var log = new FileLog(directory, maxBytes: 200, maxFiles: 3);

            for (int i = 0; i < 100; i++)
                log.Write("INFO", $"기록 {i}");

            string[] files = Directory.GetFiles(directory);

            Assert.Equal(3, files.Length);
            Assert.All(files, f => Assert.InRange(new FileInfo(f).Length, 1, 400));
            Assert.Contains("기록 99", File.ReadAllText(Current));
        }

        [Fact]
        public void Write_IgnoresUnwritableLocation()
        {
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "file");
            File.WriteAllText(file, "");

            // 폴더를 만들 수 없는 경로
            new FileLog(file).Write("INFO", "기록");
        }
    }
}
