using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using CordiSharp.Plugins.Avalonia;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Themes.Fluent;
using Dock.Model.Avalonia.Controls;

namespace BoardGame.Editor;

public sealed partial class WorkspaceShell : UserControl, IDisposable
{
    public WrapPanel Toolbar { get; } = new();
    private readonly TextBlock project = new() { FontWeight=FontWeight.SemiBold, VerticalAlignment=VerticalAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis };
    private readonly SelectableTextBlock status = new() { TextWrapping=TextWrapping.Wrap };
    private readonly DockControl surface = new();
    private readonly MenuItem view = new() { Header="_视图" };
    private readonly AutoCompleteBox search = new() { PlaceholderText="查找窗口", Width=155,
        FilterMode=AutoCompleteFilterMode.Contains, MinimumPrefixLength=1 };
    private readonly MenuItem zoom=new() {Header="放大当前面板"};
    private sealed record WindowChoice(string Id,string Title)
    {
        public override string ToString()=>Title;
    }
    private readonly Dictionary<string,Tool> panels = new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> categories=new(StringComparer.Ordinal);
    private readonly Dictionary<string,MenuItem> entries = new(StringComparer.Ordinal);
    private readonly Window window;
    private readonly string? layoutPath;
    internal IEnumerable<Tool> Panels => panels.Values;
    internal event Action? PanelsChanged;
    internal event EventHandler<KeyEventArgs>? FloatingKeyDown;
    internal Tool? Panel(string id) => panels.GetValueOrDefault(id);
    internal Tool? SelectedPanel => factory.CurrentDockable as Tool;
    internal MenuItem Entry(string id) => entries[id];
    internal static string UserLayoutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BoardGameBuilder","editor","workspace-v1.json");

