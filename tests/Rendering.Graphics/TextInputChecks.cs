using System.Runtime.InteropServices;
using Avalonia.Controls;
using BoardGame.Kernel;
using BoardGame.Rendering;
using BoardGame.Runtime;

internal sealed class TextInputChecks : IApplicationView, IApplicationTextInput
{
    private readonly List<ViewportInput> events = [];
    private readonly List<Bound> views = [];
    private sealed class Bound(TextInputChecks owner, Func<CanvasBounds> canvas) : IApplicationView, IApplicationTextInput
    {
        public CanvasBounds Initial { get; } = canvas();
        public CanvasBounds Painted { get; private set; }
        public CanvasBounds Translated { get; private set; }
        public CanvasBounds Measured { get; private set; }
        public ApplicationViewDescription Description => owner.Description;
        public void Draw(IDraw2D drawing, RenderFrame frame) => Painted = canvas();
        public ViewInput? Translate(ViewportInput input)
        {
            Translated = canvas();
            return owner.Translate(input);
        }
        public TextInputRequest? TextInput
        {
            get { Measured = canvas(); return owner.TextInput; }
        }
    }

    public IApplicationView ForViewport(Func<CanvasBounds> canvas)
    {
        var bound = new Bound(this, canvas);
        views.Add(bound);
        return bound;
    }
    public TextInputRequest? TextInput { get; set; }
    public ApplicationViewDescription Description => new("Input", 640, 480, DrawColor.Black)
        { Input = ViewInputOptions.FixedCanvas | ViewInputOptions.Keyboard, PreferredFrameRate = 60 };
    public void Draw(IDraw2D drawing, RenderFrame frame) { }
    public ViewInput? Translate(ViewportInput input) { events.Add(input); return null; }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static nint InputContext(nint view)
    {
        nint context = ImmGetContext(view);
        if (context != 0) Check(ImmReleaseContext(view, context), "Input context could not be released");
        return context;
    }

    public static async Task Verify(Grid panel, GraphicsConfiguration graphics)
    {
        var editor = new TextInputChecks();
        var definition = new RuntimePluginDefinition("input.view", "1", 1, [ApplicationViewPlugin.Capability], [],
            scope => scope.Provide(ApplicationViewPlugin.Capability, editor));
        await using var runtime = await RuntimeHost.StartAsync(new(1, "text", "1",
            [new(definition.Id, definition.Version, definition.Api, RuntimeConfiguration.Empty)]), [definition], []);
        var first = new ApplicationViewport(graphics, runtime);
        var second = new ApplicationViewport(graphics, runtime);
        try
        {
            Check(editor.views.Count == 2 && editor.views.All(v => v.Initial == new CanvasBounds(0, 0, 640, 480)),
                "Viewport binding did not start at the preferred size");
            first.Width = 154;
            first.Height = 74;
            second.Width = 110;
            second.Height = 140;
            Grid.SetColumn(second, 1);
            panel.Children.Add(first);
            panel.Children.Add(second);
            for (int i = 0; i < 150 && (first.Frames == 0 || second.Frames == 0); i++)
                await Task.Delay(30);
            Check(first.Frames > 0 && second.Frames > 0, first.Error ?? second.Error ?? "Text view did not draw");
            var wide = editor.views[0];
            var tall = editor.views[1];
            Check(wide.Painted.X < -20 && Math.Abs(wide.Painted.Height - 480) < .1f &&
                tall.Painted.Y < -20 && Math.Abs(tall.Painted.Width - 640) < .1f,
                $"Different aspect ratios shared a canvas: {wide.Painted}, {tall.Painted}");
            var otherCanvas = tall.Painted;
            first.Height = 136;
            for (int i = 0; i < 80 && wide.Painted.Y > -10; i++) await Task.Delay(25);
            Check(wide.Painted.Y < -10 && tall.Painted == otherCanvas, "Resize crossed viewport bindings");
            await first.SuspendGraphics();
            var stopped = first.Frames;
            var running = second.Frames;
            for (int i = 0; i < 60 && second.Frames < running + 3; i++) await Task.Delay(30);
            Check(first.Frames == stopped && second.Frames >= running + 3, "Presentation cadence crossed viewport lifetimes");
            await first.ResumeGraphics(graphics);
            for (int i = 0; i < 120 && first.Frames == stopped; i++) await Task.Delay(30);
            Check(first.Frames > stopped && first.Error == null, first.Error ?? "Presentation cadence did not resume");
            var events = editor.events;
            nint Send(uint msg, nuint key = 0, nint data = 0) => SendMessageW(first.NativeHandle, msg, key, data);
            void Type(string text) { foreach (char letter in text) Send(0x102, letter); }
            Send(7);
            Check(InputContext(first.NativeHandle) == 0, "Physical input left IME enabled");
            first.Submit(new("move", 4, 8));
            Check(wide.Translated == wide.Painted && wide.Measured == wide.Painted &&
                editor.views.Count == 2, "Input, text or attachment used a stale layout");
            Send(0x100, 0x41);
            Send(0x101, 0x41);
            Type("a字");
            Check(events.Any(e => e.Kind == "key-down" && e.Key == "a") && !events.Any(e => e.Text != null),
                "Physical key mode received text or lost key input");
            // A modifier (or a new binding) can make a pressed key unmapped before it is released.
            var original = first.MapKey;
            events.Clear();
            Send(0x100, 0x44);
            first.MapKey = (_, _, _) => null;
            Send(0x105, 0x44);
            Check(events is [{ Kind: "key-down", Key: "d" }, { Kind: "key-up", Key: "d" }],
                "Releasing a mapped key after a modifier change left it held");
            first.MapKey = original;
            editor.TextInput = new(12, new(70, 280, 2, 26));
            events.Clear();
            Send(0x10d);
            foreach (uint key in new uint[] { 8, 13, 27, 32, 37, 49 }) Send(0x100, key);
            Type("abc");
            Send(0x10e);
            Check(events is [{ Kind: "text-edit", TextSession: 12 }, { Kind: "text-end", TextSession: 12 }],
                "Composition generated text or commands");
            events.Clear();
            Type("字字𠀀\r\b");
            Send(0x286, '詞');
            Check(Send(0x109, 0xffff) == 1, "WM_UNICHAR not supported");
            Send(0x109, 0x20001);
            Check(events.Select(e => e.Text).SequenceEqual(["字", "字", "𠀀", "詞", "𠀁"]) &&
                events.All(e => e is { Kind: "text-commit", TextSession: 12 }), "Unicode commit mismatch");
            string? source = events[0].Source;
            events.Clear();
            Send(0x10d);
            editor.TextInput = new(13, new(100, 240, 2, 26));
            Type("好");
            Check(events is [{ Kind: "text-edit" }, { Kind: "text-end", TextSession: 12 },
                { Kind: "text-commit", Text: "好", TextSession: 13 }], "Changing text targets leaked a composition");
            events.Clear();
            Send(0x102, 0xd840);
            Send(8);
            Type("晚");
            Send(7);
            Send(0x102, 0xdc01);
            Type("早");
            Check(events.Count(e => e.Kind == "focus-lost") == 1 && events.Count(e => e.Kind == "cancel") == 1
                && events.Where(e => e.Text != null).Select(e => e.Text).SequenceEqual(["早"]),
                "Focus loss accepted late text or retained a partial scalar");
            SendMessageW(second.NativeHandle, 7, 0, 0);
            SendMessageW(second.NativeHandle, 0x102, '早', 0);
            Check(events[^1].Text == "早" && !string.IsNullOrEmpty(source) && events[^1].Source != source,
                "Multiple text views lost their independent sources");
            var firstContext = InputContext(first.NativeHandle);
            var secondContext = InputContext(second.NativeHandle);
            Check(firstContext != 0 && secondContext != 0 && firstContext != secondContext,
                "Viewport text contexts missing or shared");
            editor.TextInput = null;
            events.Clear();
            Type("未");
            Check(events.Count == 0, "Closed edit target accepted a character");
            Check(InputContext(first.NativeHandle) == 0, "Closed edit target kept its input context");
            editor.TextInput = new(19, new(40, 110, 2, 23));
            Type("新");
            Check(InputContext(first.NativeHandle) == firstContext, "Repeated input lost the viewport context");
            editor.TextInput = null;
            Check(first.Error == null && second.Error == null, "Failed in native text callback");
            // An embedded view must never try to reclaim keyboard focus from its host.
            events.Clear();
            Send(8,(nuint)TopLevel.GetTopLevel(first)!.TryGetPlatformHandle()!.Handle);
            Check(events.Count(e=>e.Kind=="focus-lost")==1,"An embedded view deferred focus loss");
            await editor.CheckWindowKeyboard(graphics,runtime);
        }
        finally
        {
            first.Dispose();
            second.Dispose();
            panel.Children.Remove(first);
            panel.Children.Remove(second);
            await Task.WhenAll(first.Shutdown, second.Shutdown);
        }
    }

