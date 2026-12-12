using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;

namespace BoardGame.Player;

public sealed class PlayerApplication : Avalonia.Application
{
    private static PlayerCatalog catalog=null!;
    private static PlayerLaunch launch=null!;
    public override void Initialize()=>Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)desktop.MainWindow=new LaunchWindow(catalog,launch,desktop);
        base.OnFrameworkInitializationCompleted();
    }
    public static int Run(PlayerCatalog installed,PlayerLaunch requested)
    {catalog=installed;launch=requested;return AppBuilder.Configure<PlayerApplication>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);}

    private sealed class LaunchWindow : Window
    {
        private bool closed;
        public LaunchWindow(PlayerCatalog installed,PlayerLaunch requested,IClassicDesktopStyleApplicationLifetime desktop)
        {
            Title="Board Game Builder · 打开游戏";Width=640;Height=300;MinWidth=420;MinHeight=290;
            var path=new TextBox{Text=requested.Module ?? "",PlaceholderText="工程目录、game.start.json 或游戏包"};
            var message=new SelectableTextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
            var open=new Button{Content="开始游戏",IsDefault=true};var browse=new Button{Content="浏览…"};
            open.Classes.Add("accent");
            var row=new Grid {ColumnDefinitions=new("*,Auto"),ColumnSpacing=8};
            row.Children.Add(path);Grid.SetColumn(browse,1);row.Children.Add(browse);
            Content=new ScrollViewer {Content=new StackPanel{Margin=new(28),Spacing=12,Children={
                new TextBlock {Text="打开游戏",FontSize=26,FontWeight=Avalonia.Media.FontWeight.SemiBold},
                new TextBlock {Text="选择游戏入口或游戏包，也可以粘贴工程目录。"},row,open,message}}};
            var loading=false;
            void Update() => open.IsEnabled=!loading && !string.IsNullOrWhiteSpace(path.Text);
            path.TextChanged+=(_,_)=>Update();Update();
            Closed+=(_,_)=>closed=true;
            async Task Start()
            {
                if(loading || string.IsNullOrWhiteSpace(path.Text))return;
                loading=true;Update();browse.IsEnabled=path.IsEnabled=false;message.Text="正在加载…";
                try
                {
                    var lease=await installed.OpenAsync(path.Text ?? "",requested);
                    if(closed){await lease.DisposeAsync();return;}
                    var window=lease.Window;
                    desktop.MainWindow=window;window.Show();Close();
                }
                catch(Exception error){if(!closed){message.Text="无法打开游戏。"+error.Message;loading=false;browse.IsEnabled=path.IsEnabled=true;Update();}}
            }
            open.Click+=async(_,_)=>await Start();
            browse.Click+=async(_,_)=>
            {
                var selected=await StorageProvider.OpenFilePickerAsync(new(){Title="选择游戏入口或游戏包",AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("游戏入口或游戏包"){Patterns=["game.start.json","*.bgm"]},FilePickerFileTypes.All]});
                if(!closed && selected.Count==1)path.Text=selected[0].TryGetLocalPath();
            };
            if(requested.Module!=null)Opened+=async(_,_)=>await Start();
        }
    }
}
