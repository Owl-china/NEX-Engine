#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly Dictionary<(int Site,int X,int Y),LavaChunk> _lavaChunks=new();
    private void BindOverlays()
    {
        _wetPerFour=3;_impactBase=.29f;_impactScale=.022f;_depthSmall=.20f;_depthLarge=.39f;
        string path=VPath("eruption.ini");
        if(File.Exists(path))foreach(string line in File.ReadAllLines(path))
        {
            var parts=line.Split('=');
            if(parts.Length!=2)continue;
            var key=parts[0].Trim().Split('.',2);
            if(key.Length==2 && Enum.TryParse<OverlayTrigger>(key[0],true,out var trigger))
            {
                var args=parts[1].Split(',',StringSplitOptions.TrimEntries);
                if(args.Length==3 && float.TryParse(args[1],System.Globalization.CultureInfo.InvariantCulture,out var radius)
                    && float.TryParse(args[2],System.Globalization.CultureInfo.InvariantCulture,out var life)
                    && radius is >=.1f and <=10 && life is >0 and <=180)
                    _world.OverlayRules[(trigger,key[1])]=new(args[0].ToUpperInvariant(),radius,life);
                continue;
            }
            if(float.TryParse(parts[1],System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out float value)&&float.IsFinite(value))
            {
                switch(key[0])
                {
                    case "ImpactRadiusBase":_impactBase=Math.Clamp(value,.10f,.60f);continue;
                    case "ImpactRadiusScale":_impactScale=Math.Clamp(value,.005f,.045f);continue;
                    case "ImpactDepthSmall":_depthSmall=Math.Clamp(value,.10f,.48f);continue;
                    case "ImpactDepthLarge":_depthLarge=Math.Clamp(value,.10f,.48f);continue;
                }
            }
            if(!int.TryParse(parts[1],out int n))continue;
            if(key[0]=="WetImpactsPerFour"){_wetPerFour=Math.Clamp(n,0,4);continue;}
            foreach(var v in _world.Volcanoes.Values)
            {
                if(parts[0].Trim()=="FrontCount")v.FrontCount=Math.Clamp(n,1,24);
                if(parts[0].Trim()=="TilesPerFront")v.TilesPerFront=Math.Clamp(n,1,256);
            }
        }
        _world.OverlayChanged+=RegisterTile;
        _world.LavaDamage+=OnBuildingHeat;
        _world.UnitBurned+=(u,hp)=>{_burns++;_lavaDamage+=hp;};
    }
    private float LavaElevation(int site,float x,float y)
    {
        float h=GroundLevel(x,y)*15;
        if(site<0)return h;
        var v=_world.Volcanoes[site];
        float u=128+(x-v.X-y+v.Y)*30/8.125f,w=128+(x-v.X+y-v.Y)*30/8.125f;
        if(u<0||w<0||u>=255||w>=255)return h;
        int i=(int)u,j=(int)w;
        var dem=_ranges[site]!.Heights;
        float Sample(int a,int b)=>BitConverter.ToUInt16(dem,2*(a+b*256))*.8660254f/64;
        return h+float.Lerp(float.Lerp(Sample(i,j),Sample(i+1,j),u-i),
            float.Lerp(Sample(i,j+1),Sample(i+1,j+1),u-i),w-j);
    }
    // Project each actual pioneer step onto the mountain. These coordinates
    // only orient the moving crust inside the live overlay contact mask.
    private void TraceMelt(int site,System.Numerics.Vector2 from,System.Numerics.Vector2 to,
        float phase,float radius,float height,Runoff? run)
    {
        float foot=SmoothPlume((70-height)/70),aspect=.92f-.42f*foot;
        float x=(from.X-from.Y)*30,y=(from.X+from.Y)*15-LavaElevation(site,from.X,from.Y);
        float dx=(to.X-to.Y)*30-x,dy=((to.X+to.Y)*15-LavaElevation(site,to.X,to.Y)-y)/aspect;
        float len=dx*dx+dy*dy;
        if(len<.00001f)return;
        float stride=(from-to).Length(),r=radius*42.4264f,reach=r*1.56f;
        for(int j=(int)Floor((y+Min(0,dy)*aspect-reach)/128);j<=(int)Floor((y+Max(0,dy)*aspect+reach)/128);j++)
        for(int i=(int)Floor((x+Min(0,dx)-reach)/128);i<=(int)Floor((x+Max(0,dx)+reach)/128);i++)
        {
            if(!_lavaChunks.TryGetValue((site,i,j),out var chunk))continue;
            chunk.Trace(x-128*i,y-128*j,dx,dy,len,aspect,r,phase,stride,foot,run);
        }
    }
    private void RegisterTile(OverlayTile tile)
    {
        _map!.SetRuntimeOverlay(tile.X,tile.Y,tile.Name,tile);
        int site=-1;float best=31*31;
        foreach(var v in _world.Volcanoes.Values)
        {
            float d=SquareE(tile.X-v.X)+SquareE(tile.Y-v.Y);
            if(d<best){site=v.Id;best=d;}
        }
        if(tile.Name is not ("LAVA" or "BASALT" or "SCORIA"))return;
        var seen=new HashSet<LavaChunk>();
        float Elevation(float x,float y)=>LavaElevation(site,x,y);
        for(int q=0;q<64;q++)
        {
            float x=tile.X+((q&7)+.5f)/8,y=tile.Y+((q>>3)+.5f)/8;
            float elevation=Elevation(x,y);
            float px=(x-y)*30,py=(x+y)*15-elevation;
            float slope=SmoothPlume((elevation-GroundLevel(x,y)*15-3)/62);
            float dy=1.875f+(Elevation(x-.03125f,y-.03125f)-Elevation(x+.03125f,y+.03125f));
            float ry=Math.Clamp(Abs(dy)*1.9f+1.25f,4.6f,22f);
            for(int j=(int)Floor((py-ry-7)/128);j<=(int)Floor((py+ry+7)/128);j++)
            for(int i=(int)Floor((px-18)/128);i<=(int)Floor((px+18)/128);i++)
            {
                var key=(site,i,j);
                if(!_lavaChunks.TryGetValue(key,out var ch))_lavaChunks[key]=ch=new LavaChunk(i,j,site);
                ch.Dirty=true;
                if(seen.Add(ch)&&!ch.Tiles.Add(tile))continue;
                if(ch.Known.Add((tile,q)))ch.Points.Add(new(tile,q,px-i*128,py-j*128,ry,slope));
            }
        }
    }
    private void DrawGroundOverlays(int site=-1)
    {
        if(_lavaChunks.Count==0)return;
        var (x,y)=TileToScreen(0,0);
        foreach(var pair in _lavaChunks)
        {
            if(pair.Key.Site!=site)continue;
            var c=pair.Value;float z=Zoom,w=128*z;
            float l=x+(c.X*128+30)*z,t=y+(c.Y*128+15)*z;
            if(l+w<0||t+w<0||l>=Width||t>=Height)continue;
            c.Render(this,l,t,w);
        }
    }
    private void DrawMeltLight(float night)
    {
        var (x,y)=TileToScreen(0,0);
        foreach(var c in _lavaChunks.Values)
        {
            if(!c.Luminous || c.Dirty)continue;
            float left=x+(c.X*128+30)*Zoom,top=y+(c.Y*128+15)*Zoom,w=128*Zoom;
            if(left+w<0 || top+w<0 || left>=Width || top>=Height)continue;
            c.Glow(this,left,top,w,night);
        }
    }
    // Build an isometric relief once at impact, in the same coordinate system as
    // RegisterTile. Gameplay, heat and the contact footprint remain Overlay data.
    private void Excavate(float x,float y,float size,float depth,float speed,int seed,bool wet)
    {
        float cx=(x-y)*30,cy=(x+y)*15-LavaElevation(BrightVent,x,y);
        float scale=size*42.4264f;
        LavaChunk.Carve(this,cx,cy,scale,depth,speed,seed,wet);
    }
    private sealed partial class LavaChunk
    {
        private readonly record struct Relief(byte Rock,byte Cover,byte PoolDepth,byte Ember,byte Grain);
        private Relief[]?[]? _basin;

        internal static void Carve(Ra2Game g,float cx,float cy,float size,float depth,float speed,int seed,bool wet)
        {
            float radius=size*1.23f,lip=.058f+.18f*depth+.043f*speed;
            float sx=1+.19f*(HashE(seed+49)-.5f),skew=.27f*(HashE(seed+71)-.5f);
            int bound=(int)Ceiling(radius*1.65f);
            // Each cross section runs from the far wall to the viewer. A raised
            // foreground berm overwrites the hidden part of the lower melt plane.
            for(int u=(int)cx-bound;u<=(int)cx+bound;u++)
            {
                int last=int.MinValue;
                float prev=0;
                for(int j=-bound;j<=bound;j++)
                {
                    float dy=j/radius,dx=(u-cx)/radius*sx+dy*skew;
                    float r=Sqrt(dx*dx+dy*dy);
                    if(r>1.48f)continue;
                    int a=u+seed*119,b=j+seed*37;
                    float grit=Grain[(a&255)+(b&255)*256],fine=Noise(a,b,1);
                    float n=Noise(a,b,3),blocks=Noise(a,b,2);
                    r+=.19f*n+.10f*blocks+.034f*fine;
                    float ramp=SmoothPlume((r-.48f)/.46f);
                    float apron=1-SmoothPlume((r-.92f)/.51f);
                    float rough=.08f*blocks+.05f*fine+.024f*grit;
                    float z=(-depth*(1-ramp)+lip*apron*ramp+rough)*apron;
                    float plane=wet?-.31f*depth+.017f*n:-1;
                    int v=(int)Round(cy+j*.5f-radius*.8660254f*Max(z,plane));
                    float face=(z-prev)*radius;prev=z;
                    int first=last==int.MinValue?v:last+1;last=v;
                    float alpha=SmoothPlume((1.42f-r+.12f*grit)/.40f);
                    if(alpha<.01f)continue;
                    float exposure=Math.Clamp(.49f-.32f*dx+.28f*face+.26f*blocks+.32f*fine+.24f*grit,0,1);
                    float cliff=SmoothPlume((r-.6f)/.35f);
                    float rock=22+exposure*(26+72*cliff)+22*grit+28*blocks+14*n;
                    if(!wet)rock+=17*cliff-11*(1-ramp)+13*fine;
                    float hot=Math.Clamp((plane-z)*7.5f,0,1);
                    float bounce=wet?1-SmoothPlume((r-.64f)/.31f):0;
                    var s=new Relief((byte)Math.Clamp(rock,10,168),(byte)(255*alpha),
                        (byte)(255*hot),(byte)(255*bounce),(byte)Math.Clamp(128+122*n+109*blocks+74*fine+46*grit,0,255));
                    for(int h=Math.Min(first,v);h<=v;h++)
                    {
                        var key=(BrightVent,u>>7,h>>7);
                        if(!g._lavaChunks.TryGetValue(key,out var c))
                            g._lavaChunks[key]=c=new LavaChunk(key.Item2,key.Item3,BrightVent);
                        c._basin??=new Relief[128][];
                        var row=c._basin[h&127]??=new Relief[128];
                        ref var old=ref row[u&127];
                        if(old.Cover<=s.Cover)old=s;
                        c.Dirty=true;
                    }
                }
            }
        }
        private static uint BasinColor(in Relief s,int u,int v,float t,float remaining,out float power)
        {
            float hot=SmoothPlume(remaining/1.9f);
            float melt=hot*s.PoolDepth/255;
            float bounce=hot*s.Ember/255;
            float r=s.Rock*1.06f+103*bounce,g=s.Rock*.96f+20*bounce,b=s.Rock*.91f;
            power=.17f*bounce;
            if(melt>0)
            {
                // Slow folds drift across the horizontal part, never up the rim.
                var skin=Channel.Skin;
                int p=((u*3&255)+((v*6-(int)(t*13))&2047)*256)*4;
                int k=(((u*6+skin[p+3]/25)&255)+((v*11-(int)(t*21))&2047)*256)*4;
                float fold=(skin[p]*.60f+skin[k]*.26f+s.Grain*.14f)/255f;
                float glow=SmoothPlume((fold-.28f)*2.35f);
                float heat=hot*(.22f+.39f*glow+.18f*melt+.48f*skin[p+1]/255f+.18f*skin[k+1]/255f);
                uint color=Channel.Palette[(int)Math.Clamp(255*heat,0,244)];
                float blend=SmoothPlume(melt*2.1f)*hot;
                r=float.Lerp(r,color&255,blend);
                g=float.Lerp(g,(color>>8)&255,blend);
                b=float.Lerp(b,(color>>16)&255,blend);
                power=Max(power,blend*Min(1,heat*1.4f));
            }
            float opacity=s.Cover*(.78f+.22f*hot);
            return (uint)((int)Min(255,r)|((int)g<<8)|((int)b<<16)|((int)opacity<<24));
        }
    }

    private sealed partial class LavaChunk(int x,int y,int site):IDisposable
    {
        internal readonly int X=x,Y=y;
        internal readonly record struct Sample(OverlayTile Tile,int Index,float X,float Y,float R,float Slope);
        internal readonly List<Sample> Points=new();
        internal readonly HashSet<(OverlayTile,int)> Known=new();
        internal readonly HashSet<OverlayTile> Tiles=new();
        internal bool Dirty=true;
        private Texture? _texture,_light,_poolLight;
        private static readonly byte[] Emission=new byte[128*128*4];
        private readonly float[] _spill=new float[64];
        private static readonly byte[] PoolEmission=new byte[128*128*4];
        internal bool Luminous=>_light!=null||_poolLight!=null;
        internal void Glow(Ra2Game g,float x,float y,float w,float night)
        {
            // Preserve highlights inside the basin even under the blast shadow.
            // A separate mask prevents the daylight compensation reaching a nearby stream.
            if(_poolLight!=null)g.Renderer.Draw(_poolLight,x,y,w,w,.42f+.58f*night);
            if(night<.02f)return;
            if(_light!=null)g.Renderer.Draw(_light,x,y,w,w,night);
            float step=w/8;
            for(int i=0;i<_spill.Length;i++)
            {
                float power=_spill[i]/256;
                if(power<.012f)continue;
                g.Renderer.FillGlow(x+((i&7)+.5f)*step,y+((i>>3)+.5f)*step,
                    step*2.06f,step*1.67f,1,.215f,.012f,.064f*power*night,12);
            }
        }
        private struct StreamPoint { public float Strength,Side,Phase,Foot,Light,Closest; public Runoff? Route; public bool Guided; }
        private StreamPoint[]? _stream;
        internal void ReleaseStream()
        {
            if(_stream==null)return;
            _stream=null;Dirty=true;
        }
        internal void Trace(float x,float y,float dx,float dy,float len,float aspect,float radius,
            float phase,float stride,float foot,Runoff? run)
        {
            float reach=radius*1.56f;
            int left=Math.Max(0,(int)(x+Min(0,dx)-reach)),right=Math.Min(127,(int)(x+Max(0,dx)+reach));
            int top=Math.Max(0,(int)(y+(Min(0,dy)-reach)*aspect)),bottom=Math.Min(127,(int)(y+(Max(0,dy)+reach)*aspect));
            if(left>right || top>bottom)return;
            _stream??=new StreamPoint[128*128];
            for(int j=top;j<=bottom;j++)
            for(int i=left;i<=right;i++)
            {
                float a=i-x,b=(j-y)/aspect;
                float s=Math.Clamp((a*dx+b*dy)/len,0,1);
                float ox=a-s*dx,oy=b-s*dy;
                float d2=(ox*ox+oy*oy)/(radius*radius);
                if(d2>2.4f)continue;
                ref var sample=ref _stream[j*128+i];
                // Blend the projected tangent and distance across neighboring steps,
                // so changes of slope and paired pioneers cannot cut the crust into bands.
                float wt=stride*Exp(-d2*8.5f);
                if(2.41f-d2>sample.Closest)
                {
                    sample.Route=run;
                    sample.Guided=run?.Field.Guided==true;
                    sample.Closest=2.41f-d2;
                }
                sample.Strength+=wt;
                float blend=wt/sample.Strength;
                float side=(ox*dy-oy*dx)/(radius*Sqrt(len));
                sample.Side=float.Lerp(sample.Side,side,blend);
                sample.Phase=float.Lerp(sample.Phase,phase-stride*(1-s)/3.6f,blend);
                sample.Foot=float.Lerp(sample.Foot,foot,blend);
                sample.Light=float.Lerp(sample.Light,Math.Clamp(-oy*.035f,-.12f,.12f),blend);
            }
        }
        // Periodic value noise keeps bank relief continuous across chunk borders.
        private static readonly float[] Grain=BuildGrain();
        private static float[] BuildGrain()
        {
            var random=new Random(19515);
            var data=new float[256*256];
            for(int i=0;i<data.Length;i++)data[i]=random.NextSingle()-.5f;
            return data;
        }
        private static float Noise(int x,int y,int shift)
        {
            int m=(1<<shift)-1;
            float u=SmoothPlume((x&m)/(float)(m+1)),v=SmoothPlume((y&m)/(float)(m+1));
            int a=(x>>shift)&255,b=(a+1)&255,c=((y>>shift)&255)*256,d=(c+256)&65535;
            return float.Lerp(float.Lerp(Grain[c+a],Grain[c+b],u),float.Lerp(Grain[d+a],Grain[d+b],u),v);
        }
        private float _last=-100;
        private readonly byte[] _rgba=new byte[128*128*4];
        private static readonly float[] Levels=new float[128*128],Heat=new float[128*128],
            Slope=new float[128*128],Ash=new float[128*128],Rim=new float[128*128],Mass=new float[128*128],Run=new float[128*128],Cross=new float[128*128];
        private static readonly bool[] Pool=new bool[128*128];
        internal void Render(Ra2Game g,float x,float y,float w)
        {
            float t=g._world.SurfaceClock;
            if(Dirty||t-_last>=.041f && Tiles.Any(a=>a.Name=="LAVA"))
            {
                Dirty=false;_last=t;
                Array.Clear(Pool);Array.Clear(Slope);Array.Clear(Ash);Array.Clear(Rim);Array.Clear(Levels);Array.Clear(Heat);Array.Clear(Mass);Array.Clear(Cross);Array.Clear(Run);
                foreach(var s in Points)
                {
                    float depth=s.Tile.Depth[s.Index]/255f;
                    if(depth==0)continue;
                    float heat=Max(0,s.Tile.Until[s.Index]-t);
                    // Only the visual edge feathers onto adjoining terrain. Thermal
                    // contacts, foundation masks and the tile budget stay unchanged.
                    float rx=10+7*depth,ry=s.R+3+3.5f*depth;
                    for(int j=Math.Max(0,(int)(s.Y-ry));j<=Math.Min(127,s.Y+ry);j++)
                    {
                        float h=1-SquareE((j-s.Y)/ry);
                        for(int i=Math.Max(0,(int)(s.X-rx));i<=Math.Min(127,s.X+rx);i++)
                        {
                            int idx=j*128+i;
                            float feather=h-SquareE((i-s.X)/rx);
                            Rim[idx]=Max(Rim[idx],feather);
                            if(s.Tile.Name=="SCORIA")Ash[idx]=Max(Ash[idx],feather);
                        }
                    }
                    for(int j=Math.Max(0,(int)(s.Y-s.R));j<=Math.Min(127,s.Y+s.R);j++)
                    {
                        float side=1-SquareE((j-s.Y)/s.R);
                        for(int i=Math.Max(0,(int)s.X-6);i<=Math.Min(127,s.X+6);i++)
                        {
                            float level=(side-SquareE((i-s.X)/6.1f))*depth;
                            int idx=j*128+i;
                            if(level<=0)continue;
                            float wt=level*level;
                            Levels[idx]+=depth*wt;Mass[idx]+=wt;Slope[idx]+=s.Slope*wt;
                            Cross[idx]+=s.Tile.Cross[s.Index]*wt;
                            Run[idx]+=s.Tile.Time[s.Index]*wt;
                            if(heat>Heat[idx]){Heat[idx]=heat;Pool[idx]=s.Tile.Pool[s.Index];}
                        }
                    }
                }
                var dst=MemoryMarshal.Cast<byte,uint>(_rgba.AsSpan());
                var radiance=MemoryMarshal.Cast<byte,uint>(Emission.AsSpan());
                radiance.Clear();Array.Clear(_spill);
                bool glowing=false,hotPool=false;
                var pitLight=MemoryMarshal.Cast<byte,uint>(PoolEmission.AsSpan());
                int ox=0,oy=0;
                bool flowing=site>=0 && g._eventSite==site;
                Dictionary<(int,int),uint[]>? slopes=null;
                if(site>=12)
                {
                    var source=g._world.Volcanoes[site];
                    g._coldSlopes.TryGetValue(site,out slopes);
                    ox=(source.X-source.Y)*30;
                    oy=(source.X+source.Y)*15-(int)(15*g.GroundLevel(source.X,source.Y));
                }

                int zone=site<0?1:RangeZone(site);
                float elapsed=flowing?g._age-FlowStart:t;
                float slow=Math.Clamp((elapsed-8.1f)/6.3f,0,1);
                float drift=Min(8.1f,elapsed)+6.3f*(slow-slow*slow*.5f);
                for(int i=0;i<dst.Length;i++)
                {
                    float m=Mass[i];
                    int u=(i&127)+X*128,v=(i>>7)+Y*128;
                    if(_basin!=null && _basin[i>>7] is {} row && row[i&127].Cover>0 &&
                        (m<=0 || Pool[i] && row[i&127].Ember>0 || Heat[i]<=0 && (_stream==null||_stream[i].Strength<=0)))
                    {
                        dst[i]=BasinColor(row[i&127],u,v,t,Heat[i],out float flux);
                        if(flux>.005f)
                        {
                            if(!hotPool){pitLight.Clear();hotPool=true;}
                            _spill[(i&127)/16+(i>>11)*8]+=flux;
                            uint rgb=dst[i]&0xffffffu;
                            pitLight[i]=(rgb-((rgb&0xfcfcfcu)>>2))|((uint)(flux*250)<<24);
                        }
                        continue;
                    }
                    if(m<=0&&Rim[i]<=0){dst[i]=0;continue;}

                    float noise=Noise(u,v,4),grit=Noise(u,v,2),grain=Grain[(u&255)+256*(v&255)];
                    float broad=Noise(u,v,5),chips=Noise(u,v,3);
                    float mix=SmoothPlume(Rim[i]+.49f*noise+.26f*chips+.22f*grit+.09f*grain-.13f);
                    float ash=(zone==2?96:zone==0?84:63)+39*grit+32*grain+19*noise;
                    int ar=(int)Math.Clamp(ash+(zone==0?32:zone==2?3:10),0,255);
                    int ag=(int)Math.Clamp(ash+(zone==0?9:0),0,255);
                    int ab=(int)Math.Clamp(ash+(zone==2?1:zone==0?-10:-6),0,255);
                    // Let grass, sand, snow and the mountain's own moving light show
                    // through the soot. A shallow deposit stains rather than paving.
                    float opacity=mix*(.16f+.06f*broad+.06f*grit);
                    if(m<=0){dst[i]=(uint)(ar|ag<<8|ab<<16|(int)(opacity*255)<<24);continue;}
                    float d=Levels[i]/m,eta=Run[i]/m;
                    float edge=Math.Clamp(Sqrt(Max(0,1-d))*1.03f+.3f*grit+.2f*grain+.18f*noise,0,1.42f);
                    float floor=SmoothPlume((eta-1.92f)*.84f);
                    float heat=Heat[i],chill=heat<=0?1:SmoothPlume((5.75f-heat)/6.3f);
                    if(Pool[i])chill=1-SmoothPlume(heat/2.55f);
                    if(Pool[i] && heat>0 && d<.41f && heat<=1.6f)
                    {
                        chill=1-SmoothPlume(heat/1.6f);
                        edge*=.55f;
                    }
                    float freeze=1-SmoothPlume((heat-.13f)/(Pool[i]?1.15f:2.35f));
                    if(freeze>=1)eta=v*.006f;
                    var q=new Channel.Pixel{Arrival=eta,Edge=edge,
                        U=64+Cross[i]/m*(1.45f-.64f*floor)+grit*4.1f+grain*2.2f,
                        V=eta*102+5*grit+grain*2, Relief=Math.Clamp(.41f+grit*.79f+grain*.54f,0,1),
                        Base=.09f+.57f*SmoothPlume((edge-.24f)/.84f)+.18f*floor-.08f*noise+.12f*grain,
                        Opacity=SmoothPlume((1.24f-edge)*7)*SmoothPlume(m*29)};
                    // Keep the final bed in fixed map coordinates. Crossfade the
                    // finished colors so the animated UVs never slide on the last frame.
                    bool tracked=site==BrightVent && flowing && !Pool[i];
                    float transport=drift;
                    bool onSlope=false;
                    if(flowing && freeze<1 && !Pool[i])
                    {
                        foreach(var channel in g._channels)
                        {
                            if(!channel.SamplePixel(u-ox,v-oy,out var point))continue;
                            if(onSlope && q.Edge<=point.Edge)continue;
                            q=point;eta=q.Arrival;onSlope=true;
                            if(tracked)transport=channel.Transport;
                            q.Opacity*=SmoothPlume(m*39);
                            chill=SmoothPlume((elapsed-8.1f)/6.3f);
                        }
                    }
                    if(!onSlope && freeze<1 && !Pool[i] && _stream!=null && _stream[i].Strength>0)
                    {
                        ref readonly var p=ref _stream[i];
                        float a32=Noise(u,v,5),c8=Noise(u,v,3),g2=Noise(u,v,1);
                        float side=p.Side+.26f*a32+.16f*noise;
                        float rim=Max(Abs(side),.82f*Sqrt(Max(0,1-d)))+.29f*noise+.2f*c8+.17f*grit+.11f*g2+.11f*grain;
                        eta=p.Phase;
                        q.Arrival=eta;
                        q.U=64+side*(19+6*p.Foot)+4.1f*a32+2.2f*c8+.95f*g2;
                        q.V=eta*102+5*noise+2*c8+.54f*g2+.25f*grain;
                        q.Edge=rim;
                        q.Relief=Math.Clamp(.40f+.33f*a32+.32f*noise+.35f*c8+.32f*grit+.38f*g2+.44f*grain+p.Light,0,1);
                        q.Base=.09f+.57f*SmoothPlume((rim-.24f)/.84f)+.185f*p.Foot-.08f*a32+.1f*grit+.11f*g2+.06f*grain;
                        q.Opacity=SmoothPlume((1.24f-rim)*7)*SmoothPlume(m*39);
                        if(tracked && p.Route!=null)transport=p.Route.Transport;
                        if(p.Guided && p.Route is {} route && route.SampleGround(u-ox,v-oy,out var original)
                            && original.Edge<1.1f && Abs(original.Arrival-p.Phase)<2.7f)
                        {
                            q=original;
                            // Keep V2 folds and cracks in the actual section's local
                            // travel coordinates, even when a branch is shortened.
                            if(tracked)q.V+=102*(p.Phase-original.Arrival);
                            q.Opacity*=SmoothPlume(m*39);
                        }
                        chill=SmoothPlume((elapsed-8.1f)/6.3f);
                    }
                    if(tracked)chill=1-SmoothPlume(heat/3.7f);
                    if(Ash[i]>0)
                    {
                        float roughEdge=.24f*Sin(u*.155f+v*.19f)+.18f*Cos(u*.076f-v*.16f);
                        chill=Max(chill,SmoothPlume((Ash[i]-.36f+noise*.48f+grit*.35f+roughEdge)*3));
                        q.Edge*=1-.43f*Ash[i];
                    }
                    uint lava=freeze>=1?0:Channel.Shade(q,Max(.05f,elapsed-eta),chill,transport,zone,tracked?d:-1);
                    if(freeze>0)
                    {
                        // V2 relief on the banks and the exact authored basalt on the
                        // upper slopes. No moving coordinates are needed after cooling.
                        float slope=Slope[i]/m;
                        float fine=Noise(u,v,1);
                        float erosion=.34f*noise+.20f*chips+.17f*grit+.11f*fine+.07f*grain;
                        float rim=Sqrt(Max(0,(1-d)/.79f))+erosion;
                        var rock=new Channel.Pixel{
                            V=.61f*v+.29f*u+5*noise+2*chips+.54f*fine+.25f*grain,
                            Edge=rim,
                            Relief=Math.Clamp(.4f+.33f*broad+.32f*noise+.35f*chips+.32f*grit+.38f*fine+.36f*grain,0,1),
                            Opacity=SmoothPlume((1.24f-rim)*7)};
                        uint bed=Channel.Solid(rock,zone);
                        int bx=u-ox,by=v-oy;
                        if(slopes!=null && slopes.TryGetValue((bx>>6,by>>6),out var block))
                        {
                            uint original=block[(bx&63)+(by&63)*64];
                            if(original>>24!=0)bed=original;
                        }
                        // Coarse lobes break the silhouette, then fine particles fade
                        // into the original terrain instead of making a uniform border.
                        float thickness=SmoothPlume((d-.18f-.41f*erosion+.17f*broad)*1.46f);
                        float body=(.21f+.57f*thickness+.09f*noise+.08f*chips)*(1-.34f*slope);
                        float coverage=SmoothPlume(m*6)*SmoothPlume((1.31f-rim)*1.8f);
                        float alpha=Math.Clamp(body*coverage*(1-.21f*Ash[i]),0,1);
                        bed=(bed&0xffffffu)|((uint)Round((bed>>24)*alpha)<<24);
                        lava=freeze>=1?bed:MixRgba(lava,bed,freeze);
                    }
                    if(freeze<1)
                    {
                        float r= lava&255,greenHot=(lava>>8)&255,b=(lava>>16)&255;
                        float power=SmoothPlume((r-b-38)/152)*(1-freeze)*(lava>>24)/255f;
                        if(power>.005f)
                        {
                            glowing=true;
                            _spill[(i&127)/16+(i>>11)*8]+=power;
                            radiance[i]=(uint)((int)(r*.555f)|((int)Min(145,greenHot*.46f+6)<<8)|
                                ((int)(b*.34f+2)<<16)|((int)(255*power)<<24));
                        }
                    }
                    if(lava>>24==255){dst[i]=lava;continue;}
                    float a=(lava>>24)/255f,under=(1-a)*opacity,total=a+under;
                    if(total<.004f){dst[i]=0;continue;}
                    int red=(int)(((lava&255)*a+ar*under)/total);
                    int green=(int)((((lava>>8)&255)*a+ag*under)/total);
                    int blue=(int)((((lava>>16)&255)*a+ab*under)/total);
                    dst[i]=(uint)(red|green<<8|blue<<16|(int)(total*255)<<24);
                }
                if(hotPool)
                {
                    if(_poolLight==null)_poolLight=Texture.FromGround(128,128,PoolEmission);
                    else _poolLight.RefreshSurface(PoolEmission);
                }
                else if(_poolLight!=null){_poolLight.Dispose();_poolLight=null;}
                if(glowing)
                {
                    if(_light==null)_light=Texture.FromGround(128,128,Emission);
                    else _light.RefreshSurface(Emission);
                }
                else if(_light!=null){_light.Dispose();_light=null;}
                if(_texture==null)_texture=Texture.FromGround(128,128,_rgba);
                else _texture.RefreshSurface(_rgba);
            }
            if(_texture!=null)g.Renderer.Draw(_texture,x,y,w,w,1);
        }
        private static uint MixRgba(uint a,uint b,float f)
        {
            uint result=0;
            for(int shift=0;shift<32;shift+=8)
                result|=(uint)Round(float.Lerp((a>>shift)&255,(b>>shift)&255,f))<<shift;
            return result;
        }
        public void Dispose(){_texture?.Dispose();_light?.Dispose();_poolLight?.Dispose();}
    }
}
#endif
