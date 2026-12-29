using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BoardGame.Runtime;
namespace BoardGame.Rendering;

// The graphics device and its resources have exactly the lifetime of the child HWND.
public class PlatformViewport : NativeControlHost, IDisposable
{
    private readonly ViewportClock timer;
    private protected int PresentationRate { init => timer.Rate = value; }
    private readonly WindowProc procedure;
    private nint handle, previous;
    internal WindowsTextInput? TextBridge { get; init; }
    private protected bool RestoreWindowKeyboard { get; init; }
    private protected bool DetailedKeys { get; init; }
    private protected static bool ControlPressed => (GetKeyState(0x11) & 0x8000) != 0;
    private protected static bool AltPressed => (GetKeyState(0x12) & 0x8000) != 0;
    private long focusSequence;
    protected static bool ShiftPressed => (GetKeyState(0x10) & 0x8000) != 0;
    public nint NativeHandle=>handle;
    private RenderViewport? surface;
    private RuntimeHost? renderScope;
    private GraphicsConfiguration configuration;
    private Task attachment=Task.CompletedTask;
    public event Action? Disposed;
    public event Action? GraphicsChanged;
    public string? ActiveBackend=>renderScope==null?null:configuration.Startup.Plugins.Single().Id;
    private protected ViewportComposition? Presentation
    {
        get;
        init => field = value == null ? null : value with
        {
            Plugins = value.Plugins.Select(p => p with { Configuration = p.Configuration.Clone() }).ToArray(),
            Catalog = value.Catalog.ToArray()
        };
    }
    private DrawingTarget drawing=new();
    public Action<RuntimeHost>? ConfigureScope {get;init;}
    private GraphicsWindowHost? graphicsHost;
    private int generation;
    private TimeSpan lastFrame;
    private readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
    public Task Shutdown {get;private set;}=Task.CompletedTask;
    public Func<int,bool,bool,string?>? MapKey {get;set;}
    private readonly Dictionary<int,string> heldKeys = new();
    public DrawColor Background {get;set;}=new(16,33,40);
    private int width, height;
    private bool cameraInitialized;
    private bool disposed;
    private TaskCompletionSource? nativeDestruction;
    private double renderScale=1;
    public float Zoom { get; private set; } = 1;
    public float PanX { get; private set; }
    public float PanY { get; private set; }
    private protected CanvasBounds VisibleCanvas => width > 0 && height > 0
        ? new(-PanX / Zoom, -PanY / Zoom, width / Zoom, height / Zoom)
        : new(0, 0, canvasWidth, canvasHeight);
    public int Frames { get; private set; }
    public int CachedImages=>surface?.Metrics.Images ?? 0;
    public RenderMetrics Metrics=>surface?.Metrics ?? new(0,0,0);
    public static int LiveNativeWindows { get; private set; }
    public string? Error { get; private set; }
    public event Action<string, float, float>? Input;
    public Action<IDraw2D>? Paint { get; set; }
    public Func<float,float,bool>? UsesSecondaryPointer { get; set; }
    public event Action<string>? KeyPressed;
    public event Action<string,bool>? KeyChanged;
    public bool RouteWheelToView { get; set; }
    public bool FixedCanvas { get; set; }
    private bool panning;
    private bool releasingCapture;
    private long lastClick;
    private float clickX,clickY,downX,downY;
    private bool clickCandidate;
    private float lastX, lastY;
    private TopLevel? inputRoot;
    private bool autoFit;
    private float canvasWidth=920,canvasHeight=640;
    public void Canvas(float width,float height,bool? fit=null)
    {
        canvasWidth=width;canvasHeight=height;if(fit.HasValue) {autoFit=fit.Value;cameraInitialized=false;}
    }
    public void Fit() {autoFit=true;}
    public void SaveImage(string path)
    {
        if(surface==null || Frames==0) throw new InvalidOperationException("Viewport has not rendered yet");
        using var stream=File.Create(path);surface.Capture(Frame(),draw=>drawing.Present(draw,()=>renderScope!.Render(TimeSpan.Zero)),stream);
    }