    private async Task CheckWindowKeyboard(GraphicsConfiguration graphics,RuntimeHost runtime)
    {
        var child=new ApplicationViewport(graphics,runtime);
        var window=new Window
        {
            ShowActivated=false, ShowInTaskbar=false, Width=560, Height=420,
            Position=new(-12000,-12000), Content=child
        };
        try
        {
            window.Show();
            for (int i=0;i<150 && child.Frames==0;i++) await Task.Delay(25);
            Check(child.Frames>0,child.Error??"No frame for the single viewport");
            nuint parent=(nuint)window.TryGetPlatformHandle()!.Handle;
            void Send(uint msg,nuint w=0) => SendMessageW(child.NativeHandle,msg,w,0);
            TextInput=new(31,new(50,86,1,22));
            events.Clear();
            Send(7);
            Send(0x10d);
            Send(8,parent);
            Send(0x102,'晚');
            Send(7,parent);
            Send(0x102,'新');
            await Task.Delay(80);
            Check(!events.Any(e=>e.Kind=="focus-lost") && events.Count(e=>e.Kind=="cancel")==1
                && events.Count(e=>e.Kind=="text-end")==1 && events.Any(e=>e.Text=="新")
                && !events.Any(e=>e.Text=="晚"),"A round trip to the owner interrupted the application");
            events.Clear();
            Send(8,parent);
            for (int i=0;i<50 && !events.Any(e=>e.Kind=="focus-lost");i++) await Task.Delay(18);
            Check(events.Count(e=>e.Kind=="focus-lost")==1,"Inactive window stole focus or missed a loss");
            events.Clear();
            Send(7);
            Send(8);
            Check(events.Count(e=>e.Kind=="focus-lost")==1,"Losing focus to another process must be immediate");
        }
        finally
        {
            child.Dispose();
            window.Content=null;
            await child.Shutdown;
            window.Close();
        }
    }

    [DllImport("imm32.dll")] private static extern nint ImmGetContext(nint window);
    [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, uint message, nuint w, nint l);
}
