namespace PCInfo.Core.Logging
{
    // 프로그램 전체에서 쓰는 로그. Initialize 전에는 아무것도 기록하지 않는다.
    public static class Log
    {
        private static FileLog? target;

        public static void Initialize(FileLog log) => target = log;

        public static void Info(string message) =>
            target?.Write("INFO", message);

        public static void Warn(string message, Exception? exception = null) =>
            target?.Write("WARN", message, exception);

        public static void Error(string message, Exception? exception = null) =>
            target?.Write("ERROR", message, exception);
    }
}
