# PCInfo의 자원 사용을 측정한다. 결과는 docs/PERFORMANCE.md에 기록한다.
#
# 예: powershell -ExecutionPolicy Bypass -File tools/measure.ps1 -Exe <PCInfo.exe 경로>
param(
    [Parameter(Mandatory)] [string] $Exe,
    [int] $WarmupSeconds = 10,
    [int] $Seconds = 60,
    [switch] $Minimized
)

$ErrorActionPreference = 'Stop'
$watch = [Diagnostics.Stopwatch]::StartNew()
$app = Start-Process $Exe -PassThru

try {
    while ($app.MainWindowHandle -eq 0) {
        if ($app.HasExited -or $watch.Elapsed.TotalSeconds -gt 60) {
            throw 'The window did not open.'
        }
        Start-Sleep -Milliseconds 20
        $app.Refresh()
    }
    $windowMs = $watch.ElapsedMilliseconds

    if ($Minimized) {
        Add-Type -Namespace Native -Name Window -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int c);'
        Start-Sleep 2
        [void][Native.Window]::ShowWindow($app.MainWindowHandle, 6)
    }

    Start-Sleep $WarmupSeconds
    $app.Refresh()
    $cpuStart = $app.TotalProcessorTime
    $watch.Restart()
    Start-Sleep $Seconds
    $app.Refresh()

    $core = ($app.TotalProcessorTime - $cpuStart).TotalSeconds / $watch.Elapsed.TotalSeconds * 100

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
        [void]$app.CloseMainWindow()
        if (-not $app.WaitForExit(5000)) { Stop-Process -Id $app.Id }
    }
}
