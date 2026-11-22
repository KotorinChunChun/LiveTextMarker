using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiveTextMarker;

internal sealed partial class Controller
{
    private const int CopyHotkeyId = 3;
    private bool copyHotkeyRegistered, copyRegistrationAttempted, copyModifiersDown;
    private DetectedText[]? currentText;

    private void UpdateCopyHotkey(bool displayed)
    {
        var binding = copyKey.Binding;
        if (!displayed || isolated || closing || hotkeyCollision || binding.Key == 0
            || currentText == null || currentVisible is not { } visible || !currentText.Any(part => part.Fits(visible)))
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
        if (closing || !Active || currentText == null || currentScope is not { } scope
            || !overlays.Any(overlay => overlay.Displayed) || !Native.GetCursorPos(out var point)
            || Native.GetAncestor(Native.WindowFromPoint(point), 2) != currentWindow
            || Native.GetForegroundWindow() != lastForeground
            || Geometry.Pick(currentLines, point.X, point.Y) == null
            || VisibleScope(currentWindow, scope, point) is not { } visible || currentVisible != visible)
            return;

        var screen = Screen.FromPoint(new Point(point.X, point.Y)).Bounds;
        var text = Geometry.MarkedText(currentText, visible.Intersect(new Box(screen.X, screen.Y, screen.Width, screen.Height)));
        if (text.Length == 0)
            return;

        try
        {
            Clipboard.SetText(text, TextDataFormat.UnicodeText);
            AddLog("検知テキストをコピーしました。");
        }
        catch (ExternalException)
        {
            AddLog("クリップボードにコピーできませんでした。");
        }
    }
}
