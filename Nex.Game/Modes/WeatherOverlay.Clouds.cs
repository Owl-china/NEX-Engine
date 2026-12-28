#if NEX_BETA
using System;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public readonly record struct CloudLight(float Shadow, float Shafts)
{
    internal const float MaxShadow = .51f, MaxShafts = .29f;
    public static CloudLight At(WeatherType type, float daylight, float stormDarkness)
    {
        // 降水刚开始、强度仍为零时也要关闭。收晴后才重新显示。
        if (type != WeatherType.Clear) return default;
        float sun = Math.Clamp(daylight, 0, 1) * Math.Clamp(1 - 2 * stormDarkness, 0, 1);
        return new(MaxShadow * sun, MaxShafts * sun);
    }
}

internal sealed partial class WeatherOverlay
{
    private bool _shadowsEnabled = true, _shaftsEnabled = true;
    public bool ShowShadows
    {
        get => GraphicsQuality.Active.CloudShadows && _shadowsEnabled;
        set { if (GraphicsQuality.Active.CloudShadows) _shadowsEnabled = value; }
    }
    public bool ShowShafts
    {
        get => GraphicsQuality.Active.LightShafts && _shaftsEnabled;
        set { if (GraphicsQuality.Active.LightShafts) _shaftsEnabled = value; }
    }

    // 每团云有自己的世界位置和生命周期。随机源独立于战斗、降水和地图生成。
    private Random _cloudRandom = new();
    private CloudSettings _cloudConfig = new();
    private GraphicsQuality _cloudQuality = GraphicsQuality.Active;
    private enum CloudForm { Cumulus, Broken, Trail, Thin, Veil }
    private struct SkyCloud
    {
        public float X, Y, Width, Height, Age, Life, Speed, Shear, Phase, Opacity, Stretch;
        // 尾云保存出生时的局部轴。已有云随风平移，转向只拉伸下风一侧。
        public float AxisX, AxisY;
        public int Body;
        public CloudForm Form;
    }

    private SkyCloud[] _clouds = [];
    private const float CloudMargin = 1500;
    private float _skyLeft, _skyTop, _skyWidth, _skyHeight;
    private float _clearSeconds, _cloudTime, _coverageSeed;
    private bool _clearSky, _wasOvercast;

    private void ResetClouds()
    {
        ReleaseClouds();
        _cloudQuality = GraphicsQuality.Active;
        _cloudConfig = CloudSettings.Loaded;
        if (_cloudConfig.Seed != 0) _cloudRandom = new Random(_cloudConfig.Seed);
        _skyLeft = _fieldLeft - CloudMargin;
        _skyTop = _fieldTop - CloudMargin;
        _skyWidth = _fieldWidth * _fieldUnit + 2*CloudMargin;
        _skyHeight = _fieldHeight * _fieldUnit + 2*CloudMargin;
        int count = _cloudQuality.CloudShadows && _cloudConfig.Enabled != 0
            ? (int)MathF.Ceiling(_skyWidth*_skyHeight/710000f*_cloudConfig.Coverage) : 0;
        int veils = _cloudQuality.CloudDetail ? (int)MathF.Round(count*_cloudConfig.VeilDensity) : 0;
        _clouds = new SkyCloud[count+veils];
        for(int i=count; i<_clouds.Length; i++) _clouds[i].Form=CloudForm.Veil;
        _clearSky = _wasOvercast = false;
        _cloudTime = _clearSeconds = 0;
        _coverageSeed = _cloudRandom.NextSingle()*61;
    }

