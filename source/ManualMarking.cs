#if DEBUG
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;

namespace LiveTextMarker;

internal static class ManualMarking
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    internal static void Run(string[] args)
    {
        if (args.Length < 2)
            throw new ArgumentException("使い方: --manual-marking <画像または座標JSON> <新しい出力フォルダー> [オプション]");

        var input = Path.GetFullPath(args[0]);
        var output = Path.GetFullPath(args[1]);
        if (!File.Exists(input))
            throw new FileNotFoundException("入力ファイルが見つかりません。", input);
        if (Directory.Exists(output))
            throw new IOException("新しい専用出力フォルダーを指定してください。: " + output);

        Directory.CreateDirectory(output);
        var overrides = ParseOverrides(args[2..]);
        using var source = LoadSource(input, overrides, out var scenario, out var inputKind);
        var detection = inputKind == "coordinates"
            ? DetectCoordinates(scenario!, overrides)
            : DetectImage(source, overrides, Path.Combine(Path.GetDirectoryName(output)!, "oneocr-cache"));

        var scope = detection.Scope ?? scenario?.Scope?.ToBox() ?? new Box(0, 0, source.Width, source.Height);
        var rows = Geometry.ClipRows(detection.Lines ?? (detection.Bounds is { } bound ? new[] { bound } : Array.Empty<Box>()), scope);
        var point = overrides.Point ?? scenario?.Point.ToPoint() ?? new Point(source.Width / 2, source.Height / 2);
        var selected = detection.Bounds ?? Geometry.Pick(rows, point.X, point.Y);
        var scale = overrides.Scale ?? scenario?.Scale ?? 1;
        var thickness = overrides.Thickness ?? scenario?.Thickness ?? 3;
        var offset = overrides.Offset ?? scenario?.Offset ?? -2;
        var opacity = overrides.Opacity ?? scenario?.HighlightOpacity ?? 16;
        var screen = new Box(0, 0, source.Width, source.Height).Intersect(scope);
        var underlines = rows.Select(row => Geometry.Mark(row, screen, false, scale, thickness, offset)).Where(IsDrawable).ToArray();
        var highlights = rows.Select(row => Geometry.Mark(row, screen, true, scale, thickness, offset)).Where(IsDrawable).ToArray();
        var markedRows = rows.Where(row => IsDrawable(Geometry.Mark(row, screen, false, scale, thickness, offset))).ToArray();
        var detectedText = Geometry.MarkedText(detection.TextParts ?? Array.Empty<DetectedText>(), screen, markedRows, scope);
        var checks = new List<ManualCheck>
        {
            new ManualCheck("入力キャンバス", source.Width >= 2 && source.Height >= 2),
            new ManualCheck("選択領域", selected is { } picked && Geometry.NearText(picked, point.X, point.Y)),
            new ManualCheck("下線結果", underlines.Length == rows.Length && underlines.All(IsDrawable)),
            new ManualCheck("塗り結果", highlights.Length == rows.Length && highlights.All(IsDrawable))
        };
        if (overrides.ExpectedText is { } expected)
        {
            static string IgnoreSpacing(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
            var matches = overrides.ExpectCopyLayout
                ? detectedText.Split('\n').Select(IgnoreSpacing).SequenceEqual(expected.Split("\\n").Select(IgnoreSpacing))
                : IgnoreSpacing(detectedText) == IgnoreSpacing(expected);
            checks.Add(new ManualCheck("コピー対象の文字", matches));
        }
        var result = new ManualMarkingResult(
            inputKind,
            detection.Source,
            scope,
            selected,
            rows,
            underlines,
            highlights,
            detectedText.Length == 0 ? 0 : detectedText.Split('\n').Length,
            detection.Error,
            checks.ToArray(),
            checks.All(check => check.Passed));

        File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(result, JsonOptions));
        SaveDiagnosticImage(source, Path.Combine(output, "selected.png"), selected, null, null);
        SaveDiagnosticImage(source, Path.Combine(output, "underline.png"), selected, underlines, null);
        SaveDiagnosticImage(source, Path.Combine(output, "highlight.png"), selected, null, highlights, Geometry.HighlightAlpha(opacity));

        Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
        Console.WriteLine(result.Passed ? "PASS: 認識結果から選択領域・下線・塗りを検証しました。" : "FAIL: 認識結果またはマーキング結果を検証できませんでした。");
        Environment.ExitCode = result.Passed ? 0 : 1;
    }

    private static Detection DetectCoordinates(ManualScenario scenario, ManualOverrides overrides)
    {
        var scope = overrides.Scope ?? scenario.Scope?.ToBox() ?? new Box(0, 0, scenario.Width, scenario.Height);
        var rows = Geometry.ClipRows(Geometry.MergeRows(scenario.Lines.Select(line => line.ToBox())), scope);
        var point = overrides.Point ?? scenario.Point.ToPoint();
        var selected = Geometry.Pick(rows, point.X, point.Y);
        return new Detection(selected, "座標", Lines: rows, Scope: scope, ScopeId: "manual-coordinate-scope");
    }

    private static Detection DetectImage(Bitmap source, ManualOverrides overrides, string ocrCache)
    {
        if (overrides.Point is not { } point)
            throw new ArgumentException("画像入力には --point x,y を指定してください。");

        var scope = overrides.Scope ?? new Box(0, 0, source.Width, source.Height);
        using var detector = new Detector(ocrCache);
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Png);
        return detector.Ocr(new Request("ocr", point.X, point.Y, Convert.ToBase64String(stream.ToArray()), Scope: scope, ScopeId: "manual-image-scope"));
    }

    private static Bitmap LoadSource(string input, ManualOverrides overrides, out ManualScenario? scenario, out string inputKind)
    {
        if (Path.GetExtension(input).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            scenario = JsonSerializer.Deserialize<ManualScenario>(File.ReadAllText(input), JsonOptions)
                ?? throw new InvalidDataException("座標JSONを読み取れません。");
            ValidateScenario(scenario);
            inputKind = "coordinates";
            return CreateCoordinateImage(scenario);
        }

        scenario = null;
        inputKind = "image";
        using var loaded = new Bitmap(input);
        var bitmap = new Bitmap(loaded.Width, loaded.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.DrawImageUnscaled(loaded, 0, 0);
        return bitmap;
    }

    private static Bitmap CreateCoordinateImage(ManualScenario scenario)
    {
        var bitmap = new Bitmap(scenario.Width, scenario.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);
        using var font = new Font("Yu Gothic UI", 22, FontStyle.Regular, GraphicsUnit.Pixel);
        foreach (var line in scenario.Lines)
        {
            if (string.IsNullOrEmpty(line.Text))
                continue;
            TextRenderer.DrawText(graphics, line.Text, font, new Point((int)line.X, (int)line.Y), Color.Black, TextFormatFlags.NoPadding);
        }
        return bitmap;
    }

    private static void SaveDiagnosticImage(Bitmap source, string path, Box? selected, Box[]? underlines, Box[]? highlights, byte alpha = 255)
    {
        using var bitmap = new Bitmap(source);
        using var graphics = Graphics.FromImage(bitmap);
        if (selected is { } picked && picked.Valid)
        {
            using var pen = new Pen(Color.FromArgb(180, 38, 107, 255), 2);
            graphics.DrawRectangle(pen, (float)picked.X, (float)picked.Y, (float)picked.Width, (float)picked.Height);
        }

        var boxes = underlines ?? highlights ?? Array.Empty<Box>();
        using var brush = new SolidBrush(highlights != null ? Color.FromArgb(alpha, Color.Gold) : Color.FromArgb(255, 239, 45, 56));
        foreach (var box in boxes.Where(IsDrawable))
            graphics.FillRectangle(brush, (float)box.X, (float)box.Y, (float)box.Width, (float)box.Height);
        bitmap.Save(path, ImageFormat.Png);
    }

    private static ManualOverrides ParseOverrides(string[] args)
    {
        var result = new ManualOverrides();
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            if (name is "--point" or "--scope" or "--expect-text" or "--expect-copy")
            {
                if (++i >= args.Length) throw new ArgumentException(name + " の値がありません。");
                if (name == "--point") result.Point = ParsePoint(args[i]);
                else if (name == "--scope") result.Scope = ParseBox(args[i]);
                else
                {
                    result.ExpectedText = args[i];
                    result.ExpectCopyLayout = name == "--expect-copy";
                }
            }
            else if (name is "--scale" or "--thickness" or "--offset" or "--opacity")
            {
                if (++i >= args.Length) throw new ArgumentException(name + " の値がありません。");
                if (name == "--scale") result.Scale = double.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
                else if (name == "--thickness") result.Thickness = int.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
                else if (name == "--offset") result.Offset = double.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
                else result.Opacity = int.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture);
            }
            else throw new ArgumentException("未対応のオプションです: " + name);
        }
        if (result.Scale is <= 0 or > 8) throw new ArgumentException("--scale は0より大きく8以下で指定してください。");
        if (result.Thickness is < 1 or > 12) throw new ArgumentException("--thickness は1から12で指定してください。");
        if (result.Opacity is < 8 or > 30) throw new ArgumentException("--opacity は8から30で指定してください。");
        return result;
    }

    private static Point ParsePoint(string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var x) || !int.TryParse(parts[1], out var y))
            throw new ArgumentException("座標は x,y 形式で指定してください: " + value);
        return new Point(x, y);
    }

    private static Box ParseBox(string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4 || !double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) || !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width) || !double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var height))
            throw new ArgumentException("矩形は x,y,width,height 形式で指定してください: " + value);
        return new Box(x, y, width, height);
    }

    private static void ValidateScenario(ManualScenario scenario)
    {
        if (scenario.Width < 2 || scenario.Height < 2 || scenario.Point is null || scenario.Lines is null || scenario.Lines.Length == 0)
            throw new InvalidDataException("座標JSONには2px以上のキャンバスと1行以上のlinesが必要です。");
        if (scenario.Point.X < 0 || scenario.Point.Y < 0 || scenario.Point.X >= scenario.Width || scenario.Point.Y >= scenario.Height)
            throw new InvalidDataException("pointがキャンバス外です。");
        var scope = scenario.Scope?.ToBox() ?? new Box(0, 0, scenario.Width, scenario.Height);
        if (!scope.Valid) throw new InvalidDataException("scopeが不正です。");
    }

    private static bool IsDrawable(Box box) => box.Valid && box.Width > 0 && box.Height > 0;

    private sealed class ManualOverrides
    {
        public Point? Point { get; set; }
        public Box? Scope { get; set; }
        public string? ExpectedText { get; set; }
        public bool ExpectCopyLayout { get; set; }
        public double? Scale { get; set; }
        public int? Thickness { get; set; }
        public double? Offset { get; set; }
        public int? Opacity { get; set; }
    }

    private sealed record ManualScenario(int Width, int Height, ManualPoint Point, ManualRect? Scope, ManualCoordinateLine[] Lines, double Scale = 1, int Thickness = 3, double Offset = -2, int HighlightOpacity = 16);
    private sealed record ManualPoint(int X, int Y) { public Point ToPoint() => new(X, Y); }
    private sealed record ManualRect(double X, double Y, double Width, double Height) { public Box ToBox() => new(X, Y, Width, Height); }
    private sealed record ManualCoordinateLine(string? Text, double X, double Y, double Width, double Height) { public Box ToBox() => new(X, Y, Width, Height); }
    private sealed record ManualCheck(string Name, bool Passed);
    private sealed record ManualMarkingResult(string InputKind, string Source, Box Scope, Box? Selected, Box[] Lines, Box[] Underlines, Box[] Highlights, int CopyLineCount, string? Error, ManualCheck[] Checks, bool Passed);
}
#endif
