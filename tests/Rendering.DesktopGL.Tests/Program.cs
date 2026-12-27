using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using BoardGame.Kernel;
using BoardGame.Rendering;
using BoardGame.Resources;
using BoardGame.Runtime;

Probe.Offscreen = args.Contains("--offscreen");
Probe.Output=Path.GetFullPath(args.Length>0?args[0]:".scratch/application-loop/desktopgl-contract.json");
AppBuilder.Configure<Probe>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);
return Probe.Failed?1:0;

public sealed class Probe : Avalonia.Application
{
    public static bool Offscreen;
    public static string Output="";public static bool Failed;
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var panel=new Grid {ColumnDefinitions=new("*,*")};
            var window=new Window {Title="Rendering contract verification",Width=900,Height=500,Content=panel};
            if (Offscreen)
            {
                window.Position = new(-4000, -2500);
                window.ShowActivated = window.ShowInTaskbar = false;
            }
            desktop.MainWindow=window;window.Opened+=async(_,_)=>await Run(window,panel);
        }
        base.OnFrameworkInitializationCompleted();
    }
    private static void Check(bool value,string message) {if(!value)throw new Exception(message);}
    private static async Task Drawn(PlatformViewport viewport,int after=0)
    {
        for(var i=0;i<150;i++)
        {if(viewport.Error!=null)throw new Exception(viewport.Error);if(viewport.Frames>after)return;await Task.Delay(30);}
        throw new Exception("Viewport did not draw");
    }
    private static GraphicsConfiguration Config(RuntimePluginDefinition plugin)=>new(new(1,"graphics","1",
        [new(plugin.Id,plugin.Version,plugin.Api,RuntimeConfiguration.Empty)]),[plugin]);
    private static async Task Run(Window window,Grid panel)
    {
        var errors=new List<string>();var screenshots=new List<string>();var input=new List<string>();
        var configuration=Config(DesktopGlBackend.Plugin());
        var files=new Dictionary<string,ReadOnlyMemory<byte>>
        {
            ["image.png"]=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"assets/cards.png")),
            ["font.otf"]=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"assets/font.otf"))
        };
        var assets=new AssetSet(files,new Dictionary<string,ImageReference>{{"single",new("image.png")},{"rotated",new("image.png",2,2,140,190,true,10,15,220,170)}},new Dictionary<string,string>(),new("font.otf","license"));
        var layers = new Dictionary<PlatformViewport, LayerChecks>();
        PlatformViewport Create(int column)
        {
            var view=new PlatformViewport(configuration) {MapKey=(key,_,_)=>key==0x41?"a":null};Grid.SetColumn(view,column);
            var checks = new LayerChecks(files["font.otf"]);
            layers.Add(view, checks);
            view.Paint=draw=>
            {
                draw.ConfigureResources(assets);draw.Box(new(5,5,200,200),new(30,90,120));
                draw.Text("中文视口 / 旋转裁剪",10,10,new(255,255,255),20);
                draw.Image("single",assets,new(10,50,180,100));draw.Image("rotated",assets,new(200,50,90,120));
                checks.Draw(draw);
            };
            panel.Children.Add(view);return view;
        }
        PlatformViewport? one=null,two=null;
        try
        {
            Check(DesktopGlBackend.Identity.SupportsNativeAot,"DesktopGL verified native capability missing");
            one=Create(0);two=Create(1);await Drawn(one);await Drawn(two);
            Check(DesktopGlBackend.LiveBackends==1 && DesktopGlBackend.LiveDevices==2,"Window did not share one backend with independent devices");
            one.Input+=(kind,_,_)=>input.Add(kind);one.KeyPressed+=input.Add;
            var point=(nint)((80<<16)|80);
            var inputChild=GetWindow(one.NativeHandle,5);Check(inputChild!=0,"Missing native GL child");
            SendMessage(inputChild,0x201,0,point);SendMessage(inputChild,0x202,0,point);
            SendMessage(inputChild,0x100,0x41,0);SendMessage(one.NativeHandle,0x8,0,0);
            Check(input.Contains("down") && input.Contains("up") && input.Contains("a") && input.Contains("cancel"),"Native mouse/key/focus input missing");
            LayerChecks.VerifyInput(one, inputChild);
            Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
            for(var cycle=0;cycle<3;cycle++)
            {
                var before=one.Frames;window.Width+=35;window.Height+=20;one.ChangeZoom(1.1f);await Drawn(one,before+2);
                var image=Path.ChangeExtension(Output,$".{cycle}.png");one.SaveImage(image);screenshots.Add(image);
                using (var bitmap = SkiaSharp.SKBitmap.Decode(image))
                {
                    Check(bitmap.Width > 100 && bitmap.Height > 100, "Capture invalid");
                    layers[one].Verify(one, bitmap);
                }
                one.Dispose();panel.Children.Remove(one);await one.Shutdown;
                Check(DesktopGlBackend.LiveDevices==1 && DesktopGlBackend.LiveBackends==1,"Closing one viewport released sibling/backend");
                one=Create(0);await Drawn(one);Check(one.CachedImages==1 && two.CachedImages==1,"Texture caches lost or shared");
            }
            var transient=Create(0);transient.Dispose();panel.Children.Remove(transient);await transient.Shutdown;
            Check(DesktopGlBackend.LiveDevices==2,"Canceled initialization leaked a device");
            one.Dispose();two.Dispose();panel.Children.Clear();await Task.WhenAll(one.Shutdown,two.Shutdown);
            Check(DesktopGlBackend.LiveDevices==0 && DesktopGlBackend.LiveBackends==0,"Graphics resources survived final shutdown");
            await TextInputChecks.Verify(panel, configuration);
            var failedPlugin=RenderingPlugin.Backend(new("failure","1","windows-x64",false),()=>new BrokenBackend());
            var failed=new PlatformViewport(Config(failedPlugin));panel.Children.Add(failed);
            for(var i=0;i<100 && failed.Error==null;i++)await Task.Delay(30);
            Check(failed.Error?.Contains("injected device failure")==true,"Device failure not diagnosed");
            failed.Dispose();panel.Children.Remove(failed);await failed.Shutdown;
            one=Create(0);await Drawn(one);one.Dispose();panel.Children.Remove(one);await one.Shutdown;
        }
        catch(Exception error) {errors.Add(error.ToString());}
        finally
        {
            one?.Dispose();two?.Dispose();panel.Children.Clear();
            if(one!=null)await one.Shutdown;if(two!=null)await two.Shutdown;
            for(var i=0;i<100 && PlatformViewport.LiveNativeWindows!=0;i++)await Task.Delay(20);
            window.Close();
            if(PlatformViewport.LiveNativeWindows!=0)errors.Add("Native windows survived top-level close");
            Failed=errors.Count>0;Directory.CreateDirectory(Path.GetDirectoryName(Output)!);
            File.WriteAllText(Output,JsonSerializer.Serialize(new Report(!Failed,errors,screenshots,input,DesktopGlBackend.LiveDevices,DesktopGlBackend.LiveBackends,PlatformViewport.LiveNativeWindows),ReportJson.Default.Report));
        }
    }
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window,uint command);
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window,uint message,nuint w,nint l);
    private sealed class BrokenBackend : IRenderBackend
    {
        public RenderBackendDescriptor Descriptor=>new("failure","1","windows-x64",false);
        public IRenderSurface CreateViewport(ViewportTarget target)=>throw new InvalidOperationException("injected device failure");
        public void Dispose() { }
    }
}
internal sealed record Report(bool Success,List<string> Errors,List<string> Screenshots,List<string> Input,int Devices,int Backends,int NativeWindows);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(Report))]
internal partial class ReportJson:JsonSerializerContext;
