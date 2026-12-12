using Avalonia;
using Avalonia.Controls;
using BoardGame.Authoring;
namespace BoardGame.Editor;

public sealed class ExportPanel : UserControl,IDisposable
{
    private readonly ExportWorkflow workflow;
    private readonly EditorCommands commands;
    private readonly TextBox details=new(){IsReadOnly=true,AcceptsReturn=true,MinHeight=180,MaxHeight=360,TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly ComboBox providers=new(){HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};
    private readonly StackPanel fields=new(){Spacing=8};
    private readonly TextBlock description=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly TextBlock progress=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly Button preflight=new(){Content="依赖预检"};
    private readonly Button export=new(){Content="导出当前草稿"};
    private readonly Button cancel=new(){Content="取消"};
    private bool refreshing;
    private string identity="";
    private readonly Dictionary<string,TextBox> parameterInputs=new(StringComparer.Ordinal);
    private sealed record Choice(string Id,string Title){public override string ToString()=>Title;}
    public ExportPanel(EditorPluginScope scope)
    {
        export.Classes.Add("accent");
        workflow=scope.Service<ExportWorkflow>("exports");
        commands=scope.Service<EditorCommands>("commands");
        var layout=new Grid{Margin=new Thickness(20),ColumnDefinitions=new("*,*"),ColumnSpacing=20};
        layout.Children.Add(new ScrollViewer{Content=new StackPanel{Spacing=12,Children={new TextBlock{Text="导出方式"},providers,description,fields}}});
        var status=new ScrollViewer{Content=new StackPanel{Spacing=12,Children={
            new WrapPanel{Children={preflight,export,cancel}},progress,new Expander { Header="查看发布诊断", HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch, Content=details }}}};
        Grid.SetColumn(status,1);layout.Children.Add(status);Content=layout;
        providers.SelectionChanged+=(_,_)=>{if(!refreshing && providers.SelectedItem is Choice choice)try{workflow.Selected=choice.Id;}catch(Exception error){progress.Text="发布配置错误："+error.Message;}};
        preflight.Click+=async(_,_)=>await commands.Execute("author.export.check");export.Click+=async(_,_)=>await commands.Execute("author.export.run");cancel.Click+=async(_,_)=>await commands.Execute("author.export.cancel");
        workflow.Changed+=Refresh;commands.Changed+=Refresh;Refresh();
    }
    private void Refresh()
    {
        refreshing=true;
        try
        {
            var available=workflow.Providers.Items;var selected=available.SingleOrDefault(p=>p.Id==workflow.Selected);
            var key=string.Join(";",available.Select(p=>p.Id))+"/"+workflow.Selected+"/"+workflow.Generation;
            if(identity!=key)
            {
                identity=key;var choices=available.Select(p=>new Choice(p.Id,p.Title)).ToList();
                if(selected==null && workflow.Selected.Length>0)choices.Add(new(workflow.Selected,workflow.Selected+"（未启用，配置保留）"));
                providers.ItemsSource=choices;providers.SelectedItem=choices.SingleOrDefault(p=>p.Id==workflow.Selected);
                fields.Children.Clear();parameterInputs.Clear();
                var optional=new StackPanel {Spacing=8};
                if(selected!=null)foreach(var parameter in selected.Operation.Parameters)
                {
                    var id=selected.Id;var name=parameter.Key;
                    var group=parameter.Value.Required?fields:optional;
                    group.Children.Add(new TextBlock{Text=parameter.Value.Description,TextWrapping=Avalonia.Media.TextWrapping.Wrap});
                    var input=new TextBox{Text=workflow.Parameter(id,name)};
                    input.PropertyChanged+=(_,e)=>{if(!refreshing && e.Property==TextBox.TextProperty)try{workflow.SetParameter(id,name,input.Text ?? "");}catch(Exception error){progress.Text="发布配置错误："+error.Message;}};
                    ToolTip.SetTip(input,name);parameterInputs.Add(name,input);group.Children.Add(input);
                }
                if(optional.Children.Count>0) fields.Children.Add(new Expander { Header="可选导出参数",HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,Content=optional });
            }
            if(selected!=null)foreach(var input in parameterInputs){var text=workflow.Parameter(selected.Id,input.Key);if(input.Value.Text!=text)input.Value.Text=text;}
            description.Text=selected==null?"选择已启用的导出提供者；缺失提供者的配置会保留。":selected.Description+"\n产物："+selected.ArtifactKind+"；目标："+string.Join(", ",selected.Platforms)+"\n前提："+string.Join("；",selected.Dependencies);
            cancel.IsVisible=workflow.Running;
            providers.IsEnabled=fields.IsEnabled=!workflow.Running;
            preflight.IsEnabled=commands.CanExecute("author.export.check");export.IsEnabled=commands.CanExecute("author.export.run");cancel.IsEnabled=commands.CanExecute("author.export.cancel");
            progress.Text=workflow.Progress+(workflow.Source is {} source?"\n发布快照："+source.Version+"；文档代次 "+source.Identity.Generation:"");
            details.Text=workflow.Details;
        }
        finally {refreshing=false;}
    }
    public void Dispose(){workflow.Changed-=Refresh;commands.Changed-=Refresh;}
}