    public PlatformViewport(GraphicsConfiguration configuration,ViewportComposition? presentation=null)
    {
        this.configuration=configuration with {Startup=configuration.Startup with {
            Plugins=configuration.Startup.Plugins.Select(p=>p with {Configuration=p.Configuration.Clone()}).ToList()},Catalog=configuration.Catalog.ToArray()};
        Presentation = presentation;
        procedure = ProcessMessage;
        Focusable=true;
        timer = new(Render);
    }
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        // SS_NOTIFY makes STATIC return HTCLIENT instead of HTTRANSPARENT for real mouse input.
        handle = CreateWindowEx(0, "STATIC", "MonoGame desktop", 0x50000100, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (handle == 0) throw new System.ComponentModel.Win32Exception();
        LiveNativeWindows++;
        previous = SetWindowLongPtr(handle, -4, Marshal.GetFunctionPointerForDelegate(procedure));
        TextBridge?.Attach(handle);
        timer.Start();
        return new PlatformHandle(handle, "HWND");
    }
    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        focusSequence++;
        timer.Stop();
        ReleaseGraphics();
        TextBridge?.Detach();
        SetWindowLongPtr(control.Handle, -4, previous);
        DestroyWindow(control.Handle);
        LiveNativeWindows--;
        handle = 0;
        nativeDestruction?.TrySetResult();
        panning = false;
        Input?.Invoke("cancel", 0, 0);
    }
    private void ReleaseGraphics()
    {
        surface?.Dispose();surface=null;
    }
    public virtual void Dispose()
    {
        if(disposed) return;disposed=true;
        TextBridge?.Detach();
        CancelInput();
        inputRoot?.RemoveHandler(PointerWheelChangedEvent,RootWheel); inputRoot=null;
        timer.Stop(); ReleaseGraphics();ReleaseAttachment();
        // NativeControlHost destroys a detached HWND at Background priority. Keep the
        // dispatcher alive until that callback runs; owners detach before awaiting Shutdown.
        if(handle!=0)
        {
            nativeDestruction=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Shutdown=Task.WhenAll(Shutdown,nativeDestruction.Task);
        }
        Paint=null; Input=null; UsesSecondaryPointer=null; KeyPressed=null;KeyChanged=null;Disposed?.Invoke();Disposed=null;GraphicsChanged=null;
    }
    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        inputRoot=TopLevel.GetTopLevel(this);
        inputRoot?.AddHandler(PointerWheelChangedEvent,RootWheel,RoutingStrategies.Tunnel);
        attachment=AttachGraphics();
    }
    private void RootWheel(object? sender,PointerWheelEventArgs e)
    {
        var point=e.GetPosition(this);
        if(point.X>=0 && point.Y>=0 && point.X<Bounds.Width && point.Y<Bounds.Height && e.Delta.Y != 0)
        {
            var scale = inputRoot?.RenderScaling ?? 1;
            Wheel((float)(point.X * scale), (float)(point.Y * scale), e.Delta.Y);
            e.Handled = true;
        }
    }
    private void Wheel(float x, float y, double delta)
    {
        if (delta == 0) return;
        if (RouteWheelToView)
            Input?.Invoke(delta > 0 ? "wheel-up" : "wheel-down", (x - PanX) / Zoom, (y - PanY) / Zoom);
        else if (!FixedCanvas) ChangeZoom(delta > 0 ? 1.1f : 1 / 1.1f);
    }
    internal void FocusKeyboard()
    {
        // Only the active, single-view window may opt into keyboard input before a mouse click.
        if (disposed || handle == 0 || inputRoot is not Window { IsActive: true }) return;
        Focus();
        SetFocus(handle);
    }
    private void KeyboardLost(nint destination)
    {
        if (disposed) return;
        long sequence=++focusSequence;
        if (!RestoreWindowKeyboard || destination==0 || inputRoot is not Window window
            || !ReferenceEquals(window.Content,this) || window.TryGetPlatformHandle()?.Handle!=destination)
        {
            TextBridge?.NotifyFocusLost();
            return;
        }
        // A change of window decorations can move keyboard focus to the owning HWND.
        // Never activate anything in WM_KILLFOCUS. Recheck the recipient after dispatch.
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed || focusSequence!=sequence || inputRoot!=window || handle==0) return;
            if (window.IsActive && window.WindowState!=WindowState.Minimized &&
                ReferenceEquals(window.Content,this) && window.TryGetPlatformHandle()?.Handle==destination
                && GetFocus()==destination) FocusKeyboard();
            if (focusSequence==sequence && GetFocus()!=handle) TextBridge?.NotifyFocusLost();
        },DispatcherPriority.Input);
    }
    public void ChangeZoom(float factor) {autoFit=false; Zoom=Math.Clamp(Zoom*factor,.35f,3f);}
    public void ResetClickSequence() { lastClick=0; clickCandidate=false; }
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        CancelInput();
        inputRoot?.RemoveHandler(PointerWheelChangedEvent,RootWheel); inputRoot=null;
        timer.Stop(); ReleaseGraphics();ReleaseAttachment(); base.OnDetachedFromVisualTree(e);
    }
    public async Task SuspendGraphics()
    {
        CancelInput();timer.Stop();ReleaseGraphics();ReleaseAttachment();await Shutdown;
    }
    public Task ResumeGraphics(GraphicsConfiguration next)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(graphicsHost!=null)throw new InvalidOperationException("Release the previous graphics host before rebinding");
        configuration=next with {Startup=next.Startup with {Plugins=next.Startup.Plugins.Select(p=>p with {Configuration=p.Configuration.Clone()}).ToList()},Catalog=next.Catalog.ToArray()};
        Error=null;return inputRoot==null?Task.CompletedTask:attachment=AttachGraphics();
    }
    private async Task AttachGraphics()
    {
        var current=++generation;
        try
        {
            if(disposed)return;
            graphicsHost=GraphicsWindowHost.Acquire(TopLevel.GetTopLevel(this)!,configuration);
            var instance=await graphicsHost.Instance;
            if(disposed || current!=generation)return;
            var target=new RuntimePluginDefinition("platform.viewport","1",1,["render.target"],[RenderingPlugin.Capability],scope=>scope.Provide("render.target",drawing))
                {Execution=new(HostMode.Graphical,RuntimeScope.Viewport)};
            var callback=new RuntimePluginDefinition("render.callback","1",1,[],["render.target"],scope=>
            {var output=scope.Service<IDrawingTarget>("render.target");scope.Render("draw",_=>output.Draw(draw=>Paint?.Invoke(draw)));})
                {Execution=new(HostMode.Graphical,RuntimeScope.Viewport,[new("draw",ApplicationPhase.Render)])};
            BoardGame.Kernel.RuntimePluginSelection Select(RuntimePluginDefinition p)=>new(p.Id,p.Version,p.Api,BoardGame.Kernel.RuntimeConfiguration.Empty);
            var content=Presentation ?? new ViewportComposition([Select(callback)],[callback]);
            var suppliedTarget=content.Catalog.Any(p=>p.Provides.Contains("render.target"));
            var startup=configuration.Startup with {Plugins=[..configuration.Startup.Plugins,..(suppliedTarget?Array.Empty<BoardGame.Kernel.RuntimePluginSelection>():[Select(target)]),..content.Plugins]};
            var next=await RuntimeHost.StartScopedAsync(startup,[..configuration.Catalog,..(suppliedTarget?Array.Empty<RuntimePluginDefinition>():[target]),..content.Catalog],[],HostMode.Graphical,
                RuntimeScope.Viewport,instance,dispatch:GraphicsWindowHost.Dispatch);
            if(disposed || current!=generation) {await next.DisposeAsync();return;}
            try {drawing=next.Service<DrawingTarget>("render.target");ConfigureScope?.Invoke(next);}
            catch {await next.DisposeAsync();throw;}
            renderScope=next;lastFrame=clock.Elapsed;timer.Start();GraphicsChanged?.Invoke();
        }
        catch(Exception error) {if(!disposed && current==generation) {Error=error.Message;timer.Stop();Input?.Invoke("error",0,0);}}
    }
    private void ReleaseAttachment()
    {
        generation++;
        var scope=renderScope;renderScope=null;var owner=graphicsHost;graphicsHost=null;
        Shutdown=Task.WhenAll(Shutdown,CloseAsync(scope,owner),attachment);
        GraphicsChanged?.Invoke();
    }
    private async Task CloseAsync(RuntimeHost? scope,GraphicsWindowHost? owner)
    {
        // Release is called on UI before awaiting runtime cleanup, so its reference count is serialized.
        var root=owner?.Release() ?? Task.CompletedTask;
        try {if(scope!=null)await scope.DisposeAsync();await root;}
        catch(Exception error) {Error=error.Message;}
    }
    private DrawFrame Frame()=>new(Background,new(Zoom,PanX,PanY));
    private void Render()
    {
        if (disposed || renderScope==null || handle == 0 || !GetClientRect(handle, out var rect) || rect.Right < 1 || rect.Bottom < 1) return;
        try
        {
            var scale=TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            if(!cameraInitialized) {renderScale=scale;Zoom=(float)scale;cameraInitialized=true;}
            else if(scale!=renderScale)
            {
                var ratio=(float)(scale/renderScale);Zoom*=ratio;PanX*=ratio;PanY*=ratio;renderScale=scale;
                CancelInput();
            }
            if (surface == null || width != rect.Right || height != rect.Bottom)
            {
                ReleaseGraphics(); width = rect.Right; height = rect.Bottom;
                surface=renderScope.Service<RenderBackend>(RenderingPlugin.Capability).CreateViewport(new(handle,width,height,scale));
            }
            if(autoFit)
            {
                Zoom=Math.Max(.1f,Math.Min(width/canvasWidth,height/canvasHeight));
                PanX=(width-canvasWidth*Zoom)/2; PanY=FixedCanvas?(height-canvasHeight*Zoom)/2:0;
            }
            TextBridge?.Sync(Zoom, PanX, PanY);
            var now=clock.Elapsed;surface!.Render(Frame(),context=>drawing.Present(context,()=>renderScope.Render(now-lastFrame)));lastFrame=now;Frames++;Error=null;
        }
        catch (Exception e) { Error = e.Message; ReleaseGraphics(); timer.Stop(); Input?.Invoke("error", 0, 0); }
    }
    // WM_KEY* uses VK_RETURN for both Enter keys. The extended-key bit is stable on release.
    private int KeyId(nuint w, nint l) =>
        DetailedKeys && w == 13 && ((long)l & (1L << 24)) != 0 ? 0x1000D : (int)w;

    private void BeginCapture(nint hwnd)
    {
        // SetCapture on the current owner can synchronously send WM_CAPTURECHANGED.
        if (DetailedKeys && GetCapture()==hwnd) return;
        Focus(); SetFocus(hwnd); SetCapture(hwnd);
    }

    private void EndCapture(nuint buttons)
    {
        // Other buttons can still be held. Releasing the capture then can strand a key outside the HWND.
        if (!DetailedKeys || (buttons & 0x73) == 0) ReleasePointer();
    }

    private nint ProcessMessage(nint hwnd, uint message, nuint w, nint l)
    {
        if (message==7) focusSequence++;
        if (TextBridge is {} editor)
        {
            try
            {
                if (editor.Handle(message,w,ref l,out var result)) return result;
            }
            catch (Exception error)
            {
                Error=error.Message;
                Input?.Invoke("error",0,0);
                return 0;
            }
        }
        float x = (short)((long)l & 0xffff), y = (short)(((long)l >> 16) & 0xffff);
        switch (message)
        {
            case 0x201: case 0x203:
                BeginCapture(hwnd);
                downX=x; downY=y; clickCandidate=true;
                var isDouble=lastClick>0 && Environment.TickCount64-lastClick<=GetDoubleClickTime()
                    && Math.Abs(x-clickX)<=GetSystemMetrics(36) && Math.Abs(y-clickY)<=GetSystemMetrics(37);
                if(isDouble) { lastClick=0; clickCandidate=false; }
                Input?.Invoke(isDouble?"double-click":"down",(x-PanX)/Zoom,(y-PanY)/Zoom); return 0;
            case 0x202:
                if(clickCandidate && Math.Abs(x-downX)+Math.Abs(y-downY)<=8*Zoom) {lastClick=Environment.TickCount64;clickX=x;clickY=y;}
                else lastClick=0;
                clickCandidate=false; Input?.Invoke("up",(x-PanX)/Zoom,(y-PanY)/Zoom); EndCapture(w); return 0;
            case 0x207 or 0x208 or 0x209 or 0x20B or 0x20C or 0x20D when DetailedKeys:
                bool middle=message<=0x209;
                int button=middle ? 4 : (int)(w>>16)==1 ? 5 : 6;
                if (message is 0x208 or 0x20C)
                {
                    if (heldKeys.Remove(button,out var name)) KeyChanged?.Invoke(name,false);
                    EndCapture(w);
                }
                else if (TextBridge?.Composing != true)
                {
                    BeginCapture(hwnd);
                    string name=middle ? "mouse-middle" : button==5 ? "mouse-x1" : "mouse-x2";
                    if (heldKeys.TryAdd(button,name))
                    {
                        KeyPressed?.Invoke(name);
                        KeyChanged?.Invoke(name,true);
                    }
                }
                return middle ? 0 : 1;
            case 0x204: case 0x207:
                if (FixedCanvas && (message == 0x207 || UsesSecondaryPointer == null)) return 0;
                BeginCapture(hwnd); lastClick=0; clickCandidate=false;
                panning=!FixedCanvas && (message==0x207 || UsesSecondaryPointer?.Invoke((x-PanX)/Zoom,(y-PanY)/Zoom)!=true); lastX=x; lastY=y;
                Input?.Invoke(panning?"cancel":"right-down",(x-PanX)/Zoom,(y-PanY)/Zoom); return 0;
            case 0x205: case 0x208:
                if (FixedCanvas && (message == 0x208 || UsesSecondaryPointer == null)) return 0;
                panning=false; Input?.Invoke("right-up",(x-PanX)/Zoom,(y-PanY)/Zoom); EndCapture(w); return 0;
            case 0x200:
                if (panning) { autoFit=false; PanX += x-lastX; PanY += y-lastY; lastX=x; lastY=y; }
                if(Math.Abs(x-downX)+Math.Abs(y-downY)>8*Zoom) clickCandidate=false;
                Input?.Invoke("move", (x-PanX)/Zoom, (y-PanY)/Zoom); return 0;
            case 0x20A:
                var client = new Point { X = (int)x, Y = (int)y };
                if (ScreenToClient(hwnd, ref client)) Wheel(client.X, client.Y, (short)((ulong)w >> 16));
                return 0;
            case 0x100: case 0x104:
                if (DetailedKeys && TextBridge?.Composing == true) break;
                int keyId=KeyId(w,l);
                var key=MapKey?.Invoke(keyId,ControlPressed,AltPressed);
                if(key!=null)
                {
                    if(((long)l & (1L<<30))==0)
                    {
                        heldKeys[keyId]=key;
                        KeyPressed?.Invoke(key);
                        KeyChanged?.Invoke(key,true);
                    }
                    return 0;
                }
                break;
            case 0x101: case 0x105:
                // Ctrl/Alt or a new binding may change MapKey while a key is held.
                if(!heldKeys.Remove(KeyId(w,l),out var released) && !DetailedKeys)
                    released=MapKey?.Invoke((int)w,ControlPressed,AltPressed);
                if(released!=null){KeyChanged?.Invoke(released,false);return 0;}break;
            case 0x215:
                if(releasingCapture) break;
                goto case 0x1F;
            case 0x8: KeyboardLost((nint)w); CancelInput();break;
            case 0x1F: CancelInput();break;
        }
        return CallWindowProc(previous, hwnd, message, w, l);
    }
    private delegate nint WindowProc(nint hwnd, uint message, nuint w, nint l);
    public void CancelInput()
    {
        heldKeys.Clear();
        panning=false;ResetClickSequence();
        if(handle!=0 && GetCapture()==handle) ReleasePointer();
        Input?.Invoke("cancel",0,0);
    }
    private void ReleasePointer() { releasingCapture=true; try {ReleaseCapture();} finally {releasingCapture=false;} }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref Point point);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] private static extern nint CreateWindowEx(int ex, string cls, string title, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll", EntryPoint="CallWindowProcW")] private static extern nint CallWindowProc(nint proc, nint hwnd, uint msg, nuint w, nint l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll")] private static extern nint SetCapture(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
}
