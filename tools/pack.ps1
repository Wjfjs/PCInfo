# 설치 파일과 업데이트 파일을 만든다. 로컬과 GitHub Actions에서 같은 방법을 쓴다.
#
#   powershell -ExecutionPolicy Bypass -File tools/pack.ps1
#
# 버전은 git 태그(v1.2.0)에서 정해진다. -Version으로 바꿀 수 있지만 시험용이다.
param(
    [string]$Output = 'artifacts\release',
    [string]$Version,

    # 업데이트를 시험할 때 GitHub 대신 볼 폴더. 배포할 파일에는 쓰지 않는다
    [string]$UpdateSource,

    # signtool에 넘길 서명 옵션 (예: '/a /fd sha256 /tr <시각 서버> /td sha256').
    # 비우면 서명하지 않는다
    [string]$SignParams
)

$ErrorActionPreference = 'Stop'

function Invoke-Tool([string]$name, [string[]]$arguments) {
    & $name $arguments

    if ($LASTEXITCODE -ne 0) {
        throw "$name $($arguments[0]) 실패 (종료 코드 $LASTEXITCODE)"
    }
}

# CHANGELOG.md에서 이 버전의 내용만 꺼낸다
function Get-ReleaseNotes([string]$version) {
    $heading = if ($version.Contains('-')) { 'Unreleased' } else { $version }
    $text = [IO.File]::ReadAllText("$root\CHANGELOG.md")
    $match = [regex]::Match(
        $text, "(?ms)^## \[$([regex]::Escape($heading))\][^\r\n]*\r?\n(.*?)(?=^## |\z)")

    if (-not $match.Success) {
        throw "CHANGELOG.md에 [$heading] 항목이 없습니다."
    }

    $match.Groups[1].Value.Trim()
}

$root = Split-Path $PSScriptRoot
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
Push-Location $root

try {
    $publish = "$root\artifacts\publish"

    if (Test-Path $publish) {
        Remove-Item $publish -Recurse -Force
    }

    $arguments = @(
        'publish', 'PCInfo/PCInfo.App', '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true', '-p:PublishReadyToRun=true', '-o', $publish)

    if ($Version) { $arguments += "-p:MinVerVersionOverride=$Version" }
    if ($UpdateSource) { $arguments += "-p:UpdateSource=$UpdateSource" }

    Invoke-Tool dotnet $arguments

    $built = (Get-Item "$publish\PCInfo.exe").VersionInfo.ProductVersion.Split('+')[0]
    $notes = "$root\artifacts\release-notes.md"
    [IO.File]::WriteAllText($notes, (Get-ReleaseNotes $built))

    # 설치 폴더 이름이 된다(%LOCALAPPDATA%\Wjfjs.PCInfo). 제거할 때 통째로 지워지므로
    # 로그가 있는 %LOCALAPPDATA%\PCInfo와 달라야 하고, 배포한 뒤에는 바꾸지 않는다.
    $arguments = @(
        'vpk', 'pack', '--packId', 'Wjfjs.PCInfo', '--packVersion', $built,
        '--packDir', $publish, '--mainExe', 'PCInfo.exe',
        '--runtime', 'win10-x64', '--packTitle', 'PCInfo', '--packAuthors', 'Wjfjs',
        '--icon', 'PCInfo/PCInfo.App/PCInfo.ico',
        '--releaseNotes', $notes, '--noPortable', '--outputDir', $Output)

    if ($SignParams) { $arguments += @('--signParams', $SignParams) }

    Invoke-Tool dotnet @('tool', 'restore')
    Invoke-Tool dotnet $arguments

    if (-not $SignParams) {
        Write-Host '서명하지 않았습니다. 설치할 때 SmartScreen 경고가 나올 수 있습니다.'
    }

    Write-Host "PCInfo $built -> $Output"
}
finally {
    Pop-Location
}
