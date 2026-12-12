using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BoardGame.Kernel;
namespace BoardGame.Editor;

// Shared file editor used by both the script and flow author panels.
public sealed class ScriptFileEditor : UserControl
{
    private readonly ComboBox paths = new();
    public void Open(string path) { if (paths.Items.Contains(path)) paths.SelectedItem = path; }
    public ScriptFileEditor(EditorPluginScope scope, string stateKey)
    {
        var documents = scope.Service<DocumentWorkspace>("documents");
        var text = new TextBox { AcceptsReturn = true, MinHeight = 220, FontFamily = FontFamily.Parse("Consolas") };
        var discard = new Button { Content = "放弃脚本草稿" }; var loading = false; string? selected = null;
        Content = new StackPanel { Children = { paths, discard, text } };
        void Refresh()
        {
            if (loading) return; loading = true;
            try
            {
                var files = documents.Current?.Paths.Where(p => p.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
                selected = documents.ViewState.GetValueOrDefault(stateKey);
                if (!files.Contains(selected)) selected = files.FirstOrDefault();
                paths.ItemsSource = files; paths.SelectedItem = selected;
                text.IsEnabled = selected != null; text.Text = selected == null ? "" : documents.Draft(selected).Text;
            }
            finally { loading = false; }
        }
        paths.SelectionChanged += (_, _) => { if (!loading && paths.SelectedItem is string path) { documents.ViewState[stateKey] = path; Refresh(); } };
        text.PropertyChanged += (_, e) =>
        {
            if (!loading && selected != null && e.Property == TextBox.TextProperty)
            { loading = true; try { documents.EditDraft(selected, text.Text ?? ""); } finally { loading = false; } }
        };
        discard.Click += (_, _) => { if (selected != null) documents.DiscardDraft(selected); };
        scope.OnDocumentChanged(Refresh); Refresh();
    }
}

public sealed class ScriptPanel : UserControl
{
    public ScriptPanel(EditorPluginScope context)
    {
        var sessions=context.Service<BoardSessionController>("board.sessions");
        var cancellation=context.Cancellation;
        var rules=new TextBox {AcceptsReturn=true,FontFamily=FontFamily.Parse("Consolas")};
        var cpu=new TextBox {AcceptsReturn=true,FontFamily=FontFamily.Parse("Consolas")};
        var diagnostics=new TextBox {IsReadOnly=true,AcceptsReturn=true,MinHeight=80,TextWrapping=TextWrapping.Wrap};
        var hot=new Button {Content="在下一命令边界热重载"};
        var scriptTabs=new TabControl(); var ruleTab=new TabItem {Header="规则",Content=new ScrollViewer {Content=rules}}; var cpuTab=new TabItem {Header="CPU",Content=new ScrollViewer {Content=cpu}};
        scriptTabs.Items.Add(ruleTab); scriptTabs.Items.Add(cpuTab);
        scriptTabs.Items.Add(new TabItem { Header = "工程 Lua 文件", Content = new ScriptFileEditor(context, "scripts.file") });
        var top=new WrapPanel {Children={hot,new TextBlock {Text="脚本修改会进入工程草稿。",VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center}}};
        var root=new DockPanel {Margin=new Thickness(8)}; DockPanel.SetDock(top,Avalonia.Controls.Dock.Top); DockPanel.SetDock(diagnostics,Avalonia.Controls.Dock.Bottom); root.Children.Add(top); root.Children.Add(diagnostics); root.Children.Add(scriptTabs); Content=root;
        ModuleDocument? loaded=null; string rulePath="",cpuPath="";
        void Refresh()
        {
            loaded=context.Document;
            rulePath=loaded?.ScriptPath("lua.rules") ?? ""; cpuPath=loaded?.ScriptPath("lua.cpu") ?? "";
            rules.IsEnabled=rulePath.Length>0;cpu.IsEnabled=cpuPath.Length>0;
            var ruleText=rulePath.Length==0?"未启用 Lua 规则":loaded?.Text(rulePath); var cpuText=cpuPath.Length==0?"未启用 Lua CPU":loaded?.Text(cpuPath);
            if(rules.Text!=ruleText) rules.Text=ruleText; if(cpu.Text!=cpuText) cpu.Text=cpuText;
            ruleTab.Header=rulePath.Length==0?"规则脚本":rulePath+" · 规则"; cpuTab.Header=cpuPath.Length==0?"CPU 脚本":cpuPath+" · CPU";
        }
        // Editing immediately joins document undo/save/dirty handling; loading is guarded.
        var loading=false;
        void Sync() { if(loading) return; loading=true; try { Refresh(); } finally {loading=false;} }
        rules.PropertyChanged+=(_,e)=> { if(e.Property==TextBox.TextProperty && !loading && loaded!=null && rulePath.Length>0) loaded.EditText(rulePath,rules.Text ?? ""); };
        cpu.PropertyChanged+=(_,e)=> { if(e.Property==TextBox.TextProperty && !loading && loaded!=null && cpuPath.Length>0) loaded.EditText(cpuPath,cpu.Text ?? ""); };
        diagnostics.IsVisible=false;
        hot.Click+=async (_,_)=> {
            hot.IsEnabled=false;diagnostics.IsVisible=true;
            try { if(context.Document==null) return; var result=await sessions.ReloadScripts(context.Document.Snapshot());if(!cancellation.IsCancellationRequested) diagnostics.Text=result; }
            catch(Exception e) { if(!cancellation.IsCancellationRequested) diagnostics.Text="重载失败，当前会话继续使用旧版：\n"+e.Message; }
            finally {if(!cancellation.IsCancellationRequested) hot.IsEnabled=true;}
        };
        context.OnDocumentChanged(Sync); Sync();
    }
}