    private void SpawnCloud(ref SkyCloud c, bool initial)
    {
        var rng = _cloudRandom;
        bool upper = c.Form == CloudForm.Veil;
        c.X = _skyLeft + rng.NextSingle()*_skyWidth;
        c.Y = _skyTop + rng.NextSingle()*_skyHeight;
        c.Width = 460 + 580*rng.NextSingle();
        c.Height = c.Width*(.43f+.27f*rng.NextSingle());
        c.Life = 42 + 64*rng.NextSingle();
        c.Age = initial ? rng.NextSingle()*c.Life : -rng.NextSingle()*_cloudConfig.RestSeconds;
        c.Speed = 1.10f + 1.27f*rng.NextSingle();
        c.Shear = .28f*(rng.NextSingle()-.5f);
        c.Phase = MathF.Tau*rng.NextSingle();
        c.Opacity = .72f+.28f*rng.NextSingle();
        c.Body = rng.Next(16);
        c.Stretch = 0;
        c.AxisX=_spawnHeading.X;
        c.AxisY=_spawnHeading.Y;
        if (upper)
        {
            c.Speed *= _cloudConfig.VeilSpeed;
            c.Width *= 1.8f;
            c.Height *= 1.48f;
            c.Opacity *= _cloudConfig.VeilAlpha;
            return;
        }
        c.Form = rng.NextSingle()<_cloudConfig.TrailChance ? CloudForm.Trail :
                 rng.NextSingle()<_cloudConfig.ThinChance ? CloudForm.Thin :
                 rng.NextSingle()<_cloudConfig.FragmentChance ? CloudForm.Broken : CloudForm.Cumulus;
        if (c.Form == CloudForm.Trail) { c.Height*=.72f; c.Opacity*=.76f; }
        if (c.Form == CloudForm.Broken) { c.Width*=.81f; c.Height*=.84f; }
        if (c.Form == CloudForm.Thin) { c.Width*=1.32f; c.Opacity*=.51f; }
    }

    internal System.Numerics.Vector2 CloudShear
    {
        get
        {
            var flow=new System.Numerics.Vector2(_flowX,_flowY);
            return flow/MathF.Max(14,flow.Length());
        }
    }

    private void AdvanceClouds(float dt, WeatherType type)
    {
        if (type != WeatherType.Clear)
        {
            _wasOvercast = true;
            _clearSky = false;
            return;
        }
        if (_clouds.Length == 0) return;
        if (!_clearSky) _clearSeconds = _wasOvercast ? 0 : _cloudConfig.ClearFade;
        _clearSeconds += dt;
        _cloudTime += dt;
        _skyClock += dt;
        // 用低通后的风力驱动尾缘，避免阵风使整片云突然伸缩。
        float stretch = Math.Clamp(MathF.Sqrt(_flowX*_flowX+_flowY*_flowY)/24,0,1)*_cloudConfig.WindStretch;
        float follow = 1-MathF.Exp(-dt*.55f);
        for (int i=0; i<_clouds.Length; i++)
        {
            ref var c = ref _clouds[i];
            if (!_clearSky || c.Age >= c.Life) SpawnCloud(ref c, !_clearSky);
            c.Age += dt;
            c.Stretch += (stretch-c.Stretch)*follow;
            if (c.Age < 0) continue;
            c.X += dt*(c.Speed*_flowX - c.Shear*_flowY);
            c.Y += dt*(c.Speed*_flowY + c.Shear*_flowX);
            if (c.X < _skyLeft) c.X += _skyWidth;
            else if (c.X >= _skyLeft+_skyWidth) c.X -= _skyWidth;
            if (c.Y < _skyTop) c.Y += _skyHeight;
            else if (c.Y >= _skyTop+_skyHeight) c.Y -= _skyHeight;
        }
        _clearSky = true;
    }

    // 只在线程池计算云图。主线程持有前一张图，摄像机移动时仍按世界坐标取样。
    private CloudMap? _skyFront, _skySpare;
    private Task<CloudMap>? _skyJob;
    private Texture? _skyAtlas;
    private float _skyClock, _skyX, _skyY, _skyStep, _skyShade, _skyBeam;

    public void ReleaseClouds()
    {
        _skyAtlas?.Dispose();
        _skyAtlas = null;
        _skyFront = _skySpare = null;
        _responseBuffer = null;
        _skyJob = null;
        _skyClock = 0;
        _skyShade = _skyBeam = 0;
    }

