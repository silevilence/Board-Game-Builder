using System.Text;

namespace BoardGame.Rendering;

/// <summary>One Unicode child HWND per viewport. No application-specific shortcut decisions,
/// system-wide input hooks or changes to the user's input language.</summary>
internal sealed partial class WindowsTextInput(Func<TextInputRequest?> requested, Action<ViewportInput> submit)
{
    private nint window, originalContext, editingContext;
    private TextInputRequest? current;
    private bool switching, unfocused, composing;
    private char high;
    private float zoom = 1, offsetX, offsetY;
    private (int X, int Y, int Bottom)? anchor;
    public long? Session => current?.Id;
    public bool Composing => composing;
    public void NotifyFocusLost() => submit(new("focus-lost"));

    public void Attach(nint handle)
    {
        window = handle;
        unfocused = false;
        // A new UI thread need not have a default HIMC. Own one for this viewport
        // only, and return the window's borrowed context before destroying ours.
        originalContext = ImmAssociateContext(handle, 0);
        editingContext = ImmCreateContext();
        Sync(zoom, offsetX, offsetY);
    }

    public void Detach()
    {
        if (window == 0) return;
        Change(null);
        switching = true;
        try
        {
            ImmAssociateContext(window, originalContext);
            if (editingContext != 0) ImmDestroyContext(editingContext);
        }
        finally { window = originalContext = editingContext = 0; switching = false; }
    }

    public void Sync(float scale, float x, float y)
    {
        if (window == 0 || switching) return;
        (zoom, offsetX, offsetY) = (scale, x, y);
        var next = unfocused ? null : requested();
        if (next?.Id != current?.Id) Change(next);
        else current = next;
        Position();
    }

    private void Change(TextInputRequest? next)
    {
        switching = true;
        try
        {
            high = default;
            if (composing)
            {
                WithContext(context => ImmNotifyIME(context, NiComposition, CpsCancel, 0));
                End();
            }
            if (next == null) ImmAssociateContext(window, 0);
            else if (current == null)
            {
                nint context = editingContext != 0 ? editingContext : originalContext;
                if (context != 0) ImmAssociateContext(window, context);
                else ImmAssociateContextEx(window, 0, IaceDefault);
            }
            current = next;
            anchor = null;
        }
        finally { switching = false; }
    }

    private void Position(bool force = false)
    {
        if (current == null || !force && GetFocus() != window) return;
        var caret = current.Caret;
        int x = (int)MathF.Round(offsetX + caret.X * zoom);
        int y = (int)MathF.Round(offsetY + caret.Y * zoom);
        int bottom = Math.Max(y + 1, (int)MathF.Round(offsetY + caret.Bottom * zoom));
        if (!force && anchor == (x, y, bottom)) return;
        anchor = (x, y, bottom);
        WithContext(context =>
        {
            var position = new CompositionForm { Style = CfsPoint, Point = new(x, y) };
            var area = new CandidateForm { Style = CfsExclude, Point = new(x, bottom),
                Area = new(x, y, x + Math.Max(1, (int)MathF.Round(caret.Width * zoom)), bottom) };
            ImmSetCompositionWindow(context, in position);
            ImmSetCandidateWindow(context, in area);
        });
    }

    private void Emit(string kind, string? text = null)
    {
        if (current != null) submit(new(kind) { TextSession = current.Id, Text = text });
    }

    private void End()
    {
        if (!composing) return;
        composing = false;
        Emit("text-end");
    }

    private void Compose(nint flags)
    {
        string? result = null, preview = null;
        WithContext(context =>
        {
            if ((flags & GcsResult) != 0) result = Composition(context, GcsResult);
            if ((flags & GcsComp) != 0) preview = Composition(context, GcsComp);
        });
        if (!string.IsNullOrEmpty(result))
        {
            high = default;
            Emit("text-commit", result);
        }
        if (preview != null)
        {
            composing = true;
            Emit("text-edit", preview);
        }
        else if (flags == 0 || result != null) End();
    }

    private void Character(char value)
    {
        if (char.IsHighSurrogate(value)) { high = value; return; }
        char first = high;
        high = default;
        if (char.IsLowSurrogate(value))
        {
            if (first != default) Emit("text-commit", string.Concat(first, value));
        }
        else if (!char.IsControl(value)) Emit("text-commit", value.ToString());
    }

    public bool Handle(uint message, nuint w, ref nint l, out nint result)
    {
        result = 0;
        if (window == 0) return false;
        // Re-association can synchronously send IME messages. Never deliver a result
        // from a cancelled composition into a newly published editing target.
        if (message == 0x281) // WM_IME_SETCONTEXT. Only hide the composition string.
        {
            l &= ~unchecked((nint)0x80000000L);
            return false;
        }
        if (switching) return message is 0x10D or 0x10E or 0x10F or 0x286 or 0x102;
        switch (message)
        {
            case 7: // WM_SETFOCUS
                unfocused = false;
                anchor = null;
                Sync(zoom, offsetX, offsetY);
                return false;
            case 8: // WM_KILLFOCUS
                unfocused = true;
                Change(null);
                return false;
            case 0x100: case 0x104: case 0x102: case 0x109: case 0x10D: case 0x302:
                Sync(zoom, offsetX, offsetY);
                break;
        }
        if (message == 0x109 && w == 0xffff) { result = 1; return true; }
        if (current == null) return false;
        switch (message)
        {
            case 0x100: // WM_KEYDOWN. A candidate selection must not also be a shortcut.
                if (composing && w is 8 or 9 or 13 or 27 or 32 or >= 33 and <= 46
                    or >= 48 and <= 57 or >= 96 and <= 105) return true;
                if (current.AcceptPaste && !composing && w == 0x56 && (GetKeyState(0x11) & 0x8000) != 0
                    && (GetKeyState(0x12) & 0x8000) == 0)
                {
                    if (((long)l & (1L << 30)) == 0) Paste();
                    return true;
                }
                return false;
            case 0x302: // WM_PASTE
                if (current.AcceptPaste && !composing && GetFocus() == window) Paste();
                return true;
            case 0x10D: // WM_IME_STARTCOMPOSITION
                composing = true;
                high = default;
                Position(true);
                Emit("text-edit", "");
                return true;
            case 0x10F: // WM_IME_COMPOSITION. Do not also generate WM_IME_CHAR.
                Compose(l);
                return true;
            case 0x10E: // WM_IME_ENDCOMPOSITION
                End();
                return true;
            case 0x102: case 0x286: // WM_CHAR or a standalone WM_IME_CHAR
                if (!composing || message == 0x286) Character((char)w);
                return true;
            case 0x109: // WM_UNICHAR
                if (w <= 0x10ffff && Rune.TryCreate((int)w, out var scalar) && !Rune.IsControl(scalar))
                    Emit("text-commit", scalar.ToString());
                return true;
        }
        return false;
    }
}
