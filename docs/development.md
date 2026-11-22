# 開発・検証手順

`source` フォルダーでは、.NET 8 SDKとPowerShell 7（pwsh）を使用します。`Build.ps1` は自動テストとビルドを実行します。

```powershell
./Build.ps1
```

リポジトリルートから見た出力先は `source/out/LiveTextMarker/LiveTextMarker.exe` です。ビルドのみを行う場合は、`source` フォルダーで次を実行します。

```powershell
dotnet publish LiveTextMarker.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o out/LiveTextMarker
```

ビルド時のみ依存パッケージなどを取得し、実行時はオフラインです。プロジェクトは `source/LiveTextMarker.csproj`、内部名前空間とMutexもLiveTextMarkerです。設定は `%LOCALAPPDATA%/LiveTextMarker/settings.json` に保存します。新保存先に読み込める設定がない場合は、旧保存先 `%LOCALAPPDATA%/PointerUnderline/settings.json` から自動で引き継ぎます。旧設定は削除しません。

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

## 認識からマーキングまでのCLI検証

`--worker` は既存のUIA／OCR検出プロトコルです。認識結果から通常の選択・下線・塗りの計算までを一続きで確認する場合は、Debug版の `--manual-marking` を使います。この入口は実ホットキー、フォーカス、前面ウィンドウを使用しません。

画像入力では、Windows 11にインストール済みのSnipping ToolからOneOCRを読み込みます。通常起動時のモデルキャッシュは `%LOCALAPPDATA%/LiveTextMarker/models/oneocr/` に置きます。隔離CLIのキャッシュは指定出力フォルダーと同じ親フォルダーに置きます。合成画像を使う場合は、`--expect-text` に期待する文字を指定するとコピー対象まで検証できます。結果には判定だけを記録します。

改行位置も検証する場合は `--expect-copy` を使い、期待する改行を `\n` と書きます。結果JSONの `CopyLineCount` はコピー後の行数です。

```powershell
Set-Location C:/develop/KotorinToys/tools/LiveTextMarker
$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet build source/LiveTextMarker.csproj -c Debug
pwsh -File ./dev/testing/CLIマーキング検証.ps1
```

入力は、座標付きテキストのJSONまたは合成画像です。JSONの `text` は診断画像の作成にだけ使い、結果JSONには本文をコピーしません。

```powershell
$exe = (Resolve-Path ./source/bin/Debug/net8.0-windows/LiveTextMarker.exe).Path
$p = Start-Process -FilePath $exe -ArgumentList @('--manual-marking', './scenario.json', './out/coordinates') -WindowStyle Hidden -Wait -PassThru
$p.ExitCode
$p = Start-Process -FilePath $exe -ArgumentList @('--manual-marking', './synthetic.png', './out/image', '--point', '80,90', '--scope', '0,0,900,240') -WindowStyle Hidden -Wait -PassThru
$p.ExitCode
```

`scenario.json` の最小形式は次のとおりです。

```json
{
  "width": 900,
  "height": 240,
  "point": { "x": 80, "y": 82 },
  "scope": { "x": 0, "y": 0, "width": 900, "height": 240 },
  "lines": [
    { "text": "座標付きテキスト", "x": 40, "y": 60, "width": 300, "height": 36 }
  ]
}
```

出力フォルダーには `result.json`、選択領域を示す `selected.png`、下線結果の `underline.png`、塗り結果の `highlight.png` が作られます。合成画像のケースでは `result.json` の `Source` が `OCR` であること、座標ケースでは `InputKind` が `coordinates` であることを確認します。出力は対象版の `dev/history/v1.1.0/logs/<実行識別子>/` などの隔離フォルダーへ置き、通常設定・履歴・実行中アプリは変更しません。
