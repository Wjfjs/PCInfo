namespace PCInfo.Core
{
    // 여러 공급자가 찾은 기기를 하나의 목록으로 합친다.
    public static class DeviceMerger
    {
        public static IReadOnlyList<WirelessDevice> Merge(
            IEnumerable<WirelessDevice> found,
            IReadOnlySet<string>? allowedIds = null)
        {
            List<WirelessDevice> devices = found.ToList();

            // 블루투스 기기를 케이블로 꽂으면 블루투스 연결은 끊기므로,
            // 끊긴 블루투스 항목 자리에 유선 항목을 넣어
            // 같은 기기가 두 번 나오지 않게 한다
            foreach (WirelessDevice wired in devices.Where(d =>
                d.Connection == ConnectionType.Wired &&
                d.BluetoothNamePrefix != null).ToList())
            {
                int index = devices.FindIndex(d =>
                    !d.IsConnected &&
                    d.Connection == ConnectionType.Bluetooth &&
                    d.Name.StartsWith(
                        wired.BluetoothNamePrefix!,
                        StringComparison.OrdinalIgnoreCase));

                if (index < 0)
                    continue;

                WirelessDevice replaced = wired with
                {
                    Id = devices[index].Id,
                    Name = devices[index].Name
                };

                devices.RemoveAt(index);
                devices.Remove(wired);
                devices.Add(replaced);
            }

            // 합친 뒤에 걸러야, 블루투스로 고른 기기를 케이블로 꽂아도 계속 보인다
            return devices
                .Where(d => allowedIds?.Contains(d.Id) ?? true)
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.Id, StringComparer.Ordinal)
                .ToList();
        }
    }
}
