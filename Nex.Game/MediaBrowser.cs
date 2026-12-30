#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;
using Nex.Engine.Audio;
using Entry=Nex.Engine.Formats.MediaCatalog.Entry;

namespace Nex.App;

public sealed partial class Ra2Game
{
    protected override void OnGameExit()
    {
        _menu?.ReleaseFrontierSetup();
        ReleaseClientMaps();
        UiText.ReleaseFonts();
        ReleasePowers();
        CommandSettings.CloseAudio();
        StopRecording();
        _saving?.GetAwaiter().GetResult();
        if(_lunarDetail!=null)ReleaseLunar();
        ReleaseSun();
        ReleaseV1();
        _mediaBrowser?.Dispose();
        _sound?.Dispose();
    }
    private MediaBrowser? _mediaBrowser;
    private bool _waitEscape;
    private bool UpdateMediaBrowser(float delta)
    {
        bool toggle=Bindings.Pressed(Input,"NexMedia");
        if(_waitEscape && Input.IsKeyDown(Key.Escape)) return true;
        _waitEscape=false;
        if(_mediaBrowser!=null)
        {
            if(toggle || Input.IsKeyDown(Key.Escape))
            {
                _waitEscape=Input.IsKeyDown(Key.Escape);
                _mediaBrowser.Dispose();
                _mediaBrowser=null;
            }
            else _mediaBrowser.Update(Input,delta);
            return true;
        }
        if(!toggle || Ra2AssetLibrary.FindGameDirectory() is not {} dir) return false;
        LeaveObserver();
        _mediaBrowser=new MediaBrowser(dir);
        return true;
    }
}