    public void PrepareCloudLight(int width, int height, WeatherType type, float stormDarkness, float phase,
        WaterDepthMap? ocean = null)
    {
        var power = CloudLight.At(type, Daylight, stormDarkness);
        var cfg = _cloudConfig;
        float fade = cfg.ClearFade <= 0 ? 1 : Smooth(_clearSeconds/cfg.ClearFade);
        _skyShade = ShowShadows ? power.Shadow/CloudLight.MaxShadow*fade*cfg.ShadowStrength : 0;
        _skyBeam = ShowShafts ? power.Shafts/CloudLight.MaxShafts*fade : 0;
        bool shafts = _skyBeam > .003f && cfg.ShaftStrength > 0;
        if (!shafts) _skyBeam = 0;
        if (!_clearSky || (_skyShade < .003f && !shafts))
        {
            if (_skyFront != null || _skyJob != null) ReleaseClouds();
            return;
        }

        if (_skyJob is { IsCompleted: true })
        {
            _skySpare = _skyFront;
            _skyFront = _skyJob.GetAwaiter().GetResult();
            _responseBuffer = null;
            _skyJob = null;
            int rows = _skyFront.Shafts ? 2*_skyFront.Height : _skyFront.Height;
            if (_skyAtlas != null && _skyAtlas.Width == _skyFront.Width &&
                _skyAtlas.Height == rows && _skyFront.Pixels.Length == 4*_skyFront.Width*rows)
                _skyAtlas.RefreshSurface(_skyFront.Pixels);
            else
            {
                _skyAtlas?.Dispose();
                _skyAtlas = null;
            }
        }

        var map = _skyFront;
        var sun = CloudSun.At(phase,cfg);
        bool uncovered = map == null;
        if (map != null)
        {
            _skyStep = map.Step * _zoom;
            _skyX = ScreenX(map.Left + 1.68f*(_airX-map.AirX));
            _skyY = ScreenY(map.Top + 1.68f*(_airY-map.AirY));
            uncovered = _skyX > -16 || _skyY > -16 ||
                _skyX + map.Width*_skyStep < width+16 || _skyY + map.Height*_skyStep < height+16 ||
                map.Shafts != shafts || (shafts && map.Water != ocean) || MathF.Abs(map.Sun.Slope-sun.Slope)>.15f;
        }
        int hz = _cloudQuality.CloudRelief ? cfg.BakeHz : cfg.MediumHz;
        if (_skyJob != null || (!uncovered && _skyClock < 1f/hz)) return;
        _skyClock = 0;
        var next = _skySpare ?? new CloudMap();
        _skySpare = null;
        next.Water = shafts ? ocean : null;
        next.Snapshot(this,width,height,sun,shafts);
        _skyJob = Task.Run(next.Bake);
    }

    public void DrawCloudLight(SpriteRenderer renderer)
    {
        if (_skyFront is not { } map) return;
        int w = map.Width, h = map.Height;
        _skyAtlas ??= Texture.FromTiledPixels(w, map.Shafts ? 2*h : h, map.Pixels);
        if (_skyShade > .003f)
            renderer.DrawRegion(_skyAtlas,0,0,w,h,_skyX,_skyY,w*_skyStep,h*_skyStep,_skyShade);
        if (_skyBeam > .003f && map.Shafts)
        {
            renderer.DrawRegion(_skyAtlas,0,h,w,h,_skyX,_skyY,w*_skyStep,h*_skyStep,_skyBeam);
            if (_cloudQuality.CloudDetail && _cloudConfig.DustCount>0) DrawSunDust(renderer,map);
        }
    }

    // 尘粒位置以世界坐标为准。只在较强光束内出现，不占用战斗粒子或模拟随机数。
    private void DrawSunDust(SpriteRenderer r, CloudMap map)
    {
        float span = 1000;
        float vx = _airX*.34f, vy = _airY*.34f + _cloudTime*2;
        int firstX=(int)MathF.Floor((map.Left-vx-10)/span);
        int firstY=(int)MathF.Floor((map.Top-vy-10)/span);
        int lastX=(int)MathF.Floor((map.Left+map.Width*map.Step-vx+10)/span);
        int lastY=(int)MathF.Floor((map.Top+map.Height*map.Step-vy+10)/span);
        int offset=map.Width*map.Height;
        for (int row=firstY;row<=lastY;row++)
        for (int col=firstX;col<=lastX;col++)
        for (int i=0;i<_cloudConfig.DustCount;i++)
        {
            int key=unchecked(col*3767+i);
            float x=ScreenX((col+Lattice(key,row))*span+vx);
            float y=ScreenY((row+Lattice(key,row+7351))*span+vy);
            int a=(int)((x-_skyX)/_skyStep), b=(int)((y-_skyY)/_skyStep);
            if ((uint)a>=(uint)map.Width || (uint)b>=(uint)map.Height) continue;
            float light=map.Pixels[4*(offset+b*map.Width+a)+3]*_skyBeam;
            if (light<9) continue;
            float pulse=.55f+.45f*MathF.Sin(_cloudTime*1.7f+key);
            float opacity=Smooth((light-9)/38)*pulse*_cloudConfig.DustOpacity;
            float radius=1+1.4f*_zoom;
            r.FillGlow(x,y+MathF.Sin(_cloudTime+key)*3,radius,radius,1,.91f,.68f,opacity);
        }
    }

