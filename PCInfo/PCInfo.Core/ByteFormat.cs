namespace PCInfo.Core
{
    public static class ByteFormat
    {
        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

        // 바이트를 읽기 쉬운 단위로 변환
        public static string Format(ulong bytes)
        {
            double size = bytes;
            int index = 0;

            while (size >= 1024 && index < Units.Length - 1)
            {
                size /= 1024;
                index++;
            }

            return $"{size:N1} {Units[index]}";
        }
    }
}
