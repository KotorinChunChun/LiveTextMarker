param()

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$project = [xml](Get-Content -LiteralPath "$root/source/LiveTextMarker.csproj" -Raw)
$current = [version]$project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$initial = $current.ToString(3)
$output = Join-Path $root ("dev/history/v$initial/logs/correction-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $output | Out-Null
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$settingsHashes = @()

foreach ($version in @($initial, "$initial.1")) {
    $fixture = Join-Path $output $version
    $source = Join-Path $fixture 'source'
    robocopy "$root/source" $source /E /XD bin obj out /XJ /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw 'ソースの隔離コピーに失敗しました。' }
    $projectPath = Join-Path $source 'LiveTextMarker.csproj'
    $copy = [xml](Get-Content -LiteralPath $projectPath -Raw)
    $copy.SelectSingleNode('/Project/PropertyGroup/Version').InnerText = $version
    $copy.Save($projectPath)
    $definition = Get-Content -LiteralPath "$root/tool.json" -Raw | ConvertFrom-Json
    $definition.version = $version
    $definition | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath "$fixture/tool.json" -Encoding utf8

    Push-Location $source
    try {
        & ./Build.ps1
        dotnet build $projectPath -c Debug --nologo
        if ($LASTEXITCODE) { throw '管理IPC検証用のビルドに失敗しました。' }
        $assembly = Join-Path $source 'bin/Debug/net10.0-windows/LiveTextMarker.dll'
        $check = Join-Path $fixture 'manual'
        $start = [Diagnostics.ProcessStartInfo]::new($dotnet)
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        foreach ($argument in @($assembly, '--manual-check', $check)) { $start.ArgumentList.Add($argument) }
        $process = [Diagnostics.Process]::Start($start)
        try {
            if (!$process.WaitForExit(15000)) {
                $process.Kill()
                throw "隔離CLI検証がタイムアウトしました: $version"
            }
            if ($process.ExitCode) { throw "隔離CLI検証に失敗しました: $version" }
            $probePid = $process.Id
        }
        finally { $process.Dispose() }
        $result = Get-Content -LiteralPath "$check/result.json" -Raw | ConvertFrom-Json
        $status = $result.status
        if (!$result.passed -or $result.captureStarted -or $result.hotkeysRegistered -or
            $result.windowTitle -cne "設定 - LiveTextMarker - ver $version" -or $status.version -cne $version -or
            $status.protocolVersion -ne 2 -or $status.requestId -cne 'version-check' -or $status.pid -ne $probePid -or
            $status.result -cne 'completed' -or !$status.ready) { throw "タイトルまたは管理IPCの応答が不正です: $version" }
        if ($definition.id -cne 'live-text-marker' -or $definition.appId -cne 'KotorinToys.LiveTextMarker' -or
            $definition.installedExecutable -cne 'LiveTextMarker.exe') { throw '製品識別が一致しません。' }
        $settingsHashes += (Get-FileHash -LiteralPath "$check/settings.json" -Algorithm SHA256).Hash
        Write-Output "PASS $version : Windowsファイル版、アセンブリ版、タイトル、管理IPC、製品ID、隔離設定"
    }
    finally { Pop-Location }
}
if ($settingsHashes[0] -ne $settingsHashes[1]) { throw '両版の合成設定が一致しません。' }

Write-Output "隔離出力: $output"
