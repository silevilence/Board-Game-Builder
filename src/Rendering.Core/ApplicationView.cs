using BoardGame.Runtime;

namespace BoardGame.Rendering;

[Flags]
public enum ViewInputOptions
{
    None = 0, SecondaryButton = 1, Wheel = 2, Keyboard = 4, FixedCanvas = 8,
    /// <summary>With Keyboard, report modifiers, separate keypad keys, punctuation and extra mouse buttons.</summary>
    DetailedKeys = 16
}

public sealed record ApplicationViewDescription(string Title,float Width,float Height,DrawColor Background)
{
    public ViewInputOptions Input { get; init; }
    public bool StartAtCanvasSize { get; init; }
    /// <summary>Optional target presentation rate in frames per second (1..120).
    /// Zero keeps the platform default. This does not change the application clock.</summary>
    public int PreferredFrameRate
    {
        get;
        init => field=value is >= 0 and <= 120 ? value : throw new ArgumentOutOfRangeException(nameof(PreferredFrameRate));
    }
}
public sealed record ViewInput(string Kind,ReadOnlyMemory<byte> Data);

/// <summary>A logical edit target. Keep Id stable while moving the caret, change it when
/// replacing the target. Caret is in application canvas coordinates.</summary>
public sealed record TextInputRequest(long Id, DrawRect Caret, bool AcceptPaste = false);

/// <summary>Optional text input for an application view. The platform reads this from
/// published state. Null requests physical keys only. Use ViewportInput.TextSession to
/// reject stale text. Only text-commit contains new committed text.</summary>
public interface IApplicationTextInput
{
    TextInputRequest? TextInput { get; }
}

/// <summary>The visible client rectangle in logical canvas coordinates, including
/// any area outside the preferred canvas exposed by the current camera.</summary>
public readonly record struct CanvasBounds(float X,float Y,float Width,float Height);

public interface IApplicationView
{
    ApplicationViewDescription Description {get;}
    /// <summary>Optionally bind drawing, input and text to a single viewport. Read
    /// visibleCanvas on the viewport thread only. The default preserves the shared
    /// view and its fixed layout. Binding must not start another simulation.</summary>
    IApplicationView ForViewport(Func<CanvasBounds> visibleCanvas) => this;
    ViewInput? Translate(ViewportInput input);
    void Draw(IDraw2D drawing,RenderFrame frame);
}

public static class ApplicationViewPlugin
{
    public const string Capability="application.view";
    public static RuntimePluginDefinition Create(IApplicationView view)=>new("application.viewport","1",1,["application.render"],["render.target"],scope=>
    {
        var target=scope.Service<IDrawingTarget>("render.target");scope.Provide("application.render",view);
        scope.Render("draw",frame=>target.Draw(draw=>view.Draw(draw,frame)));
    }) {Execution=new(HostMode.Graphical,RuntimeScope.Viewport,[new("draw",ApplicationPhase.Render)])};
}
