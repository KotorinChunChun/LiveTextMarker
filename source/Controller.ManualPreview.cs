#if DEBUG
using System.Drawing;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Forms;
using KotorinToys.Integration;
namespace LiveTextMarker;
internal sealed partial class Controller
{
    internal static void RunManual(string output, bool check)
    {
        if (Directory.Exists(output)) throw new IOException("新しい専用フォルダーを指定してください。");
        Directory.CreateDirectory(output);
        using var controller = new Controller(new Settings(), value =>
            File.WriteAllText(Path.Combine(output, "settings.json"), JsonSerializer.Serialize(value)), isolated: true);
        if (check)
        {
            void CheckTray(string mode, string action)
            {
                if (controller.tray.Text != $"LiveTextMarker — {mode}" || controller.trayToggle.Text != action)
                    throw new Exception("通知領域の状態と操作が不一致: " + mode);
            }

            CheckTray("Ctrl待機中", "常時表示を開始");
            controller.ctrlOnly.Checked = false;
            CheckTray("認識停止中", "常時表示を開始");
            controller.trayToggle.PerformClick();
            CheckTray("常時表示中", "常時表示を停止");
            controller.ctrlOnly.Checked = true;
            CheckTray("常時表示中", "常時表示を停止");
            controller.trayToggle.PerformClick();
            CheckTray("Ctrl待機中", "常時表示を開始");
            controller.displayMode.SelectedIndex = 1;
            if (controller.thickness.Enabled || !controller.opacity.Enabled) throw new Exception("塗りの操作可否");
            controller.displayMode.SelectedIndex = 0;
            if (!controller.thickness.Enabled || controller.opacity.Enabled) throw new Exception("下線の操作可否");
            controller.SetEnabled(true);
            if (!controller.enabled || controller.timer.Enabled) throw new Exception("隔離起動");
            controller.ToggleFromHotkey();
            CheckTray("Ctrl待機中", "常時表示を開始");
            if (controller.ReadActivation(true) || controller.ReadActivation(true)) throw new Exception("停止キーのCtrlで再表示");
            if (controller.ReadActivation(false) || !controller.ReadActivation(true)) throw new Exception("Ctrlの押し直し");
            controller.ToggleFromHotkey();
            if (!controller.ReadActivation(false)) throw new Exception("常時表示の再開");
            controller.SetEnabled(false);
            if (!controller.ReadActivation(true)) throw new Exception("ボタン停止後のCtrl独立実行");
            controller.SaveSettings();
            var saved = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(output, "settings.json")))!;
            if (saved.Highlight || saved.Thickness != 3) throw new Exception("設定読戻し");
            if (saved.CopyKey != HotkeyBinding.CopyDefault) throw new Exception("旧設定のコピーキー初期値");
            controller.CheckCopyIndicator();
            using var status = ReadManualStatus(controller);
            File.WriteAllText(Path.Combine(output, "result.json"), JsonSerializer.Serialize(new
            {
                passed = true, checks = 24, captureStarted = false, hotkeysRegistered = false,
                windowTitle = controller.Text, status = status.RootElement
            }));
            return;
        }
        using var sample = new Form { Text = WindowTitle.Create("表示サンプル"), ClientSize = new Size(680, 220), BackColor = Color.White, Font = new Font("Yu Gothic UI", 18), StartPosition = FormStartPosition.CenterScreen };
        sample.Paint += (_, e) =>
        {
            var lines = new[]{"小鳥がおもちゃで遊んでいます。", "行ごとに下線や塗りで強調できます。"};
            for (var i=0; i<lines.Length; i++)
            {
                var point = new Point(24, 42+i*64);
                var size = TextRenderer.MeasureText(lines[i], sample.Font);
                var text = new Box(point.X, point.Y, size.Width, size.Height);
                var screen = new Box(0,0,sample.ClientSize.Width,sample.ClientSize.Height);
                var box = controller.displayMode.SelectedIndex==1 ? Geometry.Highlight(text,screen) : Geometry.Underline(text,screen,1,(int)controller.thickness.Value,(double)controller.offset.Value);
                var color = controller.displayMode.SelectedIndex==1 ? Color.FromArgb(Geometry.HighlightAlpha((int)controller.opacity.Value),controller.highlightColor) : controller.lineColor;
                using var brush = new SolidBrush(color);
                e.Graphics.FillRectangle(brush,(float)box.X,(float)box.Y,(float)box.Width,(float)box.Height);
                TextRenderer.DrawText(e.Graphics,lines[i],sample.Font,point,Color.Black,TextFormatFlags.NoPadding);
            }
        };
        var showSample = new Button { Text="表示サンプル", AutoSize=true, Dock=DockStyle.Bottom };
        showSample.Click += (_,_) => { sample.Invalidate(); sample.Show(); sample.Activate(); };
        controller.Controls.Add(showSample); showSample.BringToFront();
        sample.FormClosing += (_,e) => { if (e.CloseReason==CloseReason.UserClosing) { e.Cancel=true;sample.Hide(); } };
        Application.Run(controller);
    }

    private void CheckCopyIndicator()
    {
        using var underline = new Overlay();
        if (underline.TopMost || copyIndicator.TopMost) throw new Exception("初回表示でフォーカスを奪う最前面指定");
        var point = new Native.POINT { X = 60, Y = 50 };
        var viewport = new Box(0, 0, 800, 300);
        currentLines = new[] { new Box(40, 40, 160, 24) };
        currentCopyText = "検証用テキスト";
        WriteCopy(_ => throw new System.Runtime.InteropServices.ExternalException(), point, viewport);
        if (indicatorBounds != null) throw new Exception("コピー失敗時の誤表示");

        string? copied = null;
        WriteCopy(text => copied = text, point, viewport);
        if (copied != currentCopyText || indicatorBounds is not { X: > 200 }) throw new Exception("コピー成功の表示位置");
        Clear(keepCopyIndicator: true);
        ExpireCopyIndicator(indicatorUntil - 1, lastForeground);
        if (indicatorBounds == null || currentCopyText != "") throw new Exception("Ctrl解除後の表示とコピー対象");
        ExpireCopyIndicator(indicatorUntil, lastForeground);
        if (indicatorBounds != null) throw new Exception("コピー表示の期限");

        using var bitmap = new Bitmap(36, 36);
        copyIndicator.ClientSize = bitmap.Size;
        copyIndicator.BackColor = Color.SeaGreen;
        copyIndicator.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        if (bitmap.GetPixel(15, 25).G < 220 || bitmap.GetPixel(2, 2).G > 200) throw new Exception("チェックの描画");
        if (!AllOverlays.Contains(copyIndicator) || overlays.Contains(copyIndicator)) throw new Exception("撮影除外と強調行の区別");
        if (copyIndicator.Displayed || copyIndicator.Enabled) throw new Exception("隔離中の表示または入力");
    }

    private static JsonDocument ReadManualStatus(Controller controller)
    {
        var id = "live-text-marker-check-" + Guid.NewGuid().ToString("N");
        using var context = new ApplicationContext();
        using var endpoint = new ManagementEndpoint(id, controller, () => { }, () => { });
        var read = Task.Run(async () =>
        {
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await using var pipe = new NamedPipeClientStream(".", ManagementEndpoint.PipeName(id),
                    PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(deadline.Token);
                using var reader = new StreamReader(pipe, leaveOpen: true);
                using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                writer.WriteLine(JsonSerializer.Serialize(new
                {
                    command = "status", requestId = "version-check", expectedPid = Environment.ProcessId
                }));
                return JsonDocument.Parse(await reader.ReadLineAsync(deadline.Token) ?? "");
            }
            finally
            {
                controller.BeginInvoke(context.ExitThread);
            }
        });
        Application.Run(context);
        return read.GetAwaiter().GetResult();
    }
}
#endif
