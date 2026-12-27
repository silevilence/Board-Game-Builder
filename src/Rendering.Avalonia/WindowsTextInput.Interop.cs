using System.Runtime.InteropServices;
using System.Text;

namespace BoardGame.Rendering;

internal sealed partial class WindowsTextInput
{
    private const uint IaceDefault = 0x10, NiComposition = 0x15, CpsCancel = 4;
    private const int GcsComp = 8, GcsResult = 0x800, CfsPoint = 2, CfsExclude = 0x80;
    private const int MaxBytes = 65536;
    private void WithContext(Action<nint> action)
    {
        var context = ImmGetContext(window);
        if (context == 0) return;
        try { action(context); }
        finally { ImmReleaseContext(window, context); }
    }

    private static string? Composition(nint context, int field)
    {
        int length = ImmGetCompositionStringW(context, field, null, 0);
        if (length is < 0 or > MaxBytes || length % 2 != 0) return null;
        if (length == 0) return "";
        var bytes = new byte[length];
        return ImmGetCompositionStringW(context, field, bytes, length) == length ? Encoding.Unicode.GetString(bytes) : null;
    }

    private void Paste()
    {
        if (GetFocus() != window || !OpenClipboard(window)) return;
        string? text = null;
        try
        {
            var data = GetClipboardData(13); // CF_UNICODETEXT
            if (data == 0 || GlobalSize(data) is not (> 1 and <= MaxBytes)) return;
            var bytes = (int)GlobalSize(data);
            var locked = GlobalLock(data);
            if (locked == 0) return;
            try
            {
                text = Marshal.PtrToStringUni(locked, bytes / 2);
                int end = text.IndexOf('\0');
                if (end >= 0) text = text[..end];
            }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
        if (!string.IsNullOrEmpty(text)) Emit("text-commit", text);
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Point(int X, int Y);
    [StructLayout(LayoutKind.Sequential)] private readonly record struct Rect(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)] private struct CompositionForm { public int Style; public Point Point; public Rect Area; }
    [StructLayout(LayoutKind.Sequential)] private struct CandidateForm { public int Index, Style; public Point Point; public Rect Area; }
    [DllImport("user32")] private static extern nint GetFocus();
    [DllImport("user32")] private static extern short GetKeyState(int key);
    [DllImport("imm32")] private static extern nint ImmCreateContext();
    [DllImport("imm32")] private static extern bool ImmDestroyContext(nint context);
    [DllImport("imm32")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32")] private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("imm32")] private static extern nint ImmAssociateContext(nint window, nint context);
    [DllImport("imm32")] private static extern bool ImmAssociateContextEx(nint window, nint context, uint flags);
    [DllImport("imm32")] private static extern bool ImmNotifyIME(nint context, uint action, uint index, uint value);
    [DllImport("imm32")] private static extern int ImmGetCompositionStringW(nint context, int field, [Out] byte[]? data, int length);
    [DllImport("imm32")] private static extern bool ImmSetCompositionWindow(nint context, in CompositionForm form);
    [DllImport("imm32")] private static extern bool ImmSetCandidateWindow(nint context, in CandidateForm form);
    [DllImport("user32")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32")] private static extern nint GetClipboardData(uint format);
    [DllImport("kernel32")] private static extern nuint GlobalSize(nint block);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint block);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint block);
}
