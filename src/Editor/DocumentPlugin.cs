using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Media;

namespace BoardGame.Editor;

public static class DocumentPlugin
{
    public static void Activate(EditorApplication app,Window window,EditorPluginScope scope)
    {
        var documents=new DocumentWorkspace(legacyBoardDefaults:false);scope.Own(documents);scope.Provide("documents",documents);
        var shell=scope.Service<WorkspaceShell>("workspace");var commands=scope.Service<EditorCommands>("commands");
        var path = new TextBox { PlaceholderText = "另存为时，填写尚未创建的工程目录" };
        var name = new TextBlock { FontSize = 28, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var summary = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        var files = new ListBox { MaxHeight = 320 };
        var saveAs = new Button { Content = "保存到此目录" };
        var fileHeading = new TextBlock { FontSize=17,FontWeight=FontWeight.SemiBold };
        var openFile = new Button { Content="编辑所选文件", IsEnabled=false };
        void OpenFile()
        {
            if (files.SelectedItem is not string selected || shell.Panel("author.files") is not {} tab || tab.Content is not GameFilePanel editor) return;
            if (editor.Open(selected)) shell.ShowPanel(tab.Id);
        }
        void UpdateFileAction() => openFile.IsEnabled=files.SelectedItem is string file &&
            shell.Panel("author.files")?.Content is GameFilePanel editor && editor.Supports(file);
        files.SelectionChanged+=(_,_)=>UpdateFileAction();
        files.DoubleTapped+=(_,_)=>OpenFile();openFile.Click+=(_,_)=>OpenFile();
        void PanelsChanged()=>UpdateFileAction();
        shell.PanelsChanged+=PanelsChanged;scope.Own(new Cleanup(()=>shell.PanelsChanged-=PanelsChanged));
        var hero = new Border { Padding=new(22,18),CornerRadius=new(8),Background=Brush.Parse("#223F50"),
            Child=new StackPanel {Spacing=6,Children={name,summary}} };
        name.Foreground=Brushes.White;summary.Foreground=Brush.Parse("#C9DEE4");
        var fileBar = new DockPanel();DockPanel.SetDock(openFile,Avalonia.Controls.Dock.Right);fileBar.Children.Add(openFile);fileBar.Children.Add(fileHeading);
        var destination = new Expander { Header="另存为新工程",HorizontalAlignment=HorizontalAlignment.Stretch,Content=
            new StackPanel {Spacing=8,Children={new TextBlock {Text="新工程目录"},path,saveAs}} };
        var overview = new StackPanel { Margin=new(8),Spacing=14,Children={hero,fileBar,files,destination} };
        scope.Service<PanelContributions>("panels").Register(scope,"document.overview","工程概览",()=>new ScrollViewer { Content = overview });
        saveAs.Click += async (_, _) => { try { await commands.Execute("document.save-as"); } catch(Exception error) { shell.Report(error.Message); } };
        path.TextChanged += (_, _) => { saveAs.IsEnabled = documents.Current != null && !string.IsNullOrWhiteSpace(path.Text); commands.Refresh(); };
        void Refresh()
        {
            var location = documents.Current?.DirectoryPath;
            name.Text = documents.Current == null ? "尚未打开工程" : location == null ? "未命名工程" : new DirectoryInfo(location).Name;
            var state = documents.Current == null ? "选择打开以继续" : documents.Dirty ? "有未保存修改" : "已保存";
            window.Title = name.Text + " · Board Game Builder" + (documents.Dirty ? " *" : "");
            shell.ShowProject(name.Text, state);
            summary.Text = location ?? (documents.Current == null ? "打开已有工程，或从全部命令中新建工程。" : "选择保存，为这个工程命名并选择存放位置。");
            var paths = documents.Current?.Paths ?? [];
            fileHeading.Text = $"工程文件  ·  {paths.Count}";
            if (files.ItemsSource is not IReadOnlyList<string> old || !old.SequenceEqual(paths)) files.ItemsSource = paths;
            saveAs.IsEnabled = documents.Current != null && !string.IsNullOrWhiteSpace(path.Text);
            commands.Refresh();
        }
        void Replaced() { path.Text = ""; shell.Report(""); }
        documents.Replaced += Replaced; documents.Changed += Refresh;
        scope.Own(new Cleanup(()=> { documents.Replaced -= Replaced; documents.Changed -= Refresh; }));
        async Task<string?> Destination() => (await window.StorageProvider.SaveFilePickerAsync(new() {
            Title = "为新工程目录命名", SuggestedFileName = "我的桌游" }))?.TryGetLocalPath();
        async Task<bool> SaveCurrent()
        {
            var target = string.IsNullOrWhiteSpace(documents.Location) ? await Destination() : documents.Location;
            if (target == null) return false;
            SaveAt(target);
            return true;
        }
        void SaveAt(string target)
        {
            var previous = documents.Location;
            try { documents.Location = target; documents.Save(); }
            catch { documents.Location = previous; throw; }
            documents.Location = documents.Current!.DirectoryPath!; path.Text="";
            shell.Report("工程已保存到 " + documents.Location);
        }
        async Task<bool> BeforeLeave()
        {
            if (!documents.Dirty) return true;
            return await Choose(window) switch {
                UnsavedChoice.Save => await SaveCurrent(), UnsavedChoice.Discard => true, _ => false };
        }
        scope.Own(app.BeforeShutdown(BeforeLeave));
        Add("document.new","新建工程",async ()=> {if(await BeforeLeave()) documents.Set(ModuleDocument.Create());},()=>true,"Ctrl+N");
        Add("document.open","打开工程",async ()=> {
            var folders = await window.StorageProvider.OpenFolderPickerAsync(new() { Title = "打开工程目录" });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is {} target && await BeforeLeave())
                documents.Set(ModuleDocument.Open(target));
        },()=>true,"Ctrl+O");
        Add("document.save","保存",async ()=> { await SaveCurrent(); },()=>documents.Current!=null,"Ctrl+S",CommandFocus.Global);
        Add("document.save-as","保存到指定目录",()=>Run(()=>SaveAt(path.Text!.Trim())),()=>documents.Current!=null && !string.IsNullOrWhiteSpace(path.Text));
        Add("document.close","关闭工程",async ()=> {if(await BeforeLeave()) documents.Set(null);},()=>documents.Current!=null);
        Add("document.undo","撤销",()=>Run(documents.Undo),()=>documents.CanUndo,"Ctrl+Z");
        Add("document.redo","重做",()=>Run(documents.Redo),()=>documents.CanRedo,"Ctrl+Y");
        Add("document.apply","应用配置草稿",()=>Run(documents.ApplyDrafts),()=>documents.Current!=null);
        Add("document.discard-fields","放弃所有字段草稿",()=>Run(documents.DiscardForms),()=>documents.HasPendingForms);
        void Add(string id,string title,Func<Task> action,Func<bool> enabled,string? shortcut=null,CommandFocus focus=CommandFocus.Author)
            =>commands.Register(scope,new(id,title,action,enabled,shortcut,focus));
    }
    private static Task Run(Action action) {action();return Task.CompletedTask;}
    public static async Task<UnsavedChoice> Choose(Window owner)
    {
        var dialog=new Window {Title="未保存的模块",Width=460,Height=180,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,Spacing=12};
        foreach(var (label,result) in new[] {("保存",UnsavedChoice.Save),("放弃",UnsavedChoice.Discard),("取消",UnsavedChoice.Cancel)})
        {var button=new Button {Content=label};button.Click+=(_,_)=>dialog.Close(result);buttons.Children.Add(button);}
        dialog.Content=new StackPanel {Margin=new Thickness(20),Spacing=16,Children={new TextBlock {Text="文档或配置草稿有未保存修改，是否保存？"},buttons}};
        return await dialog.ShowDialog<UnsavedChoice>(owner);
    }
}