    public WorkspaceShell(Window window,string? layoutPath)
    {
        this.window=window;
        this.layoutPath=layoutPath;
        if (Application.Current is {} app && !app.Styles.OfType<DockFluentTheme>().Any())
            app.Styles.Add(new DockFluentTheme());
        Styles.Add(new Style(x=>x.OfType<WrapPanel>()) { Setters={
            new Setter(WrapPanel.ItemSpacingProperty,6d),new Setter(WrapPanel.LineSpacingProperty,6d) } });
        factory.DefaultHostWindowLocator=()=>{
            var floating=new HostWindow();
            floating.KeyDown+=(_,e)=>FloatingKeyDown?.Invoke(floating,e);
            return floating;
        };
        zoom.Click+=(_,_)=>ToggleZoom(SelectedPanel);
        surface.AddHandler(DoubleTappedEvent,(_,e)=>{
            var grip=(e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c=>c.Name=="PART_Grip");
            if(grip?.DataContext is Dock.Model.Core.IDock {ActiveDockable:Tool active})
            { ToggleZoom(active);e.Handled=true; }
        },RoutingStrategies.Bubble,handledEventsToo:true);
        surface.KeyDown+=(_,e)=>{if(e.Key==Key.Escape && enlarged!=null){EndZoom();e.Handled=true;}};
        factory.DockableRemoved+=(_,e)=>{if(enlarged!=null && e.Dockable==enlarged)EndZoom();};
        var menu=new Menu { Items={view}, VerticalAlignment=VerticalAlignment.Center };
        var top=new Grid { ColumnDefinitions=new("Auto,*,Auto,Auto"), Margin=new(10,6),ColumnSpacing=10 };
        top.Children.Add(menu); Grid.SetColumn(project,1);top.Children.Add(project);
        Grid.SetColumn(search,2);top.Children.Add(search);Grid.SetColumn(Toolbar,3);top.Children.Add(Toolbar);
        var footer=new ScrollViewer { Content=status, MaxHeight=64,Margin=new(12,3) };
        var root=new DockPanel();
        DockPanel.SetDock(top,Avalonia.Controls.Dock.Top);DockPanel.SetDock(footer,Avalonia.Controls.Dock.Bottom);
        root.Children.Add(top);root.Children.Add(footer);root.Children.Add(surface);Content=root;
        void Palette()
        {
            var light=ActualThemeVariant==ThemeVariant.Light;
            root.Background=Brush.Parse(light?"#F3F5F7":"#19212B");
            surface.Background=Brush.Parse(light?"#FFFFFF":"#212A35");
        }
        ActualThemeVariantChanged+=(_,_)=>Palette();Palette();
        view.SubmenuOpened+=(_,_)=>SyncChecks();
        search.DropDownClosed+=(_,_)=>{
            if(search.SelectedItem is WindowChoice choice)
            { ShowPanel(choice.Id); search.SelectedItem=null;search.Text=""; }
        };
        search.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){search.SelectedItem=null;search.Text="";search.IsDropDownOpen=false;}
            if(e.Key==Key.Enter && !string.IsNullOrWhiteSpace(search.Text) &&
                (search.SelectedItem is WindowChoice choice ? Panel(choice.Id) :
                Panels.FirstOrDefault(p=>p.Title.Contains(search.Text,StringComparison.CurrentCultureIgnoreCase))) is {} panel)
            { ShowPanel(panel.Id);search.Text="";search.IsDropDownOpen=false;e.Handled=true; }
        };
    }

    private static string Section(string id) => id switch
    {
        "document.overview" or "author.files" or "author.resources" or "author.workspace" => "工程",
        "author.layout" or "author.prototypes" or "author.media" or "author.animation" or "author.images" or "author.tts" => "内容制作",
        "author.flow" or "author.turns" or "author.scripts" or "author.extensions" or "author.configuration" or "author.yaml" => "规则设计",
        "play.controls" or "play.application" or "author.print" or "author.export" => "试玩与发布",
        _ => "工具与扩展"
    };

    internal void AddPanel(string id,string title,Control content,string? category)
    {
        var panel=new Tool { Id=id,Title=title,Content=content };
        panels.Add(id,panel);
        categories[id]=string.IsNullOrWhiteSpace(category)?Section(id):category;
        RebuildMenu();
        PanelsChanged?.Invoke();
    }

    internal void RemovePanel(string id)
    {
        if(!panels.Remove(id,out var panel)) return;
        if(IsShown(panel)) factory.RemoveDockable(panel,true);
        categories.Remove(id);
        panel.Content=null;
        RebuildMenu();
        PanelsChanged?.Invoke();
    }

    private void RebuildMenu()
    {
        entries.Clear();
        view.Items.Clear();
        foreach(var group in Panels.GroupBy(p=>categories[p.Id]).OrderBy(g=>Array.IndexOf(Categories,g.Key) < 0).ThenBy(g=>Array.IndexOf(Categories,g.Key)))
        {
            var submenu=new MenuItem { Header=group.Key };
            foreach(var panel in group)
            {
                var id=panel.Id;
                var item=new MenuItem {Header=panel.Title,ToggleType=MenuItemToggleType.CheckBox};
                item.Click+=(_,_)=>{ if(IsShown(panel)) factory.CloseDockable(panel);else ShowPanel(id); SyncChecks(); };
                entries.Add(id,item);submenu.Items.Add(item);
            }
            view.Items.Add(submenu);
        }
        view.Items.Add(new Separator());
        view.Items.Add(zoom);
        var reset=new MenuItem {Header="恢复默认布局"};
        reset.Click+=(_,_)=>ResetLayout();
        view.Items.Add(reset);
        search.ItemsSource=Panels.Select(p=>new WindowChoice(p.Id,p.Title)).ToArray();
        SyncChecks();
    }

    private static readonly string[] Categories=["工程","内容制作","规则设计","试玩与发布","工具与扩展"];
    private void SyncChecks()
    {
        zoom.IsEnabled=enlarged!=null || SelectedPanel!=null;
        foreach(var (id,item) in entries) item.IsChecked=IsShown(panels[id]);
    }

    public void ShowProject(string name,string state)=>project.Text=name+"   ·   "+state;
    public void Report(string message)=>status.Text=message;
}

public sealed class PanelContributions(AvaloniaUIService ui,WorkspaceShell shell)
{
    private readonly HashSet<string> ids=new(StringComparer.Ordinal);
    public int Count=>ids.Count;
    public void Register(EditorPluginScope owner,string id,string title,Func<Control> factory)=>Register(owner,id,title,factory,null);
    public void Register(EditorPluginScope owner,string id,string title,Func<Control> factory,string? category)
    {
        ui.OnUi(()=>
        {
            if(string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("Panel ID and title are required");
            if(!ids.Add(id)) throw new InvalidDataException("Duplicate panel: "+id);
            Control? control=null;
            var cleanup=new Cleanup(()=>{ids.Remove(id);shell.RemovePanel(id);(control as IDisposable)?.Dispose();});
            try
            {
                control=factory() ?? throw new InvalidDataException("Panel factory returned null: "+id);
                shell.AddPanel(id,title,control,category);
                owner.Own(cleanup);
            }
            catch { cleanup.Dispose();throw; }
        });
    }
}
