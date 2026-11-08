# 開発・検証手順

`source` フォルダーで.NET 8 SDKとPowerShell 7（pwsh）を使用します。`Build.ps1` は自動テストとビルドを実行します。

```powershell
./Build.ps1
```

リポジトリルートから見た出力は `source/out/LiveTextMarker/LiveTextMarker.exe` です。ビルドのみを行う場合は、`source` フォルダーで次を実行します。

```powershell
dotnet publish LiveTextMarker.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o out/LiveTextMarker
```

ビルド時のみ依存パッケージ等を取得し、実行時はオフラインです。プロジェクトは `source/LiveTextMarker.csproj`、内部名前空間とMutexもLiveTextMarkerです。設定は `%LOCALAPPDATA%/LiveTextMarker/settings.json` に保存します。新保存先に読み込める設定がない場合は、旧保存先 `%LOCALAPPDATA%/PointerUnderline/settings.json` から自動で引き継ぎます。旧設定は削除しません。

現行仕様は [仕様書](仕様.md)、実測済み・未測定の範囲は [確認記録](../VALIDATION.md) を参照してください。


## 隔離したCLI検証と説明画像

```powershell
$env:DOTNET_ROLL_FORWARD = 'Major' # .NET 8未導入で.NET 10を使う検証時だけ
 dotnet run --project source/tests/GeometryTests.csproj
 dotnet build source/LiveTextMarker.csproj -c Debug
 .\source\bin\Debug\net8.0-windows\LiveTextMarker.exe --manual-check C:\path\to\new-check
 .\source\bin\Debug\net8.0-windows\LiveTextMarker.exe --manual-preview C:\path\to\new-preview
```

出力先は未作成の専用フォルダーに限ります。設定保存・操作可否・開始停止をCLIで確認してから撮影します。撮影入口はDebug限定で、実設定の読書き・トレイ常駐・管理IPC・ホットキー登録・認識タイマーを使用しません。サンプルは共通Geometryで描画し、UIA/OCR認識の証拠とは区別します。
