param(
    [string]$OutputRoot = (Join-Path $PSScriptRoot ("../../dev/history/v1.2.0/logs/cli-marking-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))),
    [string]$Exe = (Join-Path $PSScriptRoot '../../source/bin/Debug/net10.0-windows/LiveTextMarker.exe')
)

$ErrorActionPreference = 'Stop'
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$Exe = [IO.Path]::GetFullPath($Exe)
if (Test-Path -LiteralPath $OutputRoot) { throw "新しい隔離出力フォルダーを指定してください: $OutputRoot" }
if (-not (Test-Path -LiteralPath $Exe)) { throw "Debug実行ファイルが見つかりません: $Exe" }
New-Item -ItemType Directory -Path $OutputRoot | Out-Null

$coordinateInput = Join-Path $OutputRoot 'coordinates.json'
$imageInput = Join-Path $OutputRoot 'synthetic.png'
$coordinateOutput = Join-Path $OutputRoot 'coordinates-result'
$imageOutput = Join-Path $OutputRoot 'image-result'
$japaneseOutput = Join-Path $OutputRoot 'japanese-result'

@{
    width = 900
    height = 240
    point = @{ x = 80; y = 82 }
    scope = @{ x = 0; y = 0; width = 900; height = 240 }
    lines = @(
        @{ text = '小鳥がおもちゃで遊んでいます。'; x = 40; y = 60; width = 450; height = 36 }
        @{ text = '座標付きテキストの2行目です。'; x = 40; y = 118; width = 420; height = 36 }
    )
    scale = 1
    thickness = 3
    offset = -2
    highlightOpacity = 16
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $coordinateInput -Encoding utf8

Add-Type -AssemblyName System.Drawing
$bitmap = [Drawing.Bitmap]::new(900, 240)
$graphics = [Drawing.Graphics]::FromImage($bitmap)
$font = [Drawing.Font]::new('Arial', 30, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
$japaneseFont = [Drawing.Font]::new('Yu Gothic UI', 34, [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
try {
    $graphics.Clear([Drawing.Color]::White)
    $graphics.DrawString('LiveTextMarker CLI OCR', $font, [Drawing.Brushes]::Black, 40, 70)
    $graphics.DrawString('日本語の文字認識', $japaneseFont, [Drawing.Brushes]::Black, 40, 145)
    $bitmap.Save($imageInput, [Drawing.Imaging.ImageFormat]::Png)
}
finally {
    $font.Dispose()
    $japaneseFont.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}

function Invoke-Marking([string[]]$Arguments) {
    $process = Start-Process -FilePath $Exe -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "CLI検証に失敗しました。終了コード: $($process.ExitCode)" }
}

Invoke-Marking @('--manual-marking', $coordinateInput, $coordinateOutput)
$coordinateResult = Get-Content (Join-Path $coordinateOutput 'result.json') -Raw -Encoding utf8 | ConvertFrom-Json
if (-not $coordinateResult.Passed -or $coordinateResult.InputKind -ne 'coordinates' -or $coordinateResult.Lines.Count -ne 2 -or $coordinateResult.Underlines.Count -ne 2 -or $coordinateResult.Highlights.Count -ne 2) {
    throw '座標付きテキストの結果が期待値と一致しません。'
}

Invoke-Marking @('--manual-marking', $imageInput, $imageOutput, '--point', '80,90', '--scope', '0,0,900,240', '--expect-text', 'LiveTextMarkerCLIOCR')
$imageResult = Get-Content (Join-Path $imageOutput 'result.json') -Raw -Encoding utf8 | ConvertFrom-Json
if (-not $imageResult.Passed -or $imageResult.InputKind -ne 'image' -or $imageResult.Source -ne 'OCR' -or $imageResult.Lines.Count -lt 1 -or $imageResult.Underlines.Count -lt 1 -or $imageResult.Highlights.Count -lt 1) {
    throw '合成画像OCRの結果が期待値と一致しません。'
}

Invoke-Marking @('--manual-marking', $imageInput, $japaneseOutput, '--point', '80,168', '--scope', '0,0,900,240', '--expect-text', '日本語の文字認識')
$japaneseResult = Get-Content -LiteralPath (Join-Path $japaneseOutput 'result.json') -Raw | ConvertFrom-Json
if (-not $japaneseResult.Passed -or $japaneseResult.Source -ne 'OCR' -or $japaneseResult.Lines.Count -ne 1) {
    throw '日本語の合成画像OCRの結果が期待値と一致しません。'
}

@{
    passed = $true
    cases = @(
        @{ name = '座標付きテキスト'; result = 'coordinates-result/result.json'; lines = $coordinateResult.Lines.Count }
        @{ name = '合成画像OCR'; result = 'image-result/result.json'; lines = $imageResult.Lines.Count }
        @{ name = '日本語の合成画像OCR'; result = 'japanese-result/result.json'; lines = $japaneseResult.Lines.Count }
    )
    gui = '実ホットキー・フォーカス・前面ウィンドウはこのCLI検証の対象外'
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputRoot 'summary.json') -Encoding utf8

Write-Output "PASS: 座標付きテキスト $($coordinateResult.Lines.Count)行、OneOCR英語・日本語の認識とコピー対象"
Write-Output "出力: $OutputRoot"
