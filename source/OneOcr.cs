using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LiveTextMarker;

internal sealed class OneOcr : IDisposable
{
    private const string PackageFamily = "Microsoft.ScreenSketch_8wekyb3d8bbwe";
    // FocusTranslatorと同じOneOCRモデル形式の公開定数。
    private const string ModelFormatKey = "kj)TGtrK>f]b[Piow.gU+nC@s\"\"\"\"\"\"4";
    private const int MaxLines = 1000;
    private static readonly string[] Files = { "oneocr.dll", "onnxruntime.dll", "oneocr.onemodel" };
    private readonly nint library;
    private long pipeline, processOptions;
    private readonly Release? releasePipeline, releaseOptions, releaseResult;
    private readonly RunPipeline run = null!;
    private readonly GetValue getLineCount = null!;
    private readonly GetLine getLine = null!;
    private readonly GetPointer getText = null!, getBox = null!;

    internal OneOcr(string? cacheRoot)
    {
        var folder = PrepareLocalFiles(cacheRoot);
        library = LoadLibraryExW(Path.Combine(folder, Files[0]), 0, 0x00000100 | 0x00000800);
        if (library == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

        try
        {
            var createInit = Export<CreateHandle>("CreateOcrInitOptions");
            var setDelayLoad = Export<SetFlag>("OcrInitOptionsSetUseModelDelayLoad");
            var createPipeline = Export<CreatePipeline>("CreateOcrPipeline");
            var releaseInit = Export<Release>("ReleaseOcrInitOptions");
            releasePipeline = Export<Release>("ReleaseOcrPipeline");
            releaseOptions = Export<Release>("ReleaseOcrProcessOptions");
            releaseResult = Export<Release>("ReleaseOcrResult");
            run = Export<RunPipeline>("RunOcrPipeline");
            getLineCount = Export<GetValue>("GetOcrLineCount");
            getLine = Export<GetLine>("GetOcrLine");
            getText = Export<GetPointer>("GetOcrLineContent");
            getBox = Export<GetPointer>("GetOcrLineBoundingBox");

            long options = 0;
            try
            {
                Check(createInit(out options));
                Check(setDelayLoad(options, 0));
                Check(createPipeline(Path.Combine(folder, Files[2]), ModelFormatKey, options, out pipeline));
            }
            finally
            {
                if (options != 0)
                    releaseInit(options);
            }
            Check(Export<CreateHandle>("CreateOcrProcessOptions")(out processOptions));
            Check(Export<SetValue>("OcrProcessOptionsSetMaxRecognitionLineCount")(processOptions, MaxLines));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal DetectedText[] Recognize(Bitmap bitmap, int originX, int originY)
    {
        var result = TryRecognize(bitmap, 0, originX, originY);
        if (result != null && (result.Length > 0 || Math.Min(bitmap.Width, bitmap.Height) > 64))
            return result;
        // 小さいUI要素は推論に失敗する場合があるため、四方に余白を足して再試行する。
        const int pad = 64;
        return TryRecognize(bitmap, pad, originX, originY)
            ?? throw new InvalidOperationException("OneOCRの推論に失敗しました。");
    }

    private DetectedText[]? TryRecognize(Bitmap source, int pad, int originX, int originY)
    {
        using var bitmap = new Bitmap(source.Width + 2 * pad, source.Height + 2 * pad, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.White);
            graphics.DrawImageUnscaled(source, pad, pad);
        }

        var pixels = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, bitmap.PixelFormat);
        long result = 0;
        try
        {
            var image = new ImageView { Type = 3, Width = pixels.Width, Height = pixels.Height, Stride = pixels.Stride, Data = pixels.Scan0 };
            if (run(pipeline, in image, processOptions, out result) != 0 || result == 0)
                return null;
            Check(getLineCount(result, out var count));
            var lines = new List<DetectedText>();
            var captured = new Box(originX, originY, source.Width, source.Height);
            for (long i = 0; i < Math.Min(count, MaxLines); i++)
            {
                if (getLine(result, i, out var line) != 0 || line == 0
                    || getText(line, out var textPointer) != 0 || textPointer == 0
                    || getBox(line, out var boxPointer) != 0 || boxPointer == 0)
                    continue;
                var text = Marshal.PtrToStringUTF8(textPointer)?.Trim();
                var bounds = Marshal.PtrToStructure<Quad>(boxPointer).ToBox(originX - pad, originY - pad).Intersect(captured);
                if (bounds.Valid && !string.IsNullOrEmpty(text))
                    lines.Add(new DetectedText(text, new[] { bounds }));
            }
            return lines.ToArray();
        }
        finally
        {
            if (result != 0)
                releaseResult!(result);
            bitmap.UnlockBits(pixels);
        }
    }

    private T Export<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

    private static void Check(long status)
    {
        if (status != 0)
            throw new InvalidOperationException("OneOCRの呼び出しに失敗しました。");
    }

    public void Dispose()
    {
        if (processOptions != 0)
            releaseOptions!(processOptions);
        if (pipeline != 0)
            releasePipeline!(pipeline);
        NativeLibrary.Free(library);
    }

    private static string PrepareLocalFiles(string? cacheRoot)
    {
        var (package, source) = FindPackage();
        var cache = cacheRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LiveTextMarker", "models", "oneocr");
        var destination = Path.Combine(cache, package);
        Directory.CreateDirectory(destination);
        // WindowsAppsのACLを回避し、キャッシュはパッケージの実ファイルと照合する。
        foreach (var name in Files)
        {
            var original = Path.Combine(source, name);
            var target = Path.Combine(destination, name);
            if (File.Exists(target) && Hash(original).AsSpan().SequenceEqual(Hash(target)))
                continue;
            var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(original, temporary);
                File.Move(temporary, target, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        return destination;
    }

    private static byte[] Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    private static (string Package, string Folder) FindPackage()
    {
        uint count = 0, length = 0;
        GetPackagesByPackageFamily(PackageFamily, ref count, null, ref length, 0);
        if (count > 0 && length > 0)
        {
            var names = new nint[count];
            var buffer = Marshal.AllocHGlobal(checked((int)length * sizeof(char)));
            try
            {
                if (GetPackagesByPackageFamily(PackageFamily, ref count, names, ref length, buffer) == 0)
                {
                    foreach (var pointer in names.Take((int)count))
                    {
                        var package = Marshal.PtrToStringUni(pointer)!;
                        if (!package.Contains("_x64__", StringComparison.OrdinalIgnoreCase))
                            continue;
                        uint size = 0;
                        GetPackagePathByFullName(package, ref size, null);
                        if (size == 0)
                            continue;
                        var path = new StringBuilder((int)size);
                        if (GetPackagePathByFullName(package, ref size, path) != 0)
                            continue;
                        var folder = Path.Combine(path.ToString(), "SnippingTool");
                        if (Files.All(name => File.Exists(Path.Combine(folder, name))))
                            return (package, folder);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        throw new FileNotFoundException("OneOCRを利用するには、Windows 11のSnipping Toolをインストールまたは更新してください。");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageView
    {
        public int Type, Width, Height, Reserved;
        public long Stride;
        public nint Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Quad
    {
        public float X1, Y1, X2, Y2, X3, Y3, X4, Y4;

        public readonly Box ToBox(int x, int y)
        {
            var left = Math.Min(Math.Min(X1, X2), Math.Min(X3, X4));
            var right = Math.Max(Math.Max(X1, X2), Math.Max(X3, X4));
            var top = Math.Min(Math.Min(Y1, Y2), Math.Min(Y3, Y4));
            var bottom = Math.Max(Math.Max(Y1, Y2), Math.Max(Y3, Y4));
            return new Box(x + left, y + top, right - left, bottom - top);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, [Out] nint[]? names, ref uint length, nint buffer);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagePathByFullName(string package, ref uint length, StringBuilder? path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint LoadLibraryExW(string file, nint reserved, uint flags);

    // OCRプロセスはWindows x64で動作するため、DLLの呼び出しにはx64 ABIを使用する。
    private delegate long CreateHandle(out long handle);
    private delegate long SetFlag(long handle, byte value);
    private delegate long SetValue(long handle, long value);
    private delegate long CreatePipeline([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string key, long options, out long pipeline);
    private delegate long RunPipeline(long pipeline, in ImageView image, long options, out long result);
    private delegate long GetValue(long handle, out long value);
    private delegate long GetLine(long result, long index, out long line);
    private delegate long GetPointer(long handle, out nint value);
    private delegate long Release(long handle);
}
