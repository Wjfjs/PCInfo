using System.Globalization;
using System.Text;

namespace PCInfo.Core.Logging
{
    // 크기와 개수를 제한하는 파일 로그.
    // 로그를 쓰지 못해도 프로그램 동작에는 영향을 주지 않는다.
    public sealed class FileLog
    {
        private const string BaseName = "pcinfo";

        private readonly object gate = new();
        private readonly string directory;
        private readonly long maxBytes;
        private readonly int maxFiles;

        private string? lastMessage;

        // maxFiles는 지금 쓰는 파일을 포함한 개수
        public FileLog(
            string directory, long maxBytes = 512 * 1024, int maxFiles = 3)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxFiles, 1);

            this.directory = directory;
            this.maxBytes = maxBytes;
            this.maxFiles = maxFiles;
        }

        public void Write(string level, string message, Exception? exception = null)
        {
            string body = exception == null
                ? $"[{level}] {message}"
                : $"[{level}] {message}{Environment.NewLine}{exception}";

            lock (gate)
            {
                // 주기 조회가 계속 실패할 때 같은 내용이 쌓이지 않게 한다
                if (body == lastMessage)
                    return;

                try
                {
                    Directory.CreateDirectory(directory);
                    RotateIfFull();

                    string time = DateTime.Now.ToString(
                        "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

                    File.AppendAllText(
                        PathOf(0),
                        $"{time} {body}{Environment.NewLine}",
                        Encoding.UTF8);

                    lastMessage = body;
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException)
                {
                    // 디스크가 가득 찼거나 쓸 수 없는 위치
                }
            }
        }

        // pcinfo.log가 가득 차면 pcinfo.1.log, pcinfo.2.log ... 로 밀어낸다
        private void RotateIfFull()
        {
            var current = new FileInfo(PathOf(0));

            if (!current.Exists || current.Length < maxBytes)
                return;

            File.Delete(PathOf(maxFiles - 1));

            for (int i = maxFiles - 2; i >= 0; i--)
            {
                if (File.Exists(PathOf(i)))
                    File.Move(PathOf(i), PathOf(i + 1));
            }
        }

        private string PathOf(int index) => Path.Combine(
            directory,
            index == 0 ? $"{BaseName}.log" : $"{BaseName}.{index}.log");
    }
}
