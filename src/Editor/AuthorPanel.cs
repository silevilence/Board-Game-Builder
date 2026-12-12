using Avalonia;
using Avalonia.Controls;
using BoardGame.Modules;
namespace BoardGame.Editor;

public sealed class AuthorPanel : UserControl
{
    private readonly EditorPluginScope context;
    private readonly DocumentWorkspace workspace;
    private readonly ComboBox collection=new() {ItemsSource=new[]{"entities","prototypes"},SelectedIndex=0};
    private readonly ComboBox entity=new();
    private readonly TextBox id=new() {PlaceholderText="新标识"};
    private readonly TextBox type=new() {Text="properties"};
    private readonly TextBox yaml=new() {AcceptsReturn=true,TextWrapping=Avalonia.Media.TextWrapping.NoWrap};
    private readonly TextBlock message=new() {TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private bool loading;
    private string? formKey;
    public AuthorPanel(EditorPluginScope context)
    {
        this.context=context;workspace=context.Service<DocumentWorkspace>("documents");
        collection.ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>((value,_)=>new TextBlock {Text=value=="entities"?"实体":"原型"});
        type.Text=workspace.ViewState.GetValueOrDefault("component.type","properties");
        yaml.PropertyChanged+=(_,e)=> {if(e.Property==TextBox.TextProperty && !loading && formKey!=null) workspace.EditForm(formKey,yaml.Text ?? "");};
        var fields=new StackPanel {Spacing=8,Margin=new(12)};
        void Field(string label,Control input)
        {
            input.HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch;
            fields.Children.Add(new StackPanel {Spacing=3,Children={new TextBlock {Text=label,FontSize=12},input}});
        }
        Field("对象类型",collection);
        Field("对象",entity);
        Field("组件类型",type);
        yaml.MinHeight=90;
        yaml.FontFamily=Avalonia.Media.FontFamily.Parse("Consolas");
        Field("组件内容 · YAML",yaml);
        var edits=new WrapPanel();
        Button(edits,"应用组件覆盖",()=>
        {
            var data=AuthorConfiguration.FromYaml(yaml.Text ?? "");
            workspace.ApplyForm(formKey ?? throw new InvalidOperationException("请选择组件"),doc=>Authoring.SetComponent(doc,Collection,Identity,type.Text ?? "",data));
        }).Classes.Add("accent");
        Button(edits,"读取组件 / 放弃此草稿",()=> {if(formKey!=null) workspace.DiscardForm(formKey);LoadComponent();});
        Button(edits,"校验配置",()=> {_=Document.Snapshot();});
        fields.Children.Add(edits);
        var create=new WrapPanel();
        Button(create,"创建原型",()=>Authoring.CreatePrototype(Document,id.Text ?? "",Collection=="entities"?entity.SelectedItem as string:null));
        Button(create,"实例化原型",()=>Authoring.Instantiate(Document,entity.SelectedItem as string ?? "",id.Text ?? ""));
        fields.Children.Add(new Expander {Header="原型与实例",HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,
            Content=new StackPanel {Spacing=6,Children={new TextBlock {Text="新标识"},id,create}}});
        fields.Children.Add(message);
        Content=new ScrollViewer {Content=fields};
        collection.SelectionChanged+=(_,_)=> {if(!loading) Refresh();};
        entity.SelectionChanged+=(_,_)=> {if(!loading && entity.SelectedItem is string selected) {workspace.Select(Collection,selected);LoadComponent();}};
        type.PropertyChanged+=(_,e)=> {if(e.Property==TextBox.TextProperty) {workspace.ViewState["component.type"]=type.Text ?? "";LoadComponent();}};
        void Selected()
        {
            if(workspace.Selection is not {} selected || loading) return;
            loading=true;collection.SelectedItem=selected.Collection;loading=false;Refresh();
        }
        workspace.SelectionChanged+=Selected;context.Own(new Cleanup(()=>workspace.SelectionChanged-=Selected));context.OnDocumentChanged(Refresh);Selected();Refresh();
        Button Button(Panel buttons,string label,Action action)
        {
            var button=new Button {Content=label};
            button.Click+=(_,_)=> {try {action();message.Text=label switch { "校验配置"=>"配置校验通过。", "读取组件 / 放弃此草稿"=>"已重新读取组件。", _=>label+"已完成，可撤销。" };} catch(Exception e) {message.Text=e.Message;}};buttons.Children.Add(button);return button;
        }
    }
    private ModuleDocument Document=>context.Document ?? throw new InvalidOperationException("请打开模块");
    private string Collection=>collection.SelectedItem as string ?? "entities";
    private string Identity=>entity.SelectedItem as string ?? throw new InvalidOperationException("请选择实体或原型");
    private void Refresh()
    {
        if(loading) return;loading=true;
        try
        {
            var selected=workspace.Selection is {} selection && selection.Collection==Collection?selection.Id:entity.SelectedItem as string;
            entity.ItemsSource=(context.Document?.Configuration[Collection] as System.Text.Json.Nodes.JsonArray ?? []).Select(e=>e!["id"]!.GetValue<string>()).ToArray();entity.SelectedItem=selected; if(entity.SelectedIndex<0 && entity.ItemCount>0) entity.SelectedIndex=0;
        }
        catch(Exception e) {message.Text=e.Message;}
        finally {loading=false;}
        LoadComponent();
    }
    private void LoadComponent()
    {
        if(loading) return;loading=true;
        try
        {
            formKey=null;
            if(context.Document==null || entity.SelectedItem==null) {yaml.Text="";yaml.IsEnabled=false;return;}
            formKey=$"组件 YAML/{Collection}/{Identity}/{type.Text}";
            var draft=workspace.Form(formKey,()=>
            {
                var config=AuthorConfiguration.Expand(Document.Configuration);
                var component=Authoring.Find(config,Collection,Identity)["components"]!.AsArray().FirstOrDefault(c=>c!["type"]!.GetValue<string>()==type.Text);
                return AuthorConfiguration.ToYaml(component?["data"]?.AsObject() ?? new());
            });
            yaml.IsEnabled=true;if(yaml.Text!=draft.Text) yaml.Text=draft.Text;
        }
        catch(Exception e) {message.Text=e.Message;}
        finally {loading=false;}
    }
}