    // 只削弱投影与定向光。地面接触、玩家标记和局部灯光不受影响。
    public float CloudTransmission(float screenX, float screenY)
    {
        if (!_cloudQuality.CloudRelief || _skyShade <= 0 || _skyFront is not {} map) return 1;
        float x=(screenX-_skyX)/_skyStep-.5f, y=(screenY-_skyY)/_skyStep-.5f;
        if (x<0 || y<0 || x>=map.Width-1 || y>=map.Height-1) return 1;
        int u=(int)x, v=(int)y, p=4*(v*map.Width+u)+3, stride=4*map.Width;
        var data=map.Pixels;
        float a=float.Lerp(data[p],data[p+4],x-u);
        float b=float.Lerp(data[p+stride],data[p+stride+4],x-u);
        return 1-_cloudConfig.ObjectResponse*_skyShade*Smooth(float.Lerp(a,b,y-v)/150);
    }

    // 海面网格在着色时读取当前帧的同一片云隙。只调节浪尖高光，云层遮光由全局合成执行。
    public bool HasCloudMap => _skyFront != null;
    public float WaterResponse(float x, float y)
    {
        if (_skyFront is not { } map) return 0;
        int col = (int)((x-_skyX)/_skyStep), row = (int)((y-_skyY)/_skyStep);
        if ((uint)col >= (uint)map.Width || (uint)row >= (uint)map.Height) return 0;
        int i = row*map.Width+col;
        return _skyBeam*map.Reflection[i] - _skyShade*(1.54f/255f)*map.Pixels[4*i+3];
    }

    // 后台任务只读快照，不访问活动世界、窗口或全局画质。
    internal static float CloudBorder(int x,int y,int width,int height,float scale)
    {
        int distance=Math.Min(Math.Min(x,width-1-x),Math.Min(y,height-1-y));
        float t=Math.Clamp(distance*scale,0,1);
        return t*t*(3-2*t);
    }

    private sealed class CloudMap
    {
        private static readonly ParallelOptions Workers = new()
            { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount/4,1,5) };
        public float Left, Top, Step, AirX, AirY;
        public int Width, Height;
        public bool Shafts;
        // 只读进图时生成的水深表，不从绘制任务访问活动世界。
        public WaterDepthMap? Water;
        public CloudSun Sun;
        public byte[] Pixels = [];
        public float[] Reflection = [];
        private readonly System.Collections.Generic.List<SkyCloud> visible = new();
        private float[] mass = [], leak = [], ground = [];
        private int nx, ny, padX, padY, reach, tapCount;
        private float windX, windY, relief, fan, intensity;
        private byte green, blue;
        private bool fine;
        private float edgeScale;