public sealed class ConfigurationPanel : UserControl
{
    public TextBox Source { get; }=new() {AcceptsReturn=true,FontFamily=Avalonia.Media.FontFamily.Parse("Consolas")};
    public ConfigurationPanel(EditorPluginScope scope,string? file=null,bool yaml=false)
    {
        var documents=scope.Service<DocumentWorkspace>("documents");
        DocumentDraftTarget Target()=>new(file ?? documents.Current!.DefinitionPath,yaml);
        var reset=new Button {Content="放弃此草稿并重新读取"};reset.Click+=(_,_)=> {if(documents.Current!=null) documents.DiscardDraft(Target());};
        var root=new DockPanel();DockPanel.SetDock(reset,Avalonia.Controls.Dock.Top);root.Children.Add(reset);root.Children.Add(new ScrollViewer {Content=Source});Content=root;
        var loading=false;
        void Refresh()
        {
            loading=true;
            try {Source.IsEnabled=documents.Current!=null;var text=documents.Current==null?"":documents.Draft(Target()).Text;if(Source.Text!=text) Source.Text=text;}
            finally {loading=false;}
        }
        Source.PropertyChanged+=(_,e)=> {if(e.Property==TextBox.TextProperty && !loading && documents.Current!=null) documents.EditDraft(Target(),Source.Text ?? "");};
        scope.OnDocumentChanged(Refresh);Refresh();
    }
}
