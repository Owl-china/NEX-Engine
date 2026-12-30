using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace Nex.Tools;

// One column per appearance. The brushes live for the STA lifetime, just like the window's
// shared styles. Changing a column updates existing drawings and controls without rebuilding rows.
internal sealed record StudioLook(string Id,string Name,Dictionary<string,Color> Colors)
{
    public bool Light
    {
        get
        {
            var shell=Colors["Shell"];
            return .2126*shell.ScR+.7152*shell.ScG+.0722*shell.ScB>.35;
        }
    }
    public SolidColorBrush Sample(string key)
    {
        var brush=new SolidColorBrush(Colors[key]);
        brush.Freeze();
        return brush;
    }
}

internal static class StudioPalette
{
    // Only the shared brush and the gradient stops bind to a channel. Individual cells,
    // including hot hover paths, keep direct references to the same brush.
    internal sealed class Channel:DependencyObject
    {
        internal static readonly DependencyProperty ToneProperty=DependencyProperty.Register(
            "Tone",typeof(Color),typeof(Channel),new PropertyMetadata(Colors.Transparent));
        internal Color Tone { get=>(Color)GetValue(ToneProperty);set=>SetValue(ToneProperty,value); }
        SolidColorBrush? brush;
        internal SolidColorBrush Brush
        {
            get
            {
                if(brush!=null)return brush;
                brush=new SolidColorBrush(Tone);
                BindingOperations.SetBinding(brush,SolidColorBrush.ColorProperty,Binding());
                return brush;
            }
        }
        internal Binding Binding()=>new(){Source=this,Path=new PropertyPath(ToneProperty),Mode=BindingMode.OneWay};
    }

    internal static readonly StudioLook[] All=ReadLooks();
    internal static StudioLook Classic=>All[0];
    internal static StudioLook Current {get;private set;}=Classic;
    static readonly Dictionary<string,Channel> channels=new(StringComparer.Ordinal);
    static StudioLook[] ReadLooks()
    {
        using var stream=typeof(StudioPalette).Assembly.GetManifestResourceStream("Nex.StudioPalettes.tsv")
            ??throw new InvalidDataException("未找到内置配色表");
        using var input=new StreamReader(stream);
        string[] ids=input.ReadLine()!.Split('\t'),names=input.ReadLine()!.Split('\t');
        if(ids.Length!=names.Length||ids[0]!="Id"||names[0]!="Name"||ids[1]!="00"||ids.Distinct().Count()!=ids.Length)
            throw new InvalidDataException("内置配色表列名有误");
        var columns=ids.Skip(1).Select((id,i)=>new StudioLook(id,names[i+1],new(StringComparer.Ordinal))).ToArray();
        while(input.ReadLine() is {} line)
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            var cells=line.Split('\t');
            if(cells.Length!=ids.Length)throw new InvalidDataException("配色表列数有误 "+cells[0]);
            for(int i=0;i<columns.Length;i++)
                columns[i].Colors.Add(cells[0],(Color)ColorConverter.ConvertFromString(cells[i+1]));
        }
        return columns;
    }
    internal static Channel Role(string key)
    {
        if(!channels.TryGetValue(key,out var channel))
            channels.Add(key,channel=new Channel{Tone=Current.Colors[key]});
        return channel;
    }
    internal static SolidColorBrush Brush(string key)=>Role(key).Brush;
    internal static void Apply(StudioLook look)
    {
        if(look==Current)return;
        Current=look;
        // A redraw can realize a template with a previously unused colour.
        foreach(var (key,channel) in channels.ToArray())channel.Tone=look.Colors[key];
    }

    internal static StudioLook ReadPreference(string? file)
    {
        if(file==null)return Classic;
        try
        {
            if(new FileInfo(file) is {Exists:true,Length:>0 and <=64})
            {
                string id=File.ReadAllText(file).Trim();
                return All.FirstOrDefault(t=>t.Id==id)??Classic;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){ }
        return Classic;
    }
    internal static bool Remember(string? file,StudioLook look)
    {
        if(file==null)return true;
        // A failed write never destroys the previous preference or another editor's file.
        string pending=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(pending,look.Id);
            File.Move(pending,file,true);
            return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            try{File.Delete(pending);}catch(Exception ignored) when(ignored is IOException or UnauthorizedAccessException){}
            return false;
        }
    }
}

// Styles can freeze a literal Freezable. A bound Color keeps this shared brush live across styles,
// templates, popups and drawings. No windows or visual descendants are held by the palette.
[MarkupExtensionReturnType(typeof(SolidColorBrush))]
public sealed class StudioBrushExtension(string role):MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider)=>StudioPalette.Brush(role);
}
public sealed class StudioColorExtension:Binding
{
    public StudioColorExtension(string role)
    {
        Source=StudioPalette.Role(role);
        Path=new PropertyPath(StudioPalette.Channel.ToneProperty);
        Mode=BindingMode.OneWay;
    }
}