        public void Snapshot(WeatherOverlay source, int w, int h, CloudSun sun, bool shafts)
        {
            var cfg = source._cloudConfig;
            var quality = source._cloudQuality;
            fine = quality.CloudDetail;
            Shafts = shafts;
            Sun = sun;
            float zoom=source._zoom;
            // 阴影独立时不创建光束延伸区或散射缓冲。
            float budget = fine ? 464 : quality.CloudRelief ? 408 : 312;
            Step = MathF.Max(4,MathF.Ceiling(MathF.Max(w/budget,h/(budget*.60f))/zoom));
            // Only the guard band outside the requested view fades. A jump
            // may briefly expose it while the next cloud map is still baking.
            edgeScale=Step*zoom/76f;
            Left = MathF.Floor((-source._originX-112)/(zoom*Step))*Step;
            Top = MathF.Floor((-source._originY-112)/(zoom*Step))*Step;
            Width = (int)MathF.Ceiling((w+224)/(zoom*Step))+1;
            Height = (int)MathF.Ceiling((h+224)/(zoom*Step))+1;
            AirX = source._airX;
            AirY = source._airY;
            relief = quality.CloudRelief ? cfg.Relief : 0;
            if (relief>0)
            {
                if (ground.Length<Width*Height) ground=new float[Width*Height];
                source.SampleCloudTerrain(Left,Top,Step,Width,Height,ground);
            }
            fan = fine ? cfg.FanSpread : 0;
            intensity = cfg.ShaftStrength;
            green = (byte)(247-sun.Warmth*(32+27*sun.Evening));
            blue = (byte)(218-sun.Warmth*(76+34*sun.Evening));
            // 反向过零时保留风速大小，避免对接近零的流速取单位向量。
            var drift=source.CloudShear;
            windX=drift.X;
            windY=drift.Y;

            reach=shafts ? (int)MathF.Ceiling(182/Step)+4 : 0;
            int slopePad=relief>0 ? (int)MathF.Ceiling(112/Step)+2 : 0;
            int margin = reach+slopePad+4;
            int length = shafts ? (int)MathF.Ceiling(sun.Length/Step)+1 : 0;
            padX = margin+(int)MathF.Ceiling(length*MathF.Max(0,fan-sun.Slope));
            padY = margin;
            nx=padX+Width+margin+(int)MathF.Ceiling(length*MathF.Max(0,sun.Slope+fan));
            ny=Height+2*margin+length;
            visible.Clear();
            foreach (ref readonly var cloud in source._clouds.AsSpan())
            {
                if (cloud.Age<=0 || cloud.Age>=cloud.Life) continue;
                float x=(cloud.X-Left)/Step+padX, y=(cloud.Y-Top)/Step+padY;
                float radius=cloud.Width/Step;
                if(x < -radius || x > nx+radius || y < -radius || y > ny+radius)continue;
                var c=cloud;
                // 云区独立于镜头，连续漂移。个体仍独立生成，不按格点补云。
                float span=cfg.PatchSpan, clock=source._cloudTime/cfg.ChangeSeconds;
                float u=(c.X-1.58f*AirX)/span + source._coverageSeed;
                float v=(c.Y-1.58f*AirY)/span;
                float density=.74f*N(u+clock,v)+.26f*N(u*2,v*2-clock*.73f);
                float opening=Ease(.56f+2.3f*density);
                c.Opacity*=float.Lerp(1,.04f+1.5f*opening,cfg.Variation);
                visible.Add(c);
            }
        }

        private static float Sat(float x) => Math.Clamp(x,0,1);
        private static float Ease(float x) { x=Sat(x); return x*x*(3-2*x); }
        private static float N(float x,float y) => Field(x/64,y/64,64)-.5f;
        private static float Foot(float a,float b,float w,float h) => a*a*w*w+b*b*h*h;

        public CloudMap Bake()
        {
            if (mass.Length < nx*ny) mass = new float[nx*ny];
            else Array.Clear(mass,0,nx*ny);
            int size = Width*Height, bytes = size*(Shafts?8:4);
            if (Pixels.Length<bytes) Pixels=new byte[bytes];
            if (Reflection.Length<size) Reflection=new float[size];
            else if (!Shafts) Array.Clear(Reflection,0,size);

            Parallel.For(0,(ny+15)/16,Workers,i => Accumulate(i*16,Math.Min(ny,i*16+16)));
            if (Shafts)
            {
                if(leak.Length<nx*ny) leak=new float[nx*ny];
                Parallel.For(reach,ny-reach,Workers,Openings);
                tapCount=fine?36:26;
                for(int j=0;j<tapCount;j++)
                {
                    float t=(j+1f)/(tapCount+1);
                    int row=(int)MathF.Round(Sun.Length/Step*t);
                    // 外侧光线从同一片亮区散开，按不同斜率交错采样。
                    float slope=Sun.Slope+fan*(j%4==0?-1:j%4==2?1:0);
                    float dx=slope*row;
                    int col=(int)MathF.Floor(dx);
                    taps[j]=(row*nx+col,dx-col,Ease((1-t)*1.65f)*Ease(t*5+.15f));
                }
            }
            Parallel.For(0,Height,Workers,Scatter);
            return this;
        }

