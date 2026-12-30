#if NEX_BETA
using System;
using System.IO;
using System.Text.Json;
using Nex.Engine;
using Nex.Engine.Audio;
using Nex.Engine.Formats;
using static Nex.App.OpsCanvas;

namespace Nex.App;

internal static class CommandSettings
{
    private static readonly string FileName=Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"NexEngine","Beta","interface.json");
    private static readonly string[] Names={"盟军侧栏","盟军侧栏尺寸","界面动效","菜单强调色","菜单音量","雷达扫描线","图标名称","画质等级"};
    private static readonly string[][] Options={
        ["航电","经典","增强"],["自动","100%","150%","200%"],["标准","精简"],
        ["冰蓝","琥珀","银白"],["静音","25%","50%","75%","100%"],["开启","关闭"],["高清","原始"],
        ["自动","极低","低","中","高","超高"]};
    private static readonly int[] Values=Read();
    public static QualityLevel Quality => (QualityLevel)Values[7];
    private static int row;
    private static bool unsaved;
    public static bool Enhanced=>Values[0]!=1;
    public static bool Avionics=>Values[0]==0;
    public static bool Motion=>Values[2]==0;
    public static (byte R,byte G,byte B) Accent=>Values[3] switch{0=>Ice,1=>Amber,_=>Snow};
    public static float Volume=>.25f*Values[4];
    public static bool Scan=>Values[5]==0;
    public static bool Labels=>Values[6]==0;
    public static float AvionicsSize(float auto)=>Values[1] switch{1=>1,2=>1.5f,3=>2,_=>auto};
    public static float Scale(int w,int h)
    {
        if(!Enhanced)return 1;
        float size=Values[1] switch{1=>1,2=>1.5f,3=>2,_=>w>=2400&&h>=1250?2:w>=1560&&h>=880?1.5f:1};
        return Math.Min(size,h<660||w<1100?1:h<880||w<1400?1.5f:2);
    }
    private static int[] Read()
    {
        try
        {
            var v=JsonSerializer.Deserialize<int[]>(File.ReadAllText(FileName));
            return Normalize(v);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return Normalize(null);}
    }
    internal static int[] Normalize(int[]? v)
    {
        if (v?.Length == 7) Array.Resize(ref v, Names.Length);
        if (v == null || v.Length != Names.Length) return [0,0,0,1,3,0,0,0];
        for (int i=0; i<v.Length; i++)
            v[i] = i==7 && (uint)v[i]>=Options[i].Length ? 0 : Math.Clamp(v[i],0,Options[i].Length-1);
        return v;
    }
    private static void Set(int r,int value)
    {
        row=r;
        Values[r]=(value+Options[r].Length)%Options[r].Length;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName,JsonSerializer.Serialize(Values)); unsaved=false;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){unsaved=true;}
        Signal();
    }
    internal static KeyboardEditor? Editor;
    public static bool Update(OpsCanvas g,InputState input,OpsKeys keys)
    {
        float x=g.W/2-382,y=g.H/2-315;
        if(Editor!=null)
        {
            if(Editor.Update(g,input))Editor=null;
            return false;
        }
        if(input.LeftPressed && g.Hit(x+324,y+547,192,54))
        {
            Editor=new KeyboardEditor(KeyBindings.Current);
            return false;
        }
        if(keys[Key.Escape] || input.LeftPressed&&g.Hit(x+531,y+547,202,54))return true;
        if(keys[Key.Up])row=(row+Names.Length-1)%Names.Length;
        if(keys[Key.Down])row=(row+1)%Names.Length;
        if(keys[Key.Left])Set(row,Values[row]-1);
        if(keys[Key.Right]||keys[13])Set(row,Values[row]+1);
        if(input.LeftPressed)
            for(int i=0;i<Names.Length;i++)
            {
                float step=500f/Options[i].Length;
                for(int j=0;j<Options[i].Length;j++)
                    if(g.Hit(x+233+j*step,y+89+i*51,step-4,43))Set(i,j);
            }
        return false;
    }
    public static void Draw(OpsCanvas g)
    {
        float x=g.W/2-382,y=g.H/2-315;
        if(Editor!=null){Editor.Draw(g);return;}
        g.Box(0,0,g.W,g.H,Night,.67f);
        g.Box(x,y,764,630,Night,.97f);g.Corners(x,y,764,630,Ice,18);
        g.Text("游戏设置",x+30,y+21,31,Snow);
        g.Text("SYSTEM   /   PREFERENCES",x+732,y+35,13,Ice,1,1);
        g.Line(x+30,y+78,x+734,y+78,Mist,.35f);
        for(int i=0;i<Names.Length;i++)
        {
            float top=y+89+i*51,step=500f/Options[i].Length;
            if(row==i)g.Box(x+14,top+12,3,20,Ice);
            g.Text(Names[i],x+31,top+8,18,row==i?Snow:Mist);
            for(int j=0;j<Options[i].Length;j++)
                g.Option(Options[i][j],x+233+j*step,top,step-4,43,j==Values[i],Ice);
        }
        int width=(int)MathF.Round(g.W*g.S), height=(int)MathF.Round(g.H*g.S);
        var profile=GraphicsQuality.Selected(width,height);
        var source=GraphicsQuality.Override.HasValue?"开发覆盖":Quality==QualityLevel.Auto?"自动推荐":"已选画质";
        var basis=(GraphicsQuality.Override??Quality)==QualityLevel.Auto
            ? $"  专用显存 {SpriteRenderer.DedicatedVideoMiB} MiB  {width}×{height}" : "";
        g.Text($"{source} {Options[7][(int)profile.Level]}  地表最高{profile.TerrainFactor}×{basis}  进图生效",x+31,y+498,16,Ice,max:703);
        g.Text("航电与增强侧栏仅用于盟军，经典版保留原布局。",x+31,y+531,14,Mist);
        g.Text(unsaved?"设置仅本次生效，无法写入配置":"自动保存      ↑ ↓ 选择      ← → 调整",x+30,y+564,15,unsaved?Red:Mist);
        g.Option("自定义快捷键",x+324,y+547,192,54,true,Ice,18);
        g.Primary("返回    ESC",x+531,y+547,202,Ice);
    }

    private static System.Threading.Tasks.Task<SoundOutput>? opening;
    private static SoundOutput? audio;
    internal static void PrepareAudio()
    {
        if(Volume>0&&audio==null)opening??=System.Threading.Tasks.Task.Run(()=>new SoundOutput());
    }
    private static SoundClip? pulse;
    public static void Signal()
    {
        if(Volume==0)return;
        if(pulse==null)
        {
            short[] data=new short[2150];
            for(int i=0;i<data.Length;i++)
            {
                double t=(double)i/SoundOutput.SampleRate;
                data[i]=(short)(3900*(Math.Sin(t*5410)+.52*Math.Sin(t*8115))*Math.Exp(-t*53)*Math.Min(t*950,1));
            }
            pulse=new SoundClip(data,SoundOutput.SampleRate);
        }
        PrepareAudio();
        audio??=opening!.GetAwaiter().GetResult();
        audio.Play(pulse,Volume*.55f);
    }
    public static void CloseAudio()
    {
        (audio??opening?.GetAwaiter().GetResult())?.Dispose();
        opening=null;audio=null;
    }
}
#endif
