using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiveTextMarker;

internal sealed partial class Controller
{
    private const int CopyHotkeyId = 3;
    private bool copyHotkeyRegistered, copyRegistrationAttempted, copyModifiersDown;
    private DetectedText[]? currentText;
    private string currentCopyText = "";
    private Box? currentCopyViewport;
    private readonly Overlay copyIndicator = Overlay.CreateCopyIndicator();
    private Box? indicatorBounds;
    private long indicatorUntil;

    private IEnumerable<Overlay> AllOverlays => copyIndicator.IsHandleCreated ? overlays.Append(copyIndicator) : overlays;

    private static Box CopyViewport(Native.POINT point, Box visible)
    {
        var screen = Screen.FromPoint(new Point(point.X, point.Y)).Bounds;
        return visible.Intersect(new Box(screen.X, screen.Y, screen.Width, screen.Height));
    }

    private void UpdateCopyHotkey(bool displayed)
    {
        var binding = copyKey.Binding;
        if (!displayed || isolated || closing || hotkeyCollision || binding.Key == 0
            || currentCopyText.Length == 0)
        {
            if (copyHotkeyRegistered)
                Native.UnregisterHotKey(Handle, CopyHotkeyId);
            copyHotkeyRegistered = copyRegistrationAttempted = false;
            return;
        }

        if (copyRegistrationAttempted)
            return;

        copyRegistrationAttempted = true;
        copyHotkeyRegistered = Native.RegisterHotKey(Handle, CopyHotkeyId, binding.Modifiers | 0x4000, (uint)binding.Key);
        if (!copyHotkeyRegistered)
            AddLog("コピーのキーを登録できません。ほかの割り当てを選んでください。");
    }

    private void CopyMarkedText()
    {
        HideCopyIndicator();
        if (closing || !Active || currentCopyText.Length == 0 || currentScope is not { } scope
            || !overlays.Any(overlay => overlay.Displayed) || !Native.GetCursorPos(out var point)
            || Native.GetAncestor(Native.WindowFromPoint(point), 2) != currentWindow
            || Native.GetForegroundWindow() != lastForeground
            || Geometry.Pick(currentLines, point.X, point.Y) == null
            || VisibleScope(currentWindow, scope, point) is not { } visible || currentVisible != visible
            || currentCopyViewport is not { } viewport || viewport != CopyViewport(point, visible))
            return;

        WriteCopy(text => Clipboard.SetText(text, TextDataFormat.UnicodeText), point, viewport);
    }

    private void WriteCopy(Action<string> write, Native.POINT point, Box viewport)
    {
        try
        {
            write(currentCopyText);
        }
        catch (ExternalException)
        {
            AddLog("クリップボードにコピーできませんでした。");
            return;
        }
        AddLog("検知テキストをコピーしました。");
        ShowCopyIndicator(point, viewport);
    }

    private void ShowCopyIndicator(Native.POINT point, Box viewport)
    {
        var scale = Native.Scale(point);
        var rows = Geometry.ClipRows(currentLines, viewport);
        var marks = rows.Select(row => Geometry.Mark(row, viewport, displayMode.SelectedIndex == 1,
            scale, (int)thickness.Value, (double)offset.Value));
        var occupied = rows.Concat(marks.Where(mark => mark.Width > 0 && mark.Height > 0)).ToArray();
        indicatorBounds = Geometry.CopyIndicator(occupied, viewport, point.Y, scale);

        // Tight text elements may have no margin. Only the feedback may use adjacent window space.
        if (indicatorBounds == null && Native.DwmGetWindowAttribute(currentWindow, 9, out var frame, 16) == 0)
        {
            var window = new Box(frame.Left, frame.Top, frame.Right - frame.Left, frame.Bottom - frame.Top);
            var candidate = Geometry.CopyIndicator(occupied, CopyViewport(point, window), point.Y, scale);
            if (candidate is { } box && VisibleScope(currentWindow, box,
                new Native.POINT { X = (int)box.X, Y = (int)box.Y }) == box)
                indicatorBounds = box;
        }

        if (indicatorBounds is not { } bounds) return;
        indicatorUntil = Environment.TickCount64 + 500;
        if (!isolated)
            copyIndicator.Draw(bounds, Color.SeaGreen);
    }

    private void ExpireCopyIndicator(long now, nint foreground)
    {
        if (now >= indicatorUntil || foreground != lastForeground)
            HideCopyIndicator();
    }

    private void HideCopyIndicator()
    {
        indicatorBounds = null;
        copyIndicator.HideLine();
    }
}
