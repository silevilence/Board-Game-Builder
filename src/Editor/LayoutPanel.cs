using Avalonia.Controls;
using BoardGame.Kernel;
using BoardGame.View;
namespace BoardGame.Editor;

public sealed class LayoutPanel : UserControl,IDisposable
{
    private readonly InteractiveTable table;
    internal InteractiveTable Table=>table;
    private readonly TextBlock message=new();
    public LayoutPanel(EditorPluginScope context)
    {
        table=context.Service<BoardViewports>("board.viewports").Create(context);
        var documents=context.Service<DocumentWorkspace>("documents");
        table.SelectionChanged+=()=>{if(table.Selected is {} selected)documents.Select("entities",selected);};
        void ShowSelection()
        {
            var selected=documents.Selection;
            table.Hint(selected is {Collection:"entities"} ? selected.Value.Id : null,null);
        }
        documents.SelectionChanged+=ShowSelection;
        context.Own(new Cleanup(()=>documents.SelectionChanged-=ShowSelection));
        var kind=new ComboBox {ItemsSource=new[]{"free","square","hex"},SelectedIndex=0};
        kind.ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>((value,_)=>new TextBlock {Text=value switch {"free"=>"自由","square"=>"方格",_=>"六角"}});
        var size=new NumericUpDown {Minimum=8,Maximum=1000,Value=70};
        var apply=new Button {Content="应用布局"};
        apply.Classes.Add("accent");
        var fit=new Button {Content="适应窗口"};
        fit.Click+=(_,_)=>table.Surface.Fit();
        var top=new WrapPanel {Margin=new(10,6),Children={new TextBlock {Text="布局方式"},kind,new TextBlock {Text="格子尺寸"},size,apply,fit,message}};
        var root=new DockPanel(); DockPanel.SetDock(top,Avalonia.Controls.Dock.Top); root.Children.Add(top); root.Children.Add(table); Content=root;
        apply.Click+=(_,_)=> { try { context.Document?.EditConfiguration(c=>c["layout"]=System.Text.Json.Nodes.JsonNode.Parse(Wire.Json(new BoardLayout(kind.SelectedItem as string ?? "free",(double)(size.Value ?? 70))))); } catch(Exception e) {message.Text=e.Message;} };
        table.Gesture+=g=> {
            try { if(g.Entity!=null && context.Document is {} doc) Authoring.SetComponent(doc,"entities",g.Entity,"position",new() {["x"]=g.X,["y"]=g.Y}); }
            catch(Exception e) {message.Text=e.Message;}
        };
        table.RenderingError+=e=>message.Text=e;
        void Refresh()
        {
            try
            {
                if(context.Document==null) { table.Show(new([],BoardGame.Kernel.ResourcePool.Empty)); return; }
                var module=context.Document.Snapshot();
                // Author preview shows the initial configuration, never a mutable PlaySession state.
                var state=Wire.Copy(module.Initial); foreach(var entity in state.Entities.Values) { entity.Visibility="public"; entity.FaceUp=true; }
                var view=new BoardGame.Kernel.GameEngine(state).Project(state.Seats[0].Id); table.Show(TableScene.From(view,module.Resources));
                kind.SelectedItem=state.Layout?.Kind ?? "free"; size.Value=(decimal)(state.Layout?.Size ?? 70); message.Text="作者初始局面 · 拖动吸附；六角使用 q/r 坐标";
            }
            catch(Exception e) {message.Text=e.Message;}
        }
        context.OnDocumentChanged(Refresh); Refresh();table.Surface.Fit();ShowSelection();
    }
    public void Dispose()=>table.Dispose();
}