        private void Accumulate(int start, int end)
        {
            foreach (var c in visible)
            {
                float cx=(c.X-Left)/Step+padX, cy=(c.Y-Top)/Step+padY;
                float w=c.Width/Step, h=c.Height/Step;
                bool trail=c.Form==CloudForm.Trail;
                float flowU=trail ? windX*c.AxisX+windY*c.AxisY : windX;
                float flowV=trail ? windY*c.AxisX-windX*c.AxisY : windY;
                bool thin=c.Form is CloudForm.Thin or CloudForm.Veil;
                bool broken=c.Form==CloudForm.Broken;
                float rx=trail?.86f*w:.78f*w, ry=trail?.86f*w:.78f*h;
                int y0=Math.Max(start,(int)(cy-ry)), y1=Math.Min(end,(int)(cy+ry+1));
                if(y0>=y1)continue;
                float fade=Ease(c.Age/8)*Ease((c.Life-c.Age)/11);
                if(fade<.001f)continue;
                float seed=2.86f*c.Body+c.Phase, time=c.Age*(.128f+.016f*c.Speed);
                float pulse=MathF.Sin(time+seed),bend=MathF.Cos(1.4f*time+seed);
                float split=broken ? .96f : Ease(.45f+.54f*MathF.Sin(.87f*time+seed*.38f));
                float depth=fade*c.Opacity*(1.13f+.24f*pulse);
                int x0=Math.Max(0,(int)(cx-rx)),x1=Math.Min(nx,(int)(cx+rx+1));
                for(int y=y0;y<y1;y++)
                for(int x=x0;x<x1;x++)
                {
                    float dx=x+.5f-cx, dy=y+.5f-cy;
                    float u=dx/w, v=dy/h;
                    if(trail)
                    {
                        u=(dx*c.AxisX+dy*c.AxisY)/(1.23f*w);
                        v=(dy*c.AxisX-dx*c.AxisY)/(.76f*h);
                    }
                    float along=u*flowU+v*flowV;
                    float shear=along*c.Stretch*Sat(.34f+along);
                    u-=shear*flowU;
                    v-=shear*flowV;
                    if(u*u+v*v>.57f)continue;
                    float a=u+.18f*N(3.7f*u+seed,3.5f*v+time*.32f);
                    float b=v+.23f*N(3.6f*u+time*.45f,4*v+seed);
                    float r=N(a*5+seed+.21f*time,b*4+seed);
                    float f=N(a*10+seed,b*10+.5f*time);
                    float wisps=.45f*r+.24f*f;
                    if(!thin)wisps+=.125f*N(a*21+seed-time*.3f,b*21);
                    if(fine&&!thin)wisps+=.06f*N(a*44,b*44+time*.7f+seed);
                    float d1=1-Foot(a+.117f+.102f*split,b-.084f*bend,3.25f+.35f*split,2.64f);
                    float d2=1-Foot(a-.155f-.133f*split,b+.093f*pulse,3.89f,3.41f+.42f*pulse);
                    float d3=1-Foot(a+.018f-.11f*bend,b+.203f+.069f*split,4.25f,4.27f);
                    float d4=1-Foot(a-.025f+.16f*pulse,b-.199f-.059f*split,4.72f,4.35f);
                    float body=Math.Max(Math.Max(d1,d2),Math.Max(d3,d4));
                    float lobe=.22f*(Sat(d1)+Sat(d2)+Sat(d3)+Sat(d4)-Sat(body));
                    float cloud=thin ? Ease((body+.53f+1.34f*wisps)/1.80f)
                        : broken ? Ease((body-.26f+3.1f*wisps)/.96f)
                        : Ease((body+.28f+2.33f*wisps)/1.25f);
                    float rim=Ease((.78f-MathF.Max(MathF.Abs(dx/rx),MathF.Abs(dy/ry))*.78f)*5);
                    mass[y*nx+x]+=cloud*rim*depth*(.76f+.43f*wisps+lobe+.15f*bend);
                }
            }
        }

