# PCInfo의 자원 사용을 측정한다. 결과는 docs/PERFORMANCE.md에 기록한다.
#
# 예: powershell -ExecutionPolicy Bypass -File tools/measure.ps1 -Exe <PCInfo.exe 경로>
param(
    [Parameter(Mandatory)] [string] $Exe,
    [int] $WarmupSeconds = 10,
    [int] $Seconds = 60,
    [switch] $Minimized,
    # 창 없이 트레이와 오버레이만 있는 상태.
    # 자동 실행은 10초 뒤에 조회를 시작하므로 WarmupSeconds를 15 이상으로 준다
    [switch] $Tray
)

$ErrorActionPreference = 'Stop'

Add-Type -Namespace Native -Name Api -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c);
[DllImport("user32.dll")] public static extern bool IsIconic(System.IntPtr h);
[DllImport("kernel32.dll")] public static extern bool QueryProcessCycleTime(System.IntPtr h, out ulong c);
'@

# 프로세스의 CPU 시간은 15.6ms 단위로 집계되어, 잠깐씩 깨어나는 프로그램은
# 실제보다 훨씬 작거나 크게 나온다. 그래서 CPU 사이클을 센다.
function Get-Cycles($process) {
    [uint64] $cycles = 0
    if (-not [Native.Api]::QueryProcessCycleTime($process.Handle, [ref] $cycles)) {
        throw 'Could not read the cycle count.'
    }
    $cycles
}

$hz = (Get-CimInstance Win32_Processor | Select-Object -First 1).MaxClockSpeed * 1e6
if (Get-Process PCInfo -ErrorAction SilentlyContinue) {
    throw 'PCInfo is already running. Exit it from the tray first.'
}

$watch = [Diagnostics.Stopwatch]::StartNew()
$app = if ($Tray) { Start-Process $Exe '--autostart' -PassThru } else { Start-Process $Exe -PassThru }

try {
    while (-not $Tray -and $app.MainWindowHandle -eq 0) {
        if ($app.HasExited -or $watch.Elapsed.TotalSeconds -gt 60) {
            throw 'The window did not open.'
        }
        Start-Sleep -Milliseconds 20
        $app.Refresh()
    }
    $windowMs = if ($Tray) { $null } else { $watch.ElapsedMilliseconds }

    if ($Minimized) {
        Start-Sleep 2
        [void][Native.Api]::ShowWindow($app.MainWindowHandle, 6)
    }

    Start-Sleep $WarmupSeconds
    $app.Refresh()
    $start = Get-Cycles $app
    $watch.Restart()
    Start-Sleep $Seconds
    $app.Refresh()

    $core = ((Get-Cycles $app) - $start) / $hz / $watch.Elapsed.TotalSeconds * 100

    # 측정하는 동안 누군가 창을 조작했으면 결과를 쓸 수 없다
    if (-not $Tray -and
        [Native.Api]::IsIconic($app.MainWindowHandle) -ne [bool] $Minimized) {
        throw 'The window state changed during the measurement.'
    }

    [pscustomobject]@{
        WindowMs         = $windowMs
        CpuOneCorePct    = [math]::Round($core, 2)
        CpuTotalPct      = [math]::Round($core / [Environment]::ProcessorCount, 3)
        WorkingSetMB     = [math]::Round($app.WorkingSet64 / 1MB, 1)
        PrivateMB        = [math]::Round($app.PrivateMemorySize64 / 1MB, 1)
        Handles          = $app.HandleCount
        Threads          = $app.Threads.Count
    } | Format-List
}
finally {
    if (-not $app.HasExited) {
        Start-Process $Exe '--exit' -Wait
        if (-not $app.WaitForExit(5000)) { Stop-Process -Id $app.Id }
    }
}
