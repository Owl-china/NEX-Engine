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
    private readonly Random _cloudRandom = new();
    private struct SkyCloud
    {
        public float X, Y, Width, Height, Age, Life, Speed, Shear, Phase, Opacity;
        public int Body;
    }

    private SkyCloud[] _clouds = [];
    private const float CloudMargin = 1250;
    private float _skyLeft, _skyTop, _skyWidth, _skyHeight;
    private bool _clearSky;

    private void ResetClouds()
    {
        // 边界放在地图外，云可以从视野外飘入。数量按实际投影面积计算，与镜头无关。
        ReleaseClouds();
        _skyLeft = _fieldLeft - CloudMargin;
        _skyTop = _fieldTop - CloudMargin;
        _skyWidth = _fieldWidth * _fieldUnit + 2*CloudMargin;
        _skyHeight = _fieldHeight * _fieldUnit + 2*CloudMargin;
        _clouds = new SkyCloud[(int)MathF.Ceiling(_skyWidth * _skyHeight / 790000f)];
        _clearSky = false;
    }

    private void SpawnCloud(ref SkyCloud c, bool initial)
    {
        var rng = _cloudRandom;
        c.X = _skyLeft + rng.NextSingle()*_skyWidth;
        c.Y = _skyTop + rng.NextSingle()*_skyHeight;
        c.Width = 460 + 580*rng.NextSingle();
        c.Height = c.Width*(.43f+.27f*rng.NextSingle());
        c.Life = 42 + 64*rng.NextSingle();
        c.Age = initial ? rng.NextSingle()*c.Life : 0;
        c.Speed = 1.10f + 1.27f*rng.NextSingle();
        c.Shear = .28f*(rng.NextSingle()-.5f);
        c.Phase = MathF.Tau*rng.NextSingle();
        c.Opacity = .72f+.28f*rng.NextSingle();
        c.Body = rng.Next(16);
    }

    private void AdvanceClouds(float dt, WeatherType type)
    {
        if (type != WeatherType.Clear)
        {
            _clearSky = false;
            return;
        }
        _skyClock += dt;
        for (int i=0; i<_clouds.Length; i++)
        {
            ref var c = ref _clouds[i];
            if (!_clearSky || c.Age >= c.Life) SpawnCloud(ref c, !_clearSky);
            c.Age += dt;
            // 顺风漂移为主，每片云有少量独立侧偏，转向跟随风场的平滑过渡。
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

    public void PrepareCloudLight(int width, int height, WeatherType type, float stormDarkness)
    {
        var power = CloudLight.At(type, Daylight, stormDarkness);
        _skyShade = ShowShadows ? power.Shadow/CloudLight.MaxShadow : 0;
        _skyBeam = ShowShafts ? power.Shafts/CloudLight.MaxShafts : 0;
        if (!_clearSky || (_skyShade < .003f && _skyBeam < .003f))
        {
            if (_skyFront != null || _skyJob != null) ReleaseClouds();
            return;
        }

        if (_skyJob is { IsCompleted: true })
        {
            _skySpare = _skyFront;
            _skyFront = _skyJob.GetAwaiter().GetResult();
            _responseBuffer = null; // 云图会双缓冲复用，发布时必须作废上一次的海面反光。
            _skyJob = null;
            _skyAtlas?.Dispose();
            _skyAtlas = null;
        }

        var map = _skyFront;
        bool uncovered = map == null;
        if (map != null)
        {
            // 两次云图更新之间，整体随风平移。每片云的形变与侧偏由下一次采样校正。
            _skyStep = map.Step * _zoom;
            _skyX = ScreenX(map.Left + 1.68f*(_airX-map.AirX));
            _skyY = ScreenY(map.Top + 1.68f*(_airY-map.AirY));
            uncovered = _skyX > -16 || _skyY > -16 ||
                _skyX + map.Width*_skyStep < width+16 || _skyY + map.Height*_skyStep < height+16;
        }
        if (_skyJob != null || (!uncovered && _skyClock < 1f/30)) return;
        _skyClock = 0;
        var next = _skySpare ?? new CloudMap();
        _skySpare = null;
        next.Snapshot(_clouds, width, height, _originX, _originY, _zoom, _airX, _airY);
        _skyJob = Task.Run(next.Bake);
    }

    public void DrawCloudLight(SpriteRenderer renderer)
    {
        if (_skyFront is not { } map) return;
        int w = map.Width, h = map.Height;
        _skyAtlas ??= Texture.FromTiledPixels(w, 2*h, map.Pixels);
        if (_skyShade > .003f)
            renderer.DrawRegion(_skyAtlas,0,0,w,h,_skyX,_skyY,w*_skyStep,h*_skyStep,_skyShade);
        if (_skyBeam > .003f)
            renderer.DrawRegion(_skyAtlas,0,h,w,h,_skyX,_skyY,w*_skyStep,h*_skyStep,_skyBeam);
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

    private sealed class CloudMap
    {
        private static readonly ParallelOptions Workers = new()
            { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount/3,1,6) };
        public float Left, Top, Step, AirX, AirY;
        public int Width, Height;
        public byte[] Pixels = [];
        public float[] Reflection = [];
        private readonly System.Collections.Generic.List<SkyCloud> visible = new();
        private float[] mass = [], leak = [];
        private int nx, ny, pad;

        public void Snapshot(SkyCloud[] clouds, int w, int h, float ox, float oy, float zoom, float airX, float airY)
        {
            // 固定分辨率预算，周边多留一圈供卷屏和斜向光束采样。
            Step = MathF.Max(4,MathF.Ceiling(MathF.Max(w/416f,h/248f)/zoom));
            Left = MathF.Floor((-ox-112)/(zoom*Step))*Step;
            Top = MathF.Floor((-oy-112)/(zoom*Step))*Step;
            Width = (int)MathF.Ceiling((w+224)/(zoom*Step))+1;
            Height = (int)MathF.Ceiling((h+224)/(zoom*Step))+1;
            AirX = airX;
            AirY = airY;
            pad = (int)MathF.Ceiling(192/Step)+5;
            nx = Width + 2*pad + (int)MathF.Ceiling(245/Step);
            ny = Height + 2*pad + (int)MathF.Ceiling(420/Step);
            visible.Clear();
            foreach (ref readonly var c in clouds.AsSpan())
            {
                float x = (c.X-Left)/Step+pad, y = (c.Y-Top)/Step+pad;
                if (x < -c.Width/Step || x > nx+c.Width/Step || y < -c.Height/Step || y > ny+c.Height/Step) continue;
                visible.Add(c);
            }
        }

        private static float Sat(float x) => Math.Clamp(x,0,1);
        private static float Ease(float x) { x=Sat(x); return x*x*(3-2*x); }
        private static float N(float x,float y) => Field(x/64,y/64,64)-.5f;
        private static float Foot(float a,float b,float w,float h) => a*a*w*w+b*b*h*h;

        public CloudMap Bake()
        {
            if (mass.Length < nx*ny) { mass = new float[nx*ny]; leak = new float[nx*ny]; }
            else Array.Clear(mass,0,nx*ny);
            int size = Width*Height;
            if (Reflection.Length < size) { Reflection = new float[size]; Pixels = new byte[8*size]; }

            // 各条带独立累积所有云团，重叠处按光学厚度合成，避免多层反复压黑。
            int stripes = (ny+15)/16;
            Parallel.For(0,stripes,Workers,i => Accumulate(i*16,Math.Min(ny,i*16+16)));
            Parallel.For(pad-3,ny-pad+3,Workers,Openings);
            for(int j=0;j<taps.Length;j++)
            {
                float t=(j+1f)/(taps.Length+1);
                int row=(int)(415/Step*t);
                float dx=.58f*row;
                taps[j]=(row*nx+(int)dx,dx-(int)dx,Ease((1-t)*1.65f)*Ease(t*5+.15f));
            }
            Parallel.For(0,Height,Workers,Scatter);
            return this;
        }

        private void Accumulate(int start, int end)
        {
            foreach (var c in visible)
            {
                float cx=(c.X-Left)/Step+pad, cy=(c.Y-Top)/Step+pad;
                float w=c.Width/Step, h=c.Height/Step;
                int y0=Math.Max(start,(int)(cy-h)), y1=Math.Min(end,(int)(cy+h+1));
                if(y0>=y1)continue;
                float fade=Ease(c.Age/8)*Ease((c.Life-c.Age)/11);
                if(fade<.001f)continue;
                float seed=2.86f*c.Body+c.Phase, time=c.Age*(.128f+.016f*c.Speed);
                float pulse=MathF.Sin(time+seed),bend=MathF.Cos(1.4f*time+seed);
                float split=Ease(.45f+.54f*MathF.Sin(.87f*time+seed*.38f));
                float depth=fade*c.Opacity*(1.13f+.24f*pulse);
                int x0=Math.Max(0,(int)(cx-w)),x1=Math.Min(nx,(int)(cx+w+1));
                for(int y=y0;y<y1;y++)
                for(int x=x0;x<x1;x++)
                {
                    float u=(x+.5f-cx)/w,v=(y+.5f-cy)/h;
                    if(u*u+v*v>.66f)continue;
                    float a=u+.18f*N(3.7f*u+seed,3.5f*v+time*.32f)+.052f*N(10*u-time*.25f,10*v+seed);
                    float b=v+.23f*N(3.6f*u+time*.45f,4*v+seed)+.058f*N(12*u+seed,11*v-time*.25f);
                    float r=N(a*5+seed+.21f*time,b*4+seed);
                    float f=N(a*10+seed,b*10+.5f*time);
                    float wisps=.45f*r+.24f*f+.125f*N(a*21+seed-time*.3f,b*21)+.06f*N(a*44,b*44+time*.7f+seed);
                    float d1=1-Foot(a+.117f+.102f*split,b-.084f*bend,3.25f+.35f*split,2.64f);
                    float d2=1-Foot(a-.155f-.133f*split,b+.093f*pulse,3.89f,3.41f+.42f*pulse);
                    float d3=1-Foot(a+.018f-.11f*bend,b+.203f+.069f*split,4.25f,4.27f);
                    float d4=1-Foot(a-.025f+.16f*pulse,b-.199f-.059f*split,4.72f,4.35f);
                    float body=Math.Max(Math.Max(d1,d2),Math.Max(d3,d4));
                    float lobe=.22f*(Sat(d1)+Sat(d2)+Sat(d3)+Sat(d4)-Sat(body));
                    float cloud=Ease((body+.28f+2.33f*wisps)/1.25f);
                    float density=cloud*depth*(.76f+.43f*wisps+lobe+.15f*bend);
                    mass[y*nx+x]+=density;
                }
            }
        }

        // 由两侧云层与中心空隙的厚度差确定光源，细光束随风漂移。
        private void Openings(int y)
        {
            int q=Math.Max(2,(int)(102/Step)), q2=(int)(q*1.76f), dy=(int)(q*.41f)*nx;
            for(int x=pad-3;x<nx-pad+3;x++)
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
                float v=Top+(y-pad)*Step;
                float u=Left+(x-pad)*Step-.58f*v-1.66f*(AirX-.58f*AirY);
                v-=AirY*1.64f;
                float aperture=Ease(.43f+.93f*N(u/180,v/182)+.33f*N(u/77,v/115));
                float rays=.52f*N(u/37,v/210)+.32f*N(u/13,v/145)+.16f*N(u/6,v/106);
                leak[k]=access*opening*aperture*(.21f+1.52f*Ease(.43f+2.32f*rays));
            }
        }

        private readonly (int Offset,float Mix,float Weight)[] taps = new (int,float,float)[42];
        private void Scatter(int y)
        {
            for(int x=0;x<Width;x++)
            {
                int i=y*Width+x, k=(y+pad)*nx+x+pad, p=4*i;
                float shade=.59f*(1-MathF.Exp(-1.82f*mass[k]));
                float spot=(leak[k]*2+leak[k-3]+leak[k+3]+leak[k-nx*3]+leak[k+nx*3])/6;
                float beam=0;
                foreach(var tap in taps)
                {
                    int j=k+tap.Offset;
                    beam+=float.Lerp(leak[j],leak[j+1],tap.Mix)*tap.Weight;
                }
                float glow=Sat(.0145f*beam+.137f*spot);
                Reflection[i]=5.6f*spot;
                Pixels[p]=6; Pixels[p+1]=14; Pixels[p+2]=31;
                Pixels[p+3]=(byte)(255*shade+.5f);
                p+=4*Width*Height;
                Pixels[p]=255; Pixels[p+1]=232; Pixels[p+2]=172;
                Pixels[p+3]=(byte)(255*glow+.5f);
            }
        }
    }
}
#endif
