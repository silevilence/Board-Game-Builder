using System.Text.Json;
using BoardGame.Kernel;
using BoardGame.Runtime;

namespace BoardGame.Rendering;

public sealed class ApplicationViewport : PlatformViewport
{
    private readonly RuntimeHost instance;
    private readonly IApplicationView view;
    private readonly string inputSource=Guid.NewGuid().ToString("N");
    public event Action<string>? ApplicationError;
    public ApplicationViewport(GraphicsConfiguration graphics,RuntimeHost instance) : base(graphics)
    {
        this.instance=instance;
        var application = instance.Service<IApplicationView>(ApplicationViewPlugin.Capability);
        var description = application.Description;
        Background=description.Background;Canvas(description.Width,description.Height,true);
        view = application.ForViewport(() => VisibleCanvas);
        Presentation = Composition(view);
        PresentationRate=description.PreferredFrameRate;
        FixedCanvas = description.Input.HasFlag(ViewInputOptions.FixedCanvas);
        RouteWheelToView = description.Input.HasFlag(ViewInputOptions.Wheel);
        if (description.Input.HasFlag(ViewInputOptions.SecondaryButton)) UsesSecondaryPointer = (_, _) => true;
        var extended = description.Input.HasFlag(ViewInputOptions.Keyboard);
        RestoreWindowKeyboard = extended;
        if (view is IApplicationTextInput editor) TextBridge = new(() => editor.TextInput, Submit);
        DetailedKeys = extended && description.Input.HasFlag(ViewInputOptions.DetailedKeys);
        MapKey = (key, control, alt) =>
        {
            if (DetailedKeys)
            {
                if (alt && key is 0x73 or 0x20 or 0x09 or 0x1B) return null;
                if (DetailedName(key) is { } name) return name;
            }
            else if (alt || control) return null;
            return StandardName(key, extended);
        };
        Input+=(kind,x,y)=>
        {
            if(kind=="cancel") pressed.Clear();
            if(kind=="error") ApplicationError?.Invoke(Error ?? "Rendering failed");
            else Submit(new(kind,x,y));
        };
        KeyChanged+=SendKey;
    }

    private readonly Dictionary<string,ViewportInput> pressed = new();
    private void SendKey(string key,bool down)
    {
        if (DetailedKeys && !down)
        {
            if (pressed.Remove(key,out var original))
                Submit(original with { Kind="key-up", TextSession=TextBridge?.Session });
            return;
        }
        var input=new ViewportInput(down?"key-down":"key-up",Key:key)
        {
            Shift = (DetailedKeys || TextBridge != null) && ShiftPressed,
            Control = DetailedKeys && ControlPressed,
            Alt = DetailedKeys && AltPressed,
            TextSession = TextBridge?.Session
        };
        if (DetailedKeys) pressed[key]=input;
        Submit(input);
    }

    private static string? DetailedName(int key) => key switch
    {
        >= 0x60 and <= 0x69 => "num-"+(key-0x60),
        0x1000D => "num-enter", 0x6A => "num-multiply", 0x6B => "num-add",
        0x6D => "num-subtract", 0x6E => "num-decimal", 0x6F => "num-divide",
        >= 0x7C and <= 0x87 => "f"+(key-0x6F),
        0x2D => "insert", 0xBA => ";", 0xBB => "=", 0xBC => ",", 0xC0 => "`",
        0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'", 0xE2 => "oem-102",
        _ => null
    };

    private static string? StandardName(int key, bool extended) => key switch
        {
            0x25 => "left", 0x26 => "up", 0x27 => "right", 0x28 => "down", 0x20 => "space", 0x1B => "escape",
            _ when !extended => null,
            >= 0x41 and <= 0x5A => ((char)(key + 32)).ToString(),
            >= 0x30 and <= 0x39 => ((char)key).ToString(),
            >= 0x60 and <= 0x69 => ((char)(key - 0x60 + '0')).ToString(),
            >= 0x70 and <= 0x7B => "f" + (key - 0x6F),
            0x09 => "tab", 0x0D => "enter", 0x08 => "backspace", 0x2E => "delete",
            0x24 => "home", 0x23 => "end", 0x21 => "page-up", 0x22 => "page-down",
            0xBD or 0x6D => "-", 0xBB or 0x6B => "+", 0xBE or 0x6E => ".", 0xBF or 0x6F => "/",
            _ => null
        };

    private static ViewportComposition Composition(IApplicationView view)
    {
        var plugin=ApplicationViewPlugin.Create(view);
        return new([new RuntimePluginSelection(plugin.Id,plugin.Version,plugin.Api,RuntimeConfiguration.Empty)],[plugin]);
    }
    public void Submit(ViewportInput input)
    {
        if(instance.Driver.Status is ApplicationStatus.Stopping or ApplicationStatus.Stopped or ApplicationStatus.Faulted)return;
        try {if(view.Translate(input with {Source=inputSource}) is {} value)instance.Driver.Enqueue(value.Kind,value.Data);}
        catch(Exception error) {ApplicationError?.Invoke(error.Message);}
    }
    public override void Dispose(){base.Dispose();ApplicationError=null;}
}
