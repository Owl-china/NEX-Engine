#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using System.Globalization;
using static System.MathF;
using Pt=System.Numerics.Vector2;
using Spot=Nex.App.LunarArt.Form;
namespace Nex.App;

internal sealed record LunarDaylight(bool Enabled=true,bool AutoStart=true,float Seconds=150,float Start=.207f,
    float Dawn=.125f,float Dusk=.725f,float Eclipse=10,float Transit=9,float Strength=.92f)
{
    internal LunarDaylight Apply(IniSection? s)
    {
        if(s==null)return this;
        float Read(string name,float fallback,float min,float max)=>
            float.TryParse(s.ReadString(name),NumberStyles.Float,CultureInfo.InvariantCulture,out float v)&&float.IsFinite(v)
                ?Math.Clamp(v,min,max):fallback;
        return new(s.ReadBool("Enabled",Enabled),s.ReadBool("AutoStart",AutoStart),
            Read("CycleSeconds",Seconds,20,7200),Read("StartPhase",Start,0,1),
            Read("Sunrise",Dawn,.08f,.35f),Read("Sunset",Dusk,.55f,.92f),
            Read("EclipseSeconds",Eclipse,0,90),Read("TransitSeconds",Transit,0,90),Read("EclipseStrength",Strength,0,1));
    }
    internal static float Refresh(GraphicsQuality quality)=>quality.Level switch{
        QualityLevel.VeryLow=>0,QualityLevel.Low=>.28f,QualityLevel.Medium=>.18f,QualityLevel.High=>.12f,_=>.08f};
    internal float Advance(float start,float dt)=>(start+dt/Seconds)%1;
}
// 阴影纹理固定在地图坐标，平移或缩放只改变投影，不重新烘焙原有的月壤细节。
internal sealed class LunarShade : IDisposable
{
    internal const int Step=2, Half=990, Side=Half*2, Rows=Half;
    internal readonly byte[] Pixels=new byte[Side*Rows*4];
    internal readonly float[] Ridge=new float[Side];
    internal Texture? Map;
    private readonly byte[] blur=new byte[Side*Rows];
    internal void Filter()
    {
        // 柔化投影边界，避免远离物体时出现阶梯状的尖角。
        System.Threading.Tasks.Parallel.For(1,Rows-1,y=>{
            int end=(y+1)*Side-1;
            for(int i=y*Side+1;i<end;i++){
                int k=i*4+3;
                blur[i]=(byte)((Pixels[k-4]+2*Pixels[k]+Pixels[k+4]+2)>>2);
            }
        });
        System.Threading.Tasks.Parallel.For(2,Rows-2,y=>{
            int end=(y+1)*Side-1;
            for(int i=y*Side+1;i<end;i++)
                Pixels[i*4+3]=(byte)((blur[i-Side]+2*blur[i]+blur[i+Side]+2)>>2);
        });
    }
    internal void Upload()
    {
        if(Map==null)Map=Texture.FromGround(Side,Rows,Pixels);
        else Map.RefreshSurface(Pixels);
    }
    internal void Cast(Vector3 a,Vector3 b,Vector3 c,Pt at,float scale,Pt ray)
    {
        Pt Flat(Vector3 p)=>new Pt(Half,Half*.5f)+(at+scale*(new Pt(p.X,p.Y*.5f)+p.Z*ray))/Step;
        Pt v=Flat(a),e=Flat(b)-v,f=Flat(c)-v;
        float det=e.X*f.Y-e.Y*f.X;
        if(Abs(det)<.005f)return;
        int x0=Math.Max(0,(int)Floor(v.X+Min(0,Min(e.X,f.X)))),x1=Math.Min(Side-1,(int)Ceiling(v.X+Max(0,Max(e.X,f.X))));
        int y0=Math.Max(0,(int)Floor(v.Y+Min(0,Min(e.Y,f.Y)))),y1=Math.Min(Rows-1,(int)Ceiling(v.Y+Max(0,Max(e.Y,f.Y))));
        for(int y=y0;y<=y1;y++)
        for(int x=x0;x<=x1;x++){
            float dx=x+.5f-v.X,dy=y+.5f-v.Y,u=(dx*f.Y-dy*f.X)/det,t=(dy*e.X-dx*e.Y)/det;
            if(u<0||t<0||u+t>1)continue;
            int k=(y*Side+x)*4;
            Pixels[k]=4;Pixels[k+1]=7;Pixels[k+2]=16;Pixels[k+3]=Math.Max((byte)181,Pixels[k+3]);
        }
    }
    public void Dispose(){Map?.Dispose();Map=null;}
}
internal sealed partial class LunarSoil
{
    internal bool TraceSun(LunarShade map,float lean,float pitch,int revision)
    {
        var access=Detail.Access;
        if(!access.TryRead(revision))return false;
        try { return ScanSun(map,lean,pitch,revision); }
        finally { access.EndRead(); }
    }
    private bool ScanSun(LunarShade map,float lean,float pitch,int revision)
    {
        // Cast the moving shadow from the relief used in the three fixed views.
        var z=cliffZ??this.z;
        const int side=LunarShade.Side,step=LunarShade.Step;
        var horizon=map.Ridge;
        var data=map.Pixels;
        Array.Clear(data);Array.Fill(horizon,-1000f);
        int sign=lean>=0?1:-1;
        float norm=1/Sqrt(1+lean*lean+pitch*pitch);
        for(int row=-side/2;row<side/2;row++)
        {
            if(revision!=Detail.Access.Revision)return false;
            int y=oy+row*step;
            if(y<2||y>=h-step)continue;
            for(int i=sign==1?side-1:0;(uint)i<side;i-=sign)
            {
                int x=ox+(i-side/2)*step;
                if(x<2||x>=w-2)continue;
                int k=y*w+x;
                float p=i+lean;
                int j=(int)Floor(p);
                float intercept=(uint)j>=side-1?-1000:float.Lerp(horizon[j],horizon[j+1],p-j)-step*pitch;
                float level=z[k];
                horizon[i]=Max(intercept,level);
                float dx=(z[k+2]-z[k-2])*.25f,dy=(z[k+2*w]-z[k-2*w])*.25f;
                float light=Sat((pitch-lean*dx+dy)*norm/Sqrt(1+dx*dx+dy*dy));
                float darkness=Sat((intercept-level-.4f)*.48f);
                byte alpha=(byte)(179*darkness+(1-darkness)*Max(0,1-light*1.85f)*92);
                float screen=.5f*(row+side/2)-level*.76f/step;
                int first=(int)Floor(screen);
                int last=(int)Floor(.5f*(row+side/2+1)-z[k+step*w]*.76f/step);
                for(int py=first;py<=last;py++){
                    if((uint)py>=LunarShade.Rows)continue;
                    int at=4*(py*side+i);
                    data[at]=6;data[at+1]=11;data[at+2]=22;data[at+3]=alpha;
                }
            }
        }
        return true;
    }
}
public sealed partial class Ra2Game
{
    private readonly LunarShade _sunShade=new();
    private readonly Dictionary<Spot,LunarArt> _casters=new();
    private float _sunLean,_sunPitch,_sunWave,_sunAz,_lastTrace=-1,_eclipseAge=99,_shipAge=99;
    private int _sunScene;
    private bool _dynamicSun,_solarTour;
    private Texture? _twilightMap;
    private const int Tw=240,Th=126;
    private readonly byte[] _twilight=new byte[Tw*Th*4];
    private LunarDaylight _solarRules=new();
    private GraphicsQuality _solarQuality=GraphicsQuality.Active;
    private float EclipseAmount=>_solarRules.Eclipse>0?SmoothLight((.5f-Abs(_eclipseAge/_solarRules.Eclipse-.5f))/.35f):0;
    private bool InTransit=>_shipAge>=0&&_shipAge<_solarRules.Transit;
    private static float SmoothLight(float v){v=Math.Clamp(v,0,1);return v*v*(3-2*v);}
    private void BeginMoonDay()
    {
        _solarQuality=GraphicsQuality.Active;
        _solarRules=new();_moonOps=new();
        var streaming=new LunarStreaming();
        foreach(string file in new[]{"rulesmd.ini","rulesmd.beta.ini"})
        {
            var path=FindLocalRules(file);
            if(path==null)continue;
            var table=IniFile.ParseText(System.IO.File.ReadAllText(path));
            _solarRules=_solarRules.Apply(table.GetSection("LunarDaylight"));
            _moonOps=_moonOps.Apply(table.GetSection("LunarOperations"));
            streaming=streaming.Apply(table.GetSection("LunarStreaming"));
        }
        _lunarDetail?.Configure(streaming,_solarQuality,LunarViews);
        string? flag=Environment.GetEnvironmentVariable("NEX_LUNAR_SUN");
        _solarTour=_shotPath!=null && flag=="tour";
        _dynamicSun=_solarRules.Enabled && (_shotPath==null||_solarTour) && !_expDemo;
        _cycle=_dynamicSun && (_solarRules.AutoStart||_solarTour);
        _cycleTime=_solarTour?.025f:_solarRules.Start;
        if(_solarRules.Enabled&&_shotPath!=null && float.TryParse(flag,System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,out float phase)&&float.IsFinite(phase))
        {
            _cycleTime=Math.Clamp(phase,0,1);_dynamicSun=true;_cycle=false;
        }
        _sunScene=0;_lastTrace=-1;_eclipseAge=_shipAge=99;
        if(_dynamicSun)MoonClock(0);
    }
    private void MoonClock(float dt)
    {
        _eclipseAge+=dt;_shipAge+=dt;
        if(_solarTour){
            _cycleTime=Min(.92f,.025f+_expTime/25);
            _shipAge=(_expTime-6.1f)*2.6f;
            _eclipseAge=(_expTime-9.6f)*3.4f;
            int scene=_expTime<4.65f?7:_expTime<13?9:_expTime<16?2:_expTime<19.55f?7:12;
            if(scene!=_sunScene){_sunScene=scene;FocusLunar(scene);}
        }
        else if(_cycle)_cycleTime=_solarRules.Advance(_cycleTime,dt);
        if(!_dynamicSun)return;
        _lunarLight=2;
        float t=Math.Clamp((_cycleTime-_solarRules.Dawn)/(_solarRules.Dusk-_solarRules.Dawn),0,1);
        _sunAz=-Cos(PI*t);
        _sunLean=1.94f*_sunAz;
        _sunPitch=.49f+2.94f*Pow(Max(0,Sin(PI*t)),1.6f);
        _sunWave=Min(_cycleTime-_solarRules.Dawn,_solarRules.Dusk-_cycleTime)*23;
        _night=MoonNight(0,0);
    }
    // 低处日出更迟，日落更早。晨昏线始终从西向东扫过同一块地表。
    private float MoonNight(float u,float level)
    {
        float edge=(_cycleTime<(_solarRules.Dawn+_solarRules.Dusk)*.5f?-u:u)/1740+level*.047f;
        float day=SmoothLight(.5f+(_sunWave+edge)*1.35f);
        return 1-day*(1-_solarRules.Strength*EclipseAmount);
    }
    private System.Threading.Tasks.Task? _tracing;
    private void JoinSun(bool upload)
    {
        if(_tracing==null)return;
        _tracing.GetAwaiter().GetResult();
        _tracing=null;
        if(upload)_sunShade.Upload();
    }
    private void CastMoonDay()
    {
        if(!_dynamicSun || _expSoil==null || !_solarQuality.SceneryShadows)return;
        if(_tracing?.IsCompleted==true)JoinSun(_lastTrace>=0);
        if(_tracing==null && (_lastTrace<0||(_cycle&&_expTime-_lastTrace>=(_solarTour?.031f:LunarDaylight.Refresh(_solarQuality)))))
        {
            _lastTrace=_expTime;
            LunarSoil soil=_expSoil;
            float lean=_sunLean,pitch=_sunPitch;
            var objects=new List<(LunarArt Mesh,Pt Pos,float Scale)>(_lunarSites.Count);
            Pt ray=new(-_sunLean/_sunPitch,.5f/_sunPitch);
            foreach(var s in _lunarSites)
            {
                if(!_casters.TryGetValue(s.Type,out var mesh))
                {
                    mesh=new LunarArt();mesh.PrepareShadow(s.Type);_casters.Add(s.Type,mesh);
                }
                Pt p=Plain(s.At);
                objects.Add((mesh,new(p.X,p.Y*.5f-Alt(s.At)*15),s.Scale));
            }
            // 变形只需等当前扫描行读完。旧任务不再上传，沿用最近一张完整阴影至新图就绪。
            int revision=soil.Detail.Access.Revision;
            bool mountains=_solarQuality.MountainShadows;
            void Trace()
            {
                if(mountains)
                {
                    if(!soil.TraceSun(_sunShade,lean,pitch,revision))return;
                }
                else Array.Clear(_sunShade.Pixels);
                foreach(var obj in objects)obj.Mesh.ProjectShadow(_sunShade,obj.Pos,obj.Scale,ray);
                if(revision==soil.Detail.Access.Revision)_sunShade.Filter();
            }
            if(_sunShade.Map==null||_solarTour){Trace();_sunShade.Upload();}
            else _tracing=System.Threading.Tasks.Task.Run(Trace);
        }
        float w=LunarShade.Step*LunarShade.Side*Zoom;
        Renderer.Draw(_sunShade.Map!,_viewOriginX-_cameraX-w*.5f,_viewOriginY+1905*Zoom-_cameraY-w*.25f,w,w*.5f,.96f);
    }
    private void ShadeMoonView()
    {
        if(_dynamicSun && Abs(_sunWave)<1.85f)
        {
            for(int y=0;y<Th;y++)for(int x=0;x<Tw;x++){
                float u=((x+.5f)*Width/Tw+_cameraX-_viewOriginX)/Zoom;
                float v=2*(((y+.5f)*Height/Th+_cameraY-_viewOriginY)/Zoom-1905);
                float z=Alt(Cell(u,v));
                float a=MoonNight(u,Alt(Cell(u,v+30*z)));
                int k=4*(x+Tw*y);
                _twilight[k]=4;_twilight[k+1]=14;_twilight[k+2]=39;_twilight[k+3]=(byte)(196*a);
            }
            if(_twilightMap==null)_twilightMap=Texture.FromGround(Tw,Th,_twilight);
            else _twilightMap.RefreshSurface(_twilight);
            Renderer.Draw(_twilightMap,0,0,Width,Height);
        }
        else if(_night>.001f)Renderer.Fill(0,0,Width,Height,4/255f,14/255f,39/255f,.769f*_night);
        if(!_dynamicSun && EclipseAmount>0)Renderer.Fill(0,0,Width,Height,.008f,.015f,.045f,.86f*_solarRules.Strength*EclipseAmount);
        if(InTransit)FlyoverShadow(_shipAge/_solarRules.Transit);
    }
    private void FlyoverShadow(float t)
    {
        // 过境仅投射轮廓。地图上空没有附加视口。
        float x=_viewOriginX-_cameraX+float.Lerp(-2680,2680,t)*Zoom;
        float y=_viewOriginY-_cameraY+(1905+float.Lerp(490,-730,t))*Zoom;
        Pt Project(float a,float b)=>new(x+(a+.38f*b)*Zoom,y+(-a*.23f+b*.69f)*Zoom);
        void Tri(Pt a,Pt b,Pt c)=>Renderer.FillTriangle(a.X,a.Y,b.X,b.Y,c.X,c.Y,.009f,.021f,.048f,.69f);
        for(int s=-1;s<=1;s+=2){
            var a=Project(459,0);var b=Project(-266,0);var c=Project(-316,84*s);
            var d=Project(47,92*s);var e=Project(-377,283*s);var f=Project(-116,223*s);
            Tri(a,b,c);Tri(a,c,d);Tri(c,d,e);Tri(e,d,f);
            Tri(Project(-167,226*s),Project(-334,250*s),Project(-450,274*s));
        }
    }
    private void SunStatus()
    {
        if(!_dynamicSun&&EclipseAmount==0&&!InTransit)return;
        float t=(_cycleTime-_solarRules.Dawn)/(_solarRules.Dusk-_solarRules.Dawn);
        string phase=EclipseAmount>.02f?"日食":InTransit?"飞船过境":_night>.91f?"月夜":
              t<.11f?"日出":t<.375f?"上午":t<.625f?"正午":t<.89f?"午后":"日落";
        Renderer.Fill(22,105,298,33,.023f,.043f,.073f,.86f);
        UiText.Draw(Renderer,phase,38,111,15,(245,216,155));
        UiText.Draw(Renderer,"T 日照   Y 日食   U 过境",123,111,15,(191,218,230));
    }
}
#endif
