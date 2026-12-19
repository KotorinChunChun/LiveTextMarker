param([switch]$FrameworkDependent)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 10 SDKをインストールしてから再実行してください。' }
$project = 'LiveTextMarker.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$definition = Get-Content -LiteralPath '../tool.json' -Raw | ConvertFrom-Json
$numeric = $null
if ($version -cnotmatch '\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2,3}\z' -or
    -not [version]::TryParse($version, [ref]$numeric) -or $numeric.Revision -eq 0 -or
    @($numeric.Major, $numeric.Minor, $numeric.Build, $numeric.Revision | Where-Object { $_ -ge 65535 }).Count) {
    throw "無効な製品バージョンです（3成分または正の第4成分が必要です）: $version"
}
if ($definition.version -cne $version) { throw 'プロジェクトのVersionとtool.jsonのversionが一致しません。' }
dotnet run --project tests/GeometryTests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw '自動テストが失敗しました。' }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$output = 'out/LiveTextMarker'
dotnet publish $project -c Release -r win-x64 --self-contained $selfContained -p:Platform=x64 -o $output
if ($LASTEXITCODE -ne 0) { throw 'ビルドが失敗しました。' }
$exe = Get-Item -LiteralPath "$output/LiveTextMarker.exe"
$file = $exe.VersionInfo
$fileVersion = [version]::new($file.FileMajorPart, $file.FileMinorPart, $file.FileBuildPart, $file.FilePrivatePart)
$assemblyVersion = [Reflection.AssemblyName]::GetAssemblyName((Get-Item -LiteralPath "$output/LiveTextMarker.dll").FullName).Version
$expected = if ($numeric.Revision -lt 0) { [version]::new($numeric.Major, $numeric.Minor, $numeric.Build, 0) } else { $numeric }
if ($file.ProductName -cne $definition.name -or $fileVersion -ne $expected -or $assemblyVersion -ne $expected) {
    throw '生成したEXE・アセンブリの製品名または版が製品定義と一致しません。'
}
Write-Host '出力: out/LiveTextMarker/LiveTextMarker.exe。関連ファイルを同じフォルダーに置いて起動してください。'
