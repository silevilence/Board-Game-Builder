using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BoardGame.Kernel;
using BoardGame.Runtime;
namespace BoardGame.Player;

internal sealed record GameSetup(uint Seed,int Mode,string[] Humans,string? Preset=null)
{
    public static GameSetup Parse(LoadedModule module,string? seed,int mode,IEnumerable<string> humans)
    {
        if(!uint.TryParse(seed,out var value)) throw new InvalidDataException("种子必须是 0 至 4294967295 的整数。");
        var seats=humans.ToArray();
        if(mode is <0 or >3) throw new InvalidDataException("请选择有效的本地模式。");
        if(mode==3) return new(value,mode,[]);
        if(seats.Length==0 || seats.Distinct().Count()!=seats.Length || seats.Any(id=>!module.Initial.Seats.Any(s=>s.Id==id)))
            throw new InvalidDataException("至少选择一个有效的真人席位，其余席位由 CPU 控制。");
        if(mode==0 && seats.Length!=1) throw new InvalidDataException("单人模式请选择一名真人；多名真人请选择热座或同屏分视角。");
        return new(value,mode,seats);
    }
}

internal sealed class GameSetupWindow : Window
{
    internal readonly TextBox Seed=new();
    internal readonly ComboBox Mode=new() {ItemsSource=new[] {"单人 + CPU","本地热座","同屏分视角","全 CPU 观战"},HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly ComboBox Preset=new() {HorizontalAlignment=HorizontalAlignment.Stretch};
    internal readonly Dictionary<string,CheckBox> Humans=[];
    private LoadedModule module;
    internal LoadedModule SelectedModule=>module;
    private readonly StackPanel seatsPanel=new();
    private bool loading;
    private readonly TextBlock error=new() {TextWrapping=TextWrapping.Wrap,Foreground=Brushes.IndianRed};
    public GameSetupWindow(LoadedModule module,GameSetup current,Func<string,Task<LoadedModule>>? loadPreset=null)
    {
        this.module=module;
        Title="开局设置";Width=470;SizeToContent=SizeToContent.Height;CanResize=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Seed.Text=current.Seed.ToString();Mode.SelectedIndex=current.Mode;
        var panel=new StackPanel {Spacing=12,Margin=new Thickness(24)};
        panel.Children.Add(new TextBlock {Text="开局设置",FontSize=24});
        panel.Children.Add(new TextBlock {Text="确认后开始新对局；取消保留当前对局。",TextWrapping=TextWrapping.Wrap});
        if(loadPreset!=null && GamePresets.Choices(module).Count>0)
        {
            Preset.ItemsSource=GamePresets.Choices(module).Keys.ToArray();Preset.SelectedItem=GamePresets.Selected(module);
            panel.Children.Add(new TextBlock {Text="游戏配置 / 人数"});panel.Children.Add(Preset);
            Preset.SelectionChanged+=async (_,_)=>
            {
                if(Preset.SelectedItem is not string selected || loading) return;
                loading=true;Preset.IsEnabled=false;error.Text="正在加载配置…";
                try
                {
                    var next=await loadPreset(selected);
                    var humans=Humans.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray();
                    this.module=next;BuildSeats(humans);error.Text="";
                }
                catch(Exception e) {error.Text=e.Message;Preset.SelectedItem=GamePresets.Selected(this.module);}
                finally {loading=false;Preset.IsEnabled=true;}
            };
        }

        panel.Children.Add(new TextBlock {Text="本地模式"});panel.Children.Add(Mode);
        var seatsTitle=new TextBlock { Text="真人席位（其他席位由 CPU 控制）" };panel.Children.Add(seatsTitle);
        panel.Children.Add(seatsPanel);BuildSeats(current.Humans);
        var modeHint=new TextBlock {TextWrapping=TextWrapping.Wrap};
        panel.Children.Add(modeHint);
        void UpdateMode()
        {
            seatsTitle.IsVisible=seatsPanel.IsVisible=Mode.SelectedIndex!=3;
            modeHint.Text=Mode.SelectedIndex switch { 0=>"选择一个你要控制的席位。",1=>"轮到下一位玩家时，交接屏会遮住上一位的画面。",
                2=>"每位玩家有自己的视角，同一屏幕上的玩家可以看到彼此的画面。",_=>"所有席位由 CPU 控制，你可以观看整场对局。" };
        }
        Mode.SelectionChanged+=(_,_)=>UpdateMode();UpdateMode();
        panel.Children.Add(new TextBlock {Text="随机种子（相同种子可重现开局）"});panel.Children.Add(Seed);
        panel.Children.Add(error);
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10};
        var cancel=new Button {Content="取消",IsCancel=true};cancel.Click+=(_,_)=>Close();
        var start=new Button {Content="开始新对局",IsDefault=true};start.Classes.Add("accent");start.Click+=(_,_)=>Confirm();
        buttons.Children.Add(cancel);buttons.Children.Add(start);panel.Children.Add(buttons);
        Content=new ScrollViewer {Content=panel,MaxHeight=700};
    }
    internal bool TryRead(out GameSetup? setup)
    {
        if(loading) {setup=null;return false;}
        try {setup=GameSetup.Parse(module,Seed.Text,Mode.SelectedIndex,Humans.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key)) with {Preset=GamePresets.Selected(module)};return true;}
        catch(InvalidDataException e) {error.Text=e.Message;setup=null;return false;}
    }
    internal void Confirm() {if(TryRead(out var setup)) Close(setup);}
    private void BuildSeats(string[] selected)
    {
        Humans.Clear();seatsPanel.Children.Clear();
        foreach(var seat in module.Initial.Seats)
        {
            var check=new CheckBox {Content=seat.Id,IsChecked=selected.Contains(seat.Id)};
            Humans.Add(seat.Id,check);seatsPanel.Children.Add(check);
        }
    }
}
