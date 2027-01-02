using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace TileDesk;

internal sealed class NewTerrain:Window
{
    public TheaterSpec Selected { get; private set; }
    public int Columns {get;private set;}
    public int Rows {get;private set;}
    static SolidColorBrush Ink(string hex)=>new((Color)ColorConverter.ConvertFromString("#"+hex));
    readonly Dictionary<TheaterSpec,Button> cards=[];
    readonly TextBlock note=new(){FontSize=12,Margin=new Thickness(0,16,0,16)};
    readonly Button create=new(){Content="创建地图",IsDefault=true,Width=108,Height=36,Background=Ink("60E2CE"),Foreground=Ink("102B28"),FontWeight=FontWeights.Bold};
    readonly TextBox col=Number(),row=Number();
    static TextBox Number()=>new(){Text="100",Width=72,Height=34,MaxLength=3,Padding=new Thickness(10,0,5,0),VerticalContentAlignment=VerticalAlignment.Center,
        FontSize=15,Background=Ink("0B121A"),Foreground=Brushes.White,BorderBrush=Ink("3B5063"),CaretBrush=Brushes.White};
    public NewTerrain(MainWindow owner, Ra2AssetLibrary assets,TheaterSpec current){
        if(owner.IsLoaded)Owner=owner;
        Selected=current;
        Resources.MergedDictionaries.Add(owner.Resources);
        FontFamily=owner.FontFamily;FontSize=13;Title="NEX 地形编辑器   /   新建地图";
        Width=600;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;
        WindowStartupLocation=WindowStartupLocation.CenterOwner; Background=Ink("151D27");Foreground=Ink("E2EAF3");
        var root=new StackPanel{Margin=new Thickness(24)};
        var heading=new DockPanel{Margin=new Thickness(0,0,0,13)};
        heading.Children.Add(new TextBlock{Text="选择剧场",FontWeight=FontWeights.Bold,FontSize=18});
        heading.Children.Add(new TextBlock{Text="NEX  /  BC7",Foreground=Ink("60E2CE"),FontFamily=new FontFamily("Consolas"),HorizontalAlignment=HorizontalAlignment.Right});
        root.Children.Add(heading);
        var grid=new UniformGrid{Columns=3,Rows=2,Margin=new Thickness(-4,0,-4,16)};
        foreach(var spec in TheaterSpec.All){
            var card=new Button{Height=102,Margin=new Thickness(4),Padding=new Thickness(4),Background=Ink("202C39")};
            var stack=new StackPanel();
            try{
                var catalog=TileSetCatalog.Load(assets,extension:"."+spec.Extension)??throw new InvalidDataException(spec.Title);
                var tile=catalog.GetTileVariant(catalog.ClearTile,0,0)??throw new InvalidDataException(spec.Title);
                TileLibrary.RequireNative(tile);
                var swatch=new IsoTileSurface(150,58);
                // Crop a small continuous patch of the actual starting material.
                for(int y=-4;y<=4;y++)for(int x=-4;x<=4;x++){
                    var image=catalog.GetTileRandom(catalog.ClearTile,0,x+30,y+20)??tile;
                    swatch.DrawTile(image,0,45+30*(x-y),14+15*(x+y),x+y+20,0,TileLibrary.DirectColor);
                }
                stack.Children.Add(new Image{Source=TileLibrary.Raster(swatch),Width=150,Height=58});
                card.Click+=(_,_)=>Choose(spec);
            }catch(Exception e)when(e is InvalidDataException or IOException or UnauthorizedAccessException){
                card.IsEnabled=false;card.ToolTip=e.Message;
                stack.Children.Add(new TextBlock{Text="地形包不可用"});
            }
            var caption=new DockPanel{Margin=new Thickness(0,7,0,0)};
            caption.Children.Add(new TextBlock{Text=spec.Title,FontWeight=FontWeights.Bold});
            caption.Children.Add(new TextBlock{Text=spec.Extension.ToUpperInvariant(),Foreground=Ink("ABC0CF"),FontFamily=new FontFamily("Consolas"),HorizontalAlignment=HorizontalAlignment.Right});
            stack.Children.Add(caption);card.Content=stack;cards[spec]=card;grid.Children.Add(card);
        }
        root.Children.Add(grid);
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(new TextBlock{Text="地图尺寸",FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,18,0)});
        line.Children.Add(col);
        line.Children.Add(new TextBlock{Text="   ×   "});
        line.Children.Add(row);
        line.Children.Add(new TextBlock{Text="宽、高各 24 – 160",Margin=new Thickness(18,0,0,0),Foreground=Ink("94A6BB")});
        root.Children.Add(line);root.Children.Add(note);
        col.TextChanged+=(_,_)=>CheckSize();row.TextChanged+=(_,_)=>CheckSize();
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        footer.Children.Add(new Button{Content="取消",IsCancel=true,Width=80,Margin=new Thickness(0,0,8,0)});
        create.Click+=(_,_)=>DialogResult=true;
        footer.Children.Add(create);root.Children.Add(footer);
        Content=new Border{Background=Background,Child=root};
        Choose(current);
    }
    void Choose(TheaterSpec spec){
        Selected=spec;
        foreach(var (key,button) in cards){
            button.Background=Ink(key==spec?"184440":"202C39");
            button.BorderBrush=Ink(key==spec?"60E2CE":"2D3B4B");
        }
        CheckSize();
    }
    void CheckSize(){
        int.TryParse(col.Text,out int w);int.TryParse(row.Text,out int h);
        Columns=w;Rows=h;
        create.IsEnabled=cards[Selected].IsEnabled&&w is >=24 and <=160&&h is >=24 and <=160;
        note.Text=create.IsEnabled?$"{Selected.Title}  ·  {(2*w-1)*h:N0} 格    初始为平地，不包含出生点或单位。":"请选择可用剧场并输入范围内的尺寸。";
        note.Foreground=Ink(create.IsEnabled?"9BB2C6":"F7C079");
    }
}