using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BoardGame.Kernel;

namespace BoardGame.Editor;

internal static class WorkspaceVerification
{
    public static Window Create(string source,string output)
    {
        Directory.CreateDirectory(output);
        var profile=Path.Combine(output,Guid.NewGuid().ToString("N"),"workspace.json");
        var host=new EditorHost(source,layoutPath:profile);
        host.Window.Opened+=async(_,_) =>
        {
            var checks=new List<string>();
            string? failure=null;
            try
            {
                await host.Ready;
                var shell=host.Application.Service<WorkspaceShell>("workspace");
                var panels=shell.Panels.ToArray();
                foreach(var id in new[]{"author.resources","author.layout","author.prototypes"})
                    if(!shell.IsShown(shell.Panel(id)!)) throw new Exception("Missing default pane: "+id);
                foreach(var width in new[]{1360,980})
                {
                    host.Window.Width=width;host.Window.Height=width==980?650:820;
                    foreach(var tab in panels)
                    {
                        if(shell.IsShown(tab)) shell.Entry(tab.Id).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        shell.Entry(tab.Id).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        if(!shell.IsShown(tab))throw new Exception("View menu: "+tab.Id);
                        if(tab.Content is FormatPanel format)await format.Ready;

                        for(var i=0;i<40 && TopLevel.GetTopLevel((Control)tab.Content!)==null;i++)await Task.Delay(30);
                        await Task.Delay(50);
                        if(tab.Content is not Control view || view.Bounds.Width<100 || view.Bounds.Height<10){
                            File.WriteAllLines(Path.Combine(output,"visual-tree.txt"),shell.GetVisualDescendants().OfType<Control>()
                                .Select(c=>$"{c.GetType().Name} {c.Name} {c.Bounds} {c.DataContext?.GetType().Name} {(c as TextBlock)?.Text}"));
                            throw new Exception("Unarranged panel: "+tab.Id);
                        }
                        using var picture=new RenderTargetBitmap(new((int)host.Window.Bounds.Width,(int)host.Window.Bounds.Height));
                        picture.Render(host.Window);
                        picture.Save(Path.Combine(output,$"{width}-{tab.Id}.png"),PngBitmapEncoderOptions.Default);
                        checks.Add(width+" / "+tab.Id);
                    }
                }
                shell.ShowPanel("document.overview");
                await Task.Delay(80);
                var inventory=((Control)shell.Panel("document.overview")!.Content!).GetVisualDescendants().OfType<ListBox>().Single(x=>x.IsEffectivelyVisible);
                inventory.SelectedItem="game.start.json";
                var edit=shell.GetVisualDescendants().OfType<Button>().Single(x=>Equals(x.Content,"编辑所选文件"));
                if(!edit.IsEnabled)throw new Exception("Cannot edit selected file");
                edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(40);
                if(!shell.IsShown(shell.Panel("author.files")!) ||
                    !shell.GetVisualDescendants().OfType<ComboBox>().Any(c=>c.IsEffectivelyVisible && Equals(c.SelectedItem,"game.start.json")))
                    throw new Exception("Overview lost file selection");
                checks.Add("overview opens selected file");
                shell.ResetLayout();
                var board=shell.Panel("author.layout")!;
                var control=(Control)board.Content!;
                var factory=board.Factory!;
                var target=shell.Panel("author.resources")!;
                var manager=shell.GetVisualDescendants().OfType<Dock.Avalonia.Controls.DockControl>().First().DockManager;
                void Drop(Dock.Model.Core.DockOperation operation)
                {
                    if(!manager.ValidateDockable(board,target.Owner!,Dock.Model.Core.DragAction.Move,operation,true))
                        throw new Exception("Dock target rejected "+operation);
                }
                Drop(Dock.Model.Core.DockOperation.Bottom);
                if(board.Owner==target.Owner)throw new Exception("Split drop did not create a separate group");
                Drop(Dock.Model.Core.DockOperation.Fill);
                if(board.Owner!=target.Owner)throw new Exception("Center drop did not group tabs");
                checks.Add("bottom split and center tab drop");
                factory.FloatDockable(board);
                await Task.Delay(300);
                if(TopLevel.GetTopLevel(control) is not Window floating || floating==host.Window)
                    throw new Exception("Board did not move into a floating host");
                var snapshot=shell.CaptureLayout();
                File.WriteAllText(Path.Combine(output,"layout.json"),snapshot);
                shell.SaveLayout();
                var reopened=new EditorHost(source,layoutPath:profile);
                reopened.Window.Show();
                try
                {
                    await reopened.Ready;
                    var restored=reopened.Application.Service<WorkspaceShell>("workspace").Panel(board.Id)!;
                    await Task.Delay(180);
                    if(TopLevel.GetTopLevel((Control)restored.Content!) is not Window restoredWindow || restoredWindow==reopened.Window)
                        throw new Exception("Floating placement did not survive reopening the editor");
                }
                finally {await reopened.Application.RequestShutdown();reopened.Window.Close();}
                var offscreen=System.Text.Json.Nodes.JsonNode.Parse(snapshot)!;
                var geometry=offscreen["Windows"]!["$values"]![0]!;
                geometry["X"]=999999;geometry["Y"]=999999;
                shell.RestoreLayout(offscreen.ToJsonString());
                board=shell.Panel("author.layout")!;
                await Task.Delay(300);
                if(!ReferenceEquals(board.Content,control) || TopLevel.GetTopLevel(control)==host.Window ||
                    TopLevel.GetTopLevel(control)==null)throw new Exception("Floating layout restore");
                var returned=(Window)TopLevel.GetTopLevel(control)!;
                if(!host.Window.Screens.All.Any(s=>s.WorkingArea.Contains(returned.Position+new PixelPoint(32,12))))
                    throw new Exception("Floating window was outside the available monitors");
                factory.MoveDockable((Dock.Model.Core.IDock)board.Owner!, (Dock.Model.Core.IDock)shell.Panel("author.resources")!.Owner!,board,null);
                shell.ShowPanel(board.Id);
                await Task.Delay(150);
                if(TopLevel.GetTopLevel(control)!=host.Window)throw new Exception("Redock failed");
                var originalWidth=control.Bounds.Width;
                var grip=shell.GetVisualDescendants().OfType<Control>().Single(c=>c.Name=="PART_Grip" && c.DataContext==board.Owner);
                using var pointer=new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
                var pressed=new PointerPressedEventArgs(grip,pointer,host.Window,new Point(),0,new(),KeyModifiers.None);
                grip.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent,pressed));
                await Task.Delay(120);
                if(control.Bounds.Width<=originalWidth)throw new Exception("Panel did not enlarge");
                shell.ToggleZoom(board);
                await Task.Delay(120);
                if(Math.Abs(control.Bounds.Width-originalWidth)>2)throw new Exception("Panel did not restore size");
                factory.PinDockable(board);
                if(!factory.IsDockablePinned(board))throw new Exception("Auto-hide failed");
                shell.RestoreLayout(shell.CaptureLayout());
                board=shell.Panel(board.Id)!;
                if(!factory.IsDockablePinned(board))throw new Exception("Auto-hide restore");
                shell.ResetLayout();
                await Task.Delay(150);
                host.Window.Width=1360;host.Window.Height=820;
                await Task.Delay(220);
                var table=((LayoutPanel)((FormatPanel)shell.Panel("author.layout")!.Content!).Content!).Table;
                var viewport=table.Surface;
                for(var i=0;i<100 && table.RenderedFrames==0;i++) await Task.Delay(25);
                var queue=host.Application.Service<DocumentWorkspace>("documents");
                var entity=queue.Current!.Snapshot().Initial.Entities.Keys.First();
                queue.Select("entities",entity);
                if(table.Selected!=entity)throw new Exception("Selection not reflected on the board");
                await Task.Delay(80);
                using var defaultLayout=new RenderTargetBitmap(new((int)host.Window.Bounds.Width,(int)host.Window.Bounds.Height));
                defaultLayout.Render(host.Window);
                var nativeImage=Path.Combine(output,"board.png");
                viewport.SaveImage(nativeImage);
                using var boardImage=new Bitmap(nativeImage);
                using var composite=new RenderTargetBitmap(defaultLayout.PixelSize);
                using(var drawing=composite.CreateDrawingContext())
                {
                    drawing.DrawImage(defaultLayout,new Rect(defaultLayout.Size));
                    drawing.DrawImage(boardImage,new Rect(viewport.TranslatePoint(default,host.Window)!.Value,viewport.Bounds.Size));
                }
                composite.Save(Path.Combine(output,"default.png"),PngBitmapEncoderOptions.Default);
                checks.Add("disk reopen, disconnected monitor, float, redock, title double-tap, auto-hide restore, shared selection");
                shell.RestoreLayout(snapshot.Replace("author.layout","missing.plugin",StringComparison.Ordinal));
                if(shell.Panel("author.layout") is not {} available || shell.IsShown(available))
                    throw new Exception("Missing plugin recovery");
                shell.ShowPanel("author.layout");
                checks.Add("missing plugin and reopening hidden panel");
            }
            catch(Exception error){failure=error.ToString();}
            finally
            {
                File.WriteAllText(Path.Combine(output,"workspace.json"),Wire.Json(new {success=failure==null,checks,error=failure}));
                host.Application.Service<DocumentWorkspace>("documents").Set(null);
                host.Window.Close();
            }
        };
        return host.Window;
    }
}
