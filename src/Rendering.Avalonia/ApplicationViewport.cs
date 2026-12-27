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
    public ApplicationViewport(GraphicsConfiguration graphics,RuntimeHost instance) : this(graphics,instance,instance.Service<IApplicationView>(ApplicationViewPlugin.Capability)){}
    private ApplicationViewport(GraphicsConfiguration graphics,RuntimeHost instance,IApplicationView view) : base(graphics,Composition(view))
    {
        this.instance=instance;this.view=view;var description=view.Description;
        Background=description.Background;Canvas(description.Width,description.Height,true);
        PresentationRate=description.PreferredFrameRate;
        FixedCanvas = description.Input.HasFlag(ViewInputOptions.FixedCanvas);
        RouteWheelToView = description.Input.HasFlag(ViewInputOptions.Wheel);
        if (description.Input.HasFlag(ViewInputOptions.SecondaryButton)) UsesSecondaryPointer = (_, _) => true;
        var extended = description.Input.HasFlag(ViewInputOptions.Keyboard);
        RestoreWindowKeyboard = extended;
        if (view is IApplicationTextInput editor) TextBridge = new(() => editor.TextInput, Submit);
        MapKey = (key, control, alt) => alt || control ? null : key switch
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
        Input+=(kind,x,y)=>{if(kind=="error")ApplicationError?.Invoke(Error ?? "Rendering failed");else Submit(new(kind,x,y));};
        KeyChanged+=(key,pressed)=>Submit(new(pressed?"key-down":"key-up",Key:key)
            {Shift = TextBridge != null && ShiftPressed, TextSession = TextBridge?.Session});
    }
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