        // 由两侧云层与中心空隙的厚度差确定光源，细光束随风漂移。
        private void Openings(int y)
        {
            int q=Math.Max(1,(int)(102/Step)), q2=(int)(q*1.76f), dy=(int)(q*.41f)*nx;
            for(int x=reach;x<nx-reach;x++)
            {
                int k=y*nx+x;
                float d=mass[k];
                float l=Math.Max(mass[k-q],.8f*mass[k-q2+dy]);
                float r=Math.Max(mass[k+q],.8f*mass[k+q2-dy]);
                float up=mass[k-q*nx],down=mass[k+q*nx];
                float flank=Math.Max(Math.Min(l,r),Math.Min(up,down)*.94f);
                flank=Math.Max(flank,.80f*Math.Min(Math.Max(l,up),Math.Max(r,down)));
                float edge=Math.Max(Math.Max(l,r),Math.Max(up,down));
                float access=Ease((.64f-d)*1.9f);
                float opening=Ease((flank-.11f)*2.35f)+.20f*Ease((edge-.32f)*2);
                if(access*opening<=0) { leak[k]=0; continue; }
                // 在相邻局部带之间平滑插值，太阳转向时远离世界原点的光纹也不会高速扫过。
                float v=Top+(y-padY)*Step-1.64f*AirY;
                float u=Left+(x-padX)*Step-1.66f*AirX;
                float aperture=Ease(.49f+.93f*N(u/180,v/182)+.33f*N(u/77,v/115));
                float band=MathF.Floor(v/460), offset=v-band*460;
                float a=u-Sun.Slope*offset, b=a+Sun.Slope*460;
                float rays=float.Lerp(Streak(a,band),Streak(b,band+1),Ease(offset/460));
                leak[k]=access*opening*aperture*(.21f+1.52f*Ease(.43f+2.32f*rays));
            }
        }

        private static float Streak(float x, float band)
            => .50f*N(x/37,band)+.33f*N(x/13,band+12)+.17f*N(x/6,band+23);

        private static float Sample(float[] data,int k,int pitch,float x,float y)
            => float.Lerp(float.Lerp(data[k],data[k+1],x),float.Lerp(data[k+pitch],data[k+pitch+1],x),y);

        private readonly (int Offset,float Mix,float Weight)[] taps = new (int,float,float)[36];
        private void Scatter(int y)
        {
            for(int x=0;x<Width;x++)
            {
                int i=y*Width+x, k=(y+padY)*nx+x+padX, p=4*i;
                // 山坡上的落点向日照方向偏移，光路仍沿直线。山地与平地在同一张图中连续采样。
                int projected=k;
                float mixX=0,mixY=0;
                if (relief>0 && ground[i]>0)
                {
                    float lift=Math.Min(108,ground[i]*relief*.38f)/Step;
                    float dx=lift*Sun.Slope*.60f,dy=lift*.65f;
                    int sx=(int)MathF.Floor(dx),sy=(int)dy;
                    projected+=sx+sy*nx;
                    mixX=dx-sx;mixY=dy-sy;
                }
                float density=projected==k && mixX==0 && mixY==0 ? mass[k] : Sample(mass,projected,nx,mixX,mixY);
                if(fine)
                {
                    float near=(mass[projected-1]+mass[projected+1]+mass[projected-nx]+mass[projected+nx])*.25f;
                    density=float.Lerp(density,near,.33f);
                }
                float edge=CloudBorder(x,y,Width,Height,edgeScale);
                float shade=.59f*(1-MathF.Exp(-1.82f*density))*edge;
                Pixels[p]=6; Pixels[p+1]=14; Pixels[p+2]=31;
                Pixels[p+3]=(byte)(255*shade+.5f);
                if(!Shafts)continue;

                float spot=(Sample(leak,projected,nx,mixX,mixY)*2+leak[projected-3]+leak[projected+3]+
                    leak[projected-nx*3]+leak[projected+nx*3])/6;
                float beam=0;
                for(int m=0;m<tapCount;m++)
                {
                    var tap=taps[m];
                    int j=k+tap.Offset;
                    beam+=float.Lerp(leak[j],leak[j+1],tap.Mix)*tap.Weight;
                }
                float glow=Sat(intensity*(.62f*beam/tapCount+.137f*spot))*edge;
                Reflection[i]=5.6f*spot*intensity*edge;
                p+=4*Width*Height;
                Pixels[p]=255; Pixels[p+1]=green; Pixels[p+2]=blue;
                // 海面和海床已经分别反射、散射了部分光线。只减去水上的重复曝光。
                if (Water != null && glow > .0019f)
                {
                    float u = (Left+(x+.5f)*Step-30)*(1f/60), v = (Top+(y+.5f)*Step)*(1f/30);
                    float fade = Ease((Water.DepthAt(v+u,v-u)-.45f)*.22f);
                    float tint = fade*(.76f-.20f*Sat(spot));
                    glow *= 1-tint;
                    Reflection[i] *= 1-tint*.54f;
                    Pixels[p] = (byte)(255-66*fade);
                    Pixels[p+2] = (byte)float.Lerp(blue,242,fade);
                }
                Pixels[p+3]=(byte)(255*glow+.5f);
            }
        }
    }
}
#endif
