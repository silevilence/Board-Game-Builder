using Avalonia;
using Avalonia.Controls;
using Dock.Model.Avalonia;
using Dock.Model.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Avalonia.Json;
using Dock.Settings;

namespace BoardGame.Editor;

public sealed partial class WorkspaceShell
{
    private readonly Factory factory=new();
    private readonly AvaloniaDockSerializer serializer=new();
    private IRootDock? layout;
    private Tool? enlarged;

    internal void ToggleZoom(Tool? panel)
    {
        if(enlarged!=null){EndZoom();return;}
        if(panel?.Owner is not IToolDock group || layout==null)return;
        if(factory.FindRoot(panel)?.Window?.Host is Window floating)
        {
            floating.WindowState=floating.WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        enlarged=panel;
        surface.IsDockingEnabled=false;
        surface.Layout=group;
        zoom.Header="还原面板大小";
    }

    private void EndZoom()
    {
        if(enlarged==null)return;
        enlarged=null;
        surface.Layout=layout;
        surface.IsDockingEnabled=true;
        zoom.Header="放大当前面板";
    }


    internal void StartLayout()
    {
        DockSettings.UseFloatingDockAdorner=true;
        DockSettings.UsePinnedDockWindow=true;
        if(layoutPath!=null && File.Exists(layoutPath))
        {
            try
            {
                RestoreLayout(File.ReadAllText(layoutPath));
                return;
            }
            catch(Exception ex){Report("上次的窗口布局无法打开，已恢复默认布局。"+ex.Message);}
        }
        ResetLayout();
    }

    private ToolDock Group(string id,double proportion,Alignment alignment,params string[] ids)
    {
        var tools=ids.Select(Panel).OfType<Tool>().Cast<IDockable>().ToArray();
        return new ToolDock {Id=id,Proportion=proportion,Alignment=alignment,
            VisibleDockables=factory.CreateList(tools),ActiveDockable=tools.FirstOrDefault()};
    }

    internal void ResetLayout()
    {
        DetachLayout();
        var root=factory.CreateRootDock();
        root.IsFocusableRoot=true;
        var row=new ProportionalDock {Id="workspace.row",Orientation=Dock.Model.Core.Orientation.Horizontal,
            VisibleDockables=factory.CreateList<IDockable>(),IsCollapsable=false};
        var groups=new List<ToolDock>();
        if(Panel("author.layout")?.Content is FormatPanel { SupportsDocument:true })
        {
            groups.Add(Group("workspace.resources",.20,Alignment.Left,"author.resources"));
            groups.Add(Group("workspace.editor",.52,Alignment.Top,"author.layout"));
            groups.Add(Group("workspace.properties",.28,Alignment.Right,"author.prototypes"));
        }
        else groups.Add(Group("workspace.editor",1,Alignment.Top,"document.overview"));
        foreach(var group in groups.Where(g=>g.VisibleDockables?.Count>0))
        {
            if(row.VisibleDockables.Count>0) row.VisibleDockables.Add(factory.CreateProportionalDockSplitter());
            row.VisibleDockables.Add(group);
        }
        row.ActiveDockable=groups.FirstOrDefault(g=>g.Id=="workspace.editor");
        root.VisibleDockables=factory.CreateList<IDockable>(row);
        root.ActiveDockable=row;
        Mount(root);
        if(row.ActiveDockable is IDock {ActiveDockable: Tool active}) ShowPanel(active.Id);
    }

    private void Mount(IRootDock root)
    {
        layout=root;
        factory.InitLayout(root);
        surface.Layout=root;
        SyncChecks();
    }

    private void DetachLayout()
    {
        if(layout==null)return;
        EndZoom();
        surface.Layout=null;
        layout.ExitWindows.Execute(null);
        layout=null;
        foreach(var panel in Panels){panel.Owner=null;panel.OriginalOwner=null;}
    }

    private static IEnumerable<IRootDock> Roots(IRootDock root)
    {
        yield return root;
        foreach(var window in root.Windows?.ToArray() ?? [])
            if(window.Layout is {} child)
                foreach(var nested in Roots(child)) yield return nested;
    }

    private static IEnumerable<IDockable> Pinned(IRootDock root)=>
        (root.LeftPinnedDockables ?? []).Concat(root.TopPinnedDockables ?? [])
        .Concat(root.RightPinnedDockables ?? []).Concat(root.BottomPinnedDockables ?? []);

    internal bool IsShown(Tool panel)=>layout!=null && Roots(layout).Any(r=>
        factory.Find(r,d=>ReferenceEquals(panel,d)).Any() || Pinned(r).Contains(panel));

    internal void ShowPanel(string id)
    {
        if(layout==null || Panel(id) is not {} panel) return;
        if(enlarged!=panel)EndZoom();
        if(!IsShown(panel))
        {
            var groups=factory.Find(layout,d=>d is IToolDock).OfType<IToolDock>().ToArray();
            var target=groups.FirstOrDefault(g=>g==panel.Owner) ?? groups.FirstOrDefault(g=>g.Id=="workspace.editor") ?? groups.FirstOrDefault();
            if(target==null)
            {
                target=Group("workspace.editor",1,Alignment.Top);
                var parent=layout.VisibleDockables?.OfType<IProportionalDock>().FirstOrDefault() as IDock ?? layout;
                factory.AddDockable(parent,target);
                parent.ActiveDockable=target;
            }
            factory.AddDockable(target,panel);
        }
        if(factory.IsDockablePinned(panel)) factory.PreviewPinnedDockable(panel);
        else factory.SetActiveDockable(panel);
        if(panel.Owner is IDock owner) factory.SetFocusedDockable(owner,panel);
        factory.ActivateWindow(panel);
        SyncChecks();
    }

    internal string CaptureLayout()
    {
        if(layout==null) throw new InvalidOperationException("工作区尚未打开");
        foreach(var root in Roots(layout))root.Window?.Save();
        return serializer.Serialize<IRootDock>(layout);
    }

    internal void RestoreLayout(string json)
    {
        var root=serializer.Deserialize<IRootDock>(json) ?? throw new InvalidDataException("没有窗口布局");
        var restored=Roots(root).SelectMany(r=>factory.Find(r,d=>d is Tool).Concat(Pinned(r))).OfType<Tool>().Distinct().ToArray();
        if(restored.Length>0 && restored.All(p=>!panels.ContainsKey(p.Id)))
        {
            ResetLayout();
            return;
        }
        if(restored.GroupBy(p=>p.Id).Any(g=>g.Count()>1))throw new InvalidDataException("窗口标识重复");
        DetachLayout();
        foreach(var panel in restored)
        {
            if(Panel(panel.Id) is not {} registered)continue;
            panel.Content=registered.Content;
            panel.Title=registered.Title;
            panels[panel.Id]=panel;
        }
        foreach(var floating in Roots(root).SelectMany(r=>r.Windows ?? [])) KeepOnScreen(floating);
        Mount(root);
        foreach(var missing in restored.Where(p=>!panels.ContainsKey(p.Id))) factory.RemoveDockable(missing,true);
        RebuildMenu();
    }

    private void KeepOnScreen(IDockWindow floating)
    {
        var screens=window.Screens;
        if(screens.All.Any(s=>s.WorkingArea.Contains(new PixelPoint((int)floating.X+32,(int)floating.Y+12))))return;
        var screen=screens.ScreenFromWindow(window) ?? screens.Primary;
        if(screen==null)return;
        floating.X=screen.WorkingArea.X+24;
        floating.Y=screen.WorkingArea.Y+24;
        floating.Width=Math.Min(floating.Width,screen.WorkingArea.Width/screen.Scaling);
        floating.Height=Math.Min(floating.Height,screen.WorkingArea.Height/screen.Scaling);
    }

    internal void SaveLayout()
    {
        if(layout==null || layoutPath==null)return;
        var temporary=layoutPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(layoutPath))!);
            File.WriteAllText(temporary,CaptureLayout());
            File.Move(temporary,layoutPath,true);
        }
        catch(Exception ex){Report("窗口布局保存失败："+ex.Message);}
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }

    public void Dispose()=>DetachLayout();
}