internal sealed class MediaBrowser : IDisposable
{
    private readonly string _dir;
    private readonly MediaCatalog _media;
    private readonly Ra2AssetLibrary _ground;
    private readonly Entry[] _entries;
    private readonly HashSet<int> _held=new();
    private readonly HashSet<string> _anim=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _inf=new(StringComparer.OrdinalIgnoreCase);
    private readonly string[] _categories={"全部","步兵","载具与体素","动画","界面","场景","音频","色盘"};
    private readonly string[] _override={"","unittem.pal","anim.pal","cameo.pal","sidebar.pal","isotem.pal","shell.pal"};
    private Entry[] _shown=Array.Empty<Entry>();
    private int _cat,_sel,_pal,_frame=-1,_count=1;
    private float _time,_zoom=1;
    private bool _pause;
    private string _query="",_info="",_color="";
    private Texture? _picture;
    private ShpFile? _shp;
    private VoxelUnitArt? _voxel;
    private TmpFile? _tile;
    private Palette? _palette;
    private SoundClip? _clip;
    private MediaMovie? _movie;
    private MediaFont? _font;
    private SoundOutput? _audio;
    private Ra2AssetLibrary? _lib;
    public MediaBrowser(string dir,string query="")
    {
        _dir=dir;
        _media=MediaCatalog.Open(dir);
        foreach(var it in new MediaRules(_media).Items)
        {
            if(it.Group=="Animations") _anim.Add(it.Image+".shp");
            if(it.Group=="InfantryTypes") _inf.Add(it.Image+".shp");
        }
        _ground=Ra2AssetLibrary.Open(dir);
        var blocks=_ground.GroundNames().Select(n=>new Entry("NEX/BC7/"+n,n,"bc7","BC7",""));
        _entries=_media.Entries.Where(e=>e.Format is "shp" or "sha" or "pcx" or "pal" or "vxl" or "hva" or "wav" or "aud"
            or "mrf" or "bik" or "fnt" or "vpl" or "tem" or "sno" or "urb" or "ubn" or "lun" or "des").Concat(blocks).OrderBy(e=>e.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        _query=query;
        Filter();
    }
    private int Group(Entry e)
    {
        if(e.Format is "wav" or "aud") return 6;
        if(e.Format is "vxl" or "hva") return 2;
        if(e.Format is "pal" or "vpl") return 7;
        if(_inf.Contains(e.Name)) return 1;
        if(e.Name is "dron.shp" or "dlph.shp" or "sqd.shp") return 2;
        if(_anim.Contains(e.Name)) return 3;
        if(e.Format is "pcx" or "bik" or "fnt" || e.Name.StartsWith("mnbttn") || e.Path.Contains("/side") || e.Path.Contains("/cameo") ||
            e.Path.Contains("/load") || e.Path.Contains("/neutral/") || e.Path.Contains("/ntrlmd/") ||
            e.Name.StartsWith("mouse") || e.Path.StartsWith("expandmd01/")) return 4;
        return 5;
    }
    private void Filter()
    {
        _shown=_entries.Where(e=>(_cat==0 || Group(e)==_cat) &&
            (e.Path.Contains(_query,StringComparison.OrdinalIgnoreCase)||e.Id.Contains(_query,StringComparison.OrdinalIgnoreCase))).ToArray();
        _sel=0;
        Open();
    }
    private void Release()
    {
        _picture?.Dispose();_picture=null;
        _voxel=null;
        _lib?.Dispose();_lib=null;
        _audio?.Dispose();_audio=null;
        _movie?.Dispose();_movie=null;_font=null;
        _clip=null;_shp=null;_tile=null;_palette=null;
        _time=0;_count=1;_frame=-1;_pause=false;_color="";_info="";
    }
    public void Dispose(){Release();_ground.Dispose();}
    private void Open()
    {
        Release();
        if(_shown.Length==0) return;
        var e=_shown[_sel];
        try
        {
            if(e.Format=="bc7")
            {
                _tile=_ground.LoadTmp(e.Name) ?? throw new FileNotFoundException(e.Name);
                _palette=_ground.LoadPalette("iso"+Path.GetExtension(e.Name)[1..]+".pal");
                _count=_tile.Images.Count;
                _info=$"NEX BC7    {_tile.Width} × {_tile.Height}    {_tile.Images.Count(t=>!t.IsEmpty)} 个有效图块";
                _pause=true;
                int first=Array.FindIndex(_tile.Images.ToArray(),t=>!t.IsEmpty);
                _time=Math.Max(0,first)/12f;
                return;
            }
            var b=_media.Read(e.Path) ?? throw new FileNotFoundException();
            if(e.Format is "wav" or "aud")
            {
                _clip=e.Format=="wav"?MediaDecoder.Wave(b):MediaDecoder.Aud(b);
                _info=$"{_clip.SampleRate} Hz    {_clip.Duration:F2} 秒    空格试听";
                return;
            }
            if(e.Format=="bik")
            {
                _movie=new MediaMovie(_dir,e,b);
                _count=_movie.Frames;
                _pause=true;
                _info=$"BIK    {_movie.Width} × {_movie.Height}    {_count} 帧    空格播放";
                return;
            }
            if(e.Format=="fnt")
            {
                _font=new MediaFont(b);
                _count=(_font.Count+127)/128;
                _pause=true;
                _info=$"FNT    {_font.Count} 个字形    左右键翻页";
                return;
            }
            if(e.Format=="vpl")
            {
                var colors=VplFile.Parse(b);
                var table=colors.ShadeTable(colors.Levels,null);
                var rgba=new byte[table.Length*4];
                for(int i=0;i<table.Length;i++)
                {
                    var (red,green,blue)=table[i];
                    rgba[4*i]=red;rgba[4*i+1]=green;rgba[4*i+2]=blue;rgba[4*i+3]=255;
                }
                _picture=Texture.FromPixels(256,colors.Levels,rgba);
                _info=$"VPL    {colors.Levels} 级明暗";
                return;
            }
            if(e.Format=="pcx")
            {
                var image=MediaDecoder.Pcx(b);
                _picture=Texture.FromPixels(image.Width,image.Height,image.Rgba);
                _info=$"{image.Width} × {image.Height}";return;
            }
            if(e.Format=="pal")
            {
                var pixels=Palette.Load(b).RgbaTable;
                for(int i=3;i<pixels.Length;i+=4) pixels[i]=255;
                _picture=Texture.FromPixels(16,16,pixels);_info="256 色";return;
            }
            var zone=e.Format is "tem" or "sno" or "urb" or "ubn" or "lun" or "des";
            _color=Group(e) switch
            {
                3=>"anim.pal",
                4 when e.Path.Contains("/cameo")=>"cameo.pal",
                4 when e.Path.Contains("/sidec02/")=>"ra2/sidec02/sidebar.pal",
                4 when e.Path.Contains("/side")=>"sidebar.pal",
                4 when e.Name.StartsWith("mnbttn")=>"mainbttn.pal",
                4 when e.Path.Contains("/load")=>"ldscrn.pal",
                4=>"shell.pal",
                _ when zone=>"iso"+e.Format+".pal",
                _=>"unittem.pal"
            };
            var same=Path.ChangeExtension(e.Path,"pal").Replace('\\','/');
            if(_media.Find(same)!=null) _color=same;
            if(_pal>0) _color=_override[_pal];
            _palette=Palette.Load(_media.Read(_color) ?? _media.Read("unittem.pal")!);
            if(e.Format is "vxl" or "hva")
            {
                _lib=Ra2AssetLibrary.Open(_dir);
                var stem=e.Path[..^4];
                _voxel=VoxelUnitArt.Load(_lib,stem+".vxl",stem+".hva",_palette,_lib.LoadVpl("voxels.vpl"),16,1.5f,_=>32f)
                    ?? throw new InvalidDataException("未找到配套 VXL");
                _count=_voxel.FrameCount;
                _info=$"{_voxel.LimbCount(0)} 个部件    {_count} 帧    16 向"+(_voxel.HasHva?"":"    静态回退");
            }
            else
            {
                _shp=ShpFile.Parse(b);_count=_shp.Frames.Count;
                _info=$"SHP    {_shp.CanvasWidth} × {_shp.CanvasHeight}    {_count} 帧";
            }
        }
        catch(Exception ex) {Release();_info="无法预览  "+ex.Message;}
    }
    public void Update(InputState input,float delta)
    {
        bool Hit(int k)
        {
            if(input.IsKeyDown(k))return _held.Add(k);
            _held.Remove(k);return false;
        }
        if(!_pause)_time+=delta;
        if(_movie!=null && _time*_movie.Rate>=_count){_pause=true;_time=0;}
        var before=_query;
        for(int k=0x30;k<=0x5a;k++)
            if((k<=0x39||k>=0x41)&&Hit(k)&&_query.Length<30)_query+=char.ToLowerInvariant((char)k);
        if(Hit(0xbe)&&_query.Length<30) _query+=".";
        if(Hit(0xbd)&&_query.Length<30) _query+="_";
        if(Hit(8)&&_query.Length>0)_query=_query[..^1];
        if(Hit(0x2e))_query="";
        if(Hit(9)) { _cat=(_cat+(input.IsKeyDown(Key.Shift)?7:1))%8; Filter(); }
        else if(_query!=before)Filter();
        int d=(Hit(Key.Down)?1:0)-(Hit(Key.Up)?1:0)+(Hit(0x22)?12:0)-(Hit(0x21)?12:0)-Math.Sign(input.WheelDelta);
        if(d!=0 && _shown.Length!=0){_sel=(_sel+d%_shown.Length+_shown.Length)%_shown.Length;Open();}
        if(Hit(0x78)){_pal=(_pal+1)%_override.Length;Open();}
        if(Hit(0xbb))_zoom=Math.Min(_zoom*1.25f,4);

        if(Hit(0xdb))_zoom=Math.Max(0.25f,_zoom/1.25f);
        if(Hit(0xdd))_zoom=Math.Min(_zoom*1.25f,4);
        if(Hit(Key.Space))
        {
            if(_movie!=null)
            {
                _audio?.Dispose();_audio=null;
                if(_pause && _movie.Sound!=null)
                {
                    _time=0;_audio=new SoundOutput();_audio.Play(_movie.Sound,0.6f);
                }
                _pause=!_pause;
            }
            else if(_clip!=null)
            {
                _audio?.Dispose();_audio=new SoundOutput();
                _audio.Play(_clip,0.65f);_time=0;
                if(!_audio.IsAvailable)_info="当前没有可用的音频输出";
            }
            else _pause=!_pause;
        }
        int step=(Hit(Key.Right)?1:0)-(Hit(Key.Left)?1:0);
        if(step!=0)
        {
            _pause=true;
            int n=_voxel==null?Math.Max(1,_count):_count*16;
            float rate=_movie?.Rate ?? 12f;
            if(_movie!=null){_audio?.Dispose();_audio=null;}
            _time=(((int)(_time*rate)%n+step+n)%n+0.01f)/rate;
        }
    }
    private void DrawVoxelPreview(SpriteRenderer renderer, VoxelUnitArt art, float x, float y, float width, float height)
    {
        int tick = (int)(_time * 12), frame = tick % art.FrameCount;
        var rotation = art.FacingRotation(tick / 2);
        var bounds = art.SolidBounds(frame, rotation * VoxelSurface.Projection(0, 0, 0, 1));
        float w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
        if (w <= 0 || h <= 0) return;
        float scale = Math.Min(Math.Min(width / w, height / h), 4) * _zoom;
        if (scale <= 0) return;
        var projection = VoxelSurface.Projection(x - (bounds.Left + bounds.Right) * scale * .5f,
            y - (bounds.Top + bounds.Bottom) * scale * .5f, 0, 4096);
        art.DrawSolid(renderer, frame, rotation * Matrix4x4.CreateScale(scale), projection, 1, 0);
    }

    private Texture? Current()
    {
        int tick=(int)(_time*(_movie?.Rate ?? 12)), frame=tick%Math.Max(1,_count);
        if(_frame==frame || (_tile==null && _shp==null && _font==null && _movie==null))return _picture;
        _frame=frame;_picture?.Dispose();_picture=null;
        if(_movie!=null)
            _picture=Texture.FromPixels(_movie.Width,_movie.Height,_movie.Read(frame));
        if(_font!=null)
        {
            var image=_font.Page(frame);
            _picture=Texture.FromPixels(image.Width,image.Height,image.Rgba);
        }
        if(_shp!=null && _count>0)
        {
            var img=MediaDecoder.Sprite(_shp,frame,_palette!);
            if(img.Width>0 && img.Height>0)_picture=Texture.FromPixels(img.Width,img.Height,img.Rgba);
        }
        if(_tile!=null && _count>0)
        {
            var t=new IsoTileSurface(320,240);
            t.DrawTile(_tile,frame,130,140,0,0,_palette!);
            _picture=Texture.FromPixels(t.Width,t.Height,t.Pixels);
        }
        return _picture;
    }
    public void Draw(SpriteRenderer r,int w,int h)
    {
        void Text(string t,float x,float y,float size,bool highlight=false)=>UiText.Draw(r,t,x,y,size,
            highlight?((byte)255,(byte)201,(byte)105):((byte)195,(byte)219,(byte)225));
        float left=Math.Min(342,w*0.34f),cx=(w+left)/2,cy=h/2f;
        r.Fill(0,0,left,h,.06f,.115f,.145f,1);
        r.Fill(0,0,w,4,.85f,.62f,.29f,1);
        Text("NEX    /    素材预览",22,21,22,true);
        Text(_categories[_cat]+"    "+(_shown.Length==0?0:_sel+1)+" / "+_shown.Length,22,61,16);
        Text(_query.Length==0?"直接键入名称或 ID":"搜索   "+_query,22,92,16,true);
        int lines=Math.Max(1,(h-187)/29);
        int start=Math.Clamp(_sel-lines/2,0,Math.Max(0,_shown.Length-lines));
        for(int i=start;i<Math.Min(_shown.Length,start+lines);i++)
        {
            var y=132+29*(i-start);
            if(i==_sel) r.Fill(10,y-3,left-20,27,.13f,.31f,.34f,1);
            Text(_shown[i].Name,22,y,16,i==_sel);
        }
        if(_shown.Length>0)
        {
            Text(_shown[_sel].Path,left+22,24,18,true);
            Text(_info,left+22,59,16);
            if(_color!="")Text(_color,left+22,87,14);
            if(_clip!=null)
            {
                int bars=Math.Max(1,(int)(w-left-70)/4);
                for(int k=0;k<bars;k++)
                {
                    int a=(int)((long)k*_clip.Samples.Length/bars),b=(int)((long)(k+1)*_clip.Samples.Length/bars);
                    int peak=0;
                    for(int j=a;j<b;j+=Math.Max(1,(b-a)/48))peak=Math.Max(peak,Math.Abs((int)_clip.Samples[j]));
                    float height=1+peak*(h*.4f/32768);
                    r.Fill(left+35+k*4,cy-height/2,2,height,.3f,.72f,.69f,1);
                }
                if(_audio!=null)r.Fill(left+35+bars*4*Math.Min(1,_time/_clip.Duration),cy-h*.22f,2,h*.44f,1,.75f,.35f,1);
            }
            try
            {
                if (_voxel != null) DrawVoxelPreview(r, _voxel, cx, cy, w-left-54, h-245f);
                var pic = _voxel == null ? Current() : null;
                if(pic!=null)
                {
                    float scale=Math.Min(Math.Min((w-left-54)/pic.Width,(h-245f)/pic.Height),pic.Width==16?20:4)*_zoom;
                    if(scale>0)r.Draw(pic,cx-pic.Width*scale/2,cy-pic.Height*scale/2,pic.Width*scale,pic.Height*scale);
                }
            }
            catch(Exception ex){Release();_info="绘制失败  "+ex.Message;}
            if(_count>1)r.Fill(left+22,h-99,(w-left-44)*((int)(_time*(_movie?.Rate ?? 12))%_count+1)/_count,3,.25f,.76f,.68f,1);
        }
        else Text("没有匹配项，按 Delete 清空关键词",left+25,80,16);
        Text("Tab 切换分类    ↑ ↓ 选择    PgUp / PgDn 翻页    Delete 清空搜索",22,h-62,15);
        Text("空格 播放 / 暂停    ← → 逐帧    [ ] 缩放    F9 色盘    Esc 返回",22,h-33,15);
    }
}
#endif

