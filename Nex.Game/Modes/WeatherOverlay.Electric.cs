#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    // 随风移动的电弧与局部主放电。只读取地形，不查询敌方对象。
    private float _electricAge, _charge, _gale, _arc;
    private readonly Random _magneticRandom = new();
    internal float ElectricGale => _gale;
    internal float ElectricCurrent => _arc;
    private float IonFlash => !_ionSite ? 0 : _arc*(_charge<0
        ? .13f*MathF.Exp(3*_charge)
        : .86f*MathF.Exp(-6.9f*_charge)+.37f*MathF.Exp(-33*MathF.Abs(_charge-.164f)));
    private float GaleGust => (.93f+.147f*MathF.Sin(_time*2.79f)+.065f*MathF.Cos(_time*5.2f)) * _gale;
    private Vector2 _ionCenter;
    private bool _ionSite;
    private readonly Discharge[] _paths = new Discharge[21];
    private struct Discharge
    {
        public Vector2[] Points;
        public float Delay, Duration;
    }

    private void AdvanceElectric(WeatherType type, float dt)
    {
        if (type != WeatherType.ElectromagneticStorm || _intensity < .02f ||
            WeatherEvents.Find(type) is not { Enabled:true } config)
        {
            _gale = _arc = _electricAge = _charge = 0;
            _ionSite = false;
            return;
        }
        _gale = config.GaleStrength;
        _arc = config.ArcStrength;
        if (!_ionSite || _electricAge >= config.DischargeSeconds)
        {
            _electricAge = _charge = 0;
            _ionSite = false;
            for (int i=0;i<20;i++)
            {
                float x = _viewWidth*(.475f+_magneticRandom.NextSingle()*.283f);
                float y = _viewHeight*(.454f+_magneticRandom.NextSingle()*.304f);
                Vector2 site = new((x-_originX)/_zoom, (y-_originY)/_zoom);
                if (!MapTerrain(site.X,site.Y,out _)) continue;
                _ionCenter = site;
                _ionSite = true;
                break;
            }
            if (!_ionSite && _sites.Count>0)
            {
                var (x,y) = Site(_sites,_magneticRandom);
                _ionCenter = new(x,y);
                _ionSite = true;
            }
            if (!_ionSite) return;
            // 三支主通道沿云底展开。枝杈的首点直接取父通道上的点。
            float tilt = -156*_dirX*_gale;
            for (int j=0;j<3;j++)
            {
                Vector2 tip = _ionCenter + new Vector2((j-1)*(251+_magneticRandom.NextSingle()*169)+tilt,
                    j==1 ? -515 : -145-_magneticRandom.NextSingle()*164);
                Branch(j,_ionCenter,tip,j*.069f,.96f);
                for (int k=0;k<2;k++)
                {
                    int id=3+2*j+k;
                    Vector2 start=_paths[j].Points[7+k*9+_magneticRandom.Next(4)];
                    float length = 84+_magneticRandom.NextSingle()*100;
                    Vector2 end = start + new Vector2((k==0?1:-1)*length,-length*.62f);
                    Branch(id,start,end,.13f+.07f*j+.10f*k,.81f);
                }
            }
            // 从主落点生长的短支流，沿地面投影，余电比主通道消退得慢。
            for (int j=9;j<_paths.Length;j++)
            {
                float angle=j*2.39996f+_magneticRandom.NextSingle()*.63f;
                float length=69+_magneticRandom.NextSingle()*161;
                var end=_ionCenter+length*new Vector2(MathF.Cos(angle),.48f*MathF.Sin(angle));
                Branch(j,_ionCenter,end,.09f+_magneticRandom.NextSingle()*.36f,1.2f+_magneticRandom.NextSingle()*.85f);
            }
        }
        float previous = _electricAge;
        _electricAge += dt;
        float strike = MathF.Min(1.38f,config.DischargeSeconds*.26f);
        _charge = _electricAge-strike;
        if (previous < strike && _electricAge >= strike) PulseVersion++;
    }

    private void Branch(int id, Vector2 start, Vector2 end, float delay, float duration)
    {
        ref var path = ref _paths[id];
        var points = path.Points ??= new Vector2[33];
        path.Delay=delay;
        path.Duration=duration;
        points[0]=start;
        points[^1]=end;
        for (int step=32; step>=2; step/=2)
        for (int i=0;i<32;i+=step)
        {
            var d=points[i+step]-points[i];
            float bend=(_magneticRandom.NextSingle()-.5f)*.47f;
            points[i+step/2]=points[i]+d*.5f+new Vector2(-d.Y,d.X)*bend;
        }
    }

    // 风带在世界中平移，局部电弧依次亮起。以固定地格哈希代替整张地图上
    // 两两找相邻粒子，裁剪及缩放不改变闪电的时间和落点。
    private void DrawStreamers(SpriteRenderer r, float power)
    {
        if (power<.005f || _zoom<=0) return;
        float speed=_airDirection.Length();
        float strength=power*Smooth(speed*1.43f)*MathF.Min(1,_gale);
        if (strength<.009f) return;
        float z=_zoom, cell=298*z;
        if (cell<48) return;
        float tx=_originX+_airX*2.21f*z, ty=_originY+_airY*2.21f*z;
        int l=(int)MathF.Floor(-tx/cell)-1, t=(int)MathF.Floor(-ty/cell)-1;
        int right=(int)MathF.Ceiling((_viewWidth-tx)/cell)+1;
        int bottom=(int)MathF.Ceiling((_viewHeight-ty)/cell)+1;
        var quality=GraphicsQuality.Active;
        r.BeginAdditive();
        r.BeginLineBatch();
        for(int iy=t; iy<bottom; iy++)
        for(int ix=l; ix<right; ix++)
        {
            float hash=Lattice(ix,iy);
            float age=_time*(.48f+.28f*hash)+Lattice(ix-21,iy+49)*11.3f;
            float pulse=Frac(age)/(.147f+.146f*hash);
            if(pulse>=1) continue;
            int turn=(int)age;
            float seed=Lattice(ix+turn*11,iy+73);
            var head=new Vector2(tx+(ix+.16f+.67f*seed)*cell,ty+(iy+.14f+.74f*Lattice(ix+47,iy+turn))*cell);
            if (head.X<-.81f*cell || head.X>_viewWidth+.81f*cell ||
                head.Y<-.81f*cell || head.Y>_viewHeight+.81f*cell) continue;
            float run=(.3f+.42f*hash)*cell;
            float hot=Smooth(pulse*7)*Smooth((1-pulse)*1.38f);
            hot*=.75f+.25f*MathF.Sin(28*pulse+seed*12)*MathF.Sin(15*pulse);
            var axis=_airDirection;
            var side=new Vector2(-axis.Y,axis.X);
            float a=hot*strength*(.63f+.46f*seed);
            var prev=head;
            float offset=0;
            int steps=12+quality.ParticleCount(8);
            for(int k=1;k<=steps;k++)
            {
                float f=k/(float)steps;
                if (f>pulse*3.8f) break;
                float h=Lattice(ix+turn*83+k*23,iy-k*7)-.5f;
                offset=.67f*offset+h*.084f;
                float cross=offset+.094f*MathF.Sin(f*7+seed*40+pulse*3)*f+.032f*MathF.Sin(f*20+pulse*4);
                var next=head-run*(axis*f+side*cross);
                float alpha=a*(1-.76f*f);
                float line=Math.Clamp(z,.71f,1.75f)*(1-.48f*f);
                r.ArcLight(prev.X,prev.Y,next.X,next.Y,7*line,.15f,.34f,1,alpha*.37f);
                r.AddLine(prev.X,prev.Y,next.X,next.Y,MathF.Max(.75f,line),.53f,.89f,1,alpha);
                if(k%6==3 && quality.Allows(QualityLevel.Medium))
                {
                    var fork=next;
                    for(int j=0;j<4;j++)
                    {
                        var tip=fork+run*(side*(.048f*MathF.Sign(h)+(Lattice(j+k+turn,iy)-.5f)*.061f)-axis*(.031f+h*.065f));
                        r.AddLine(fork.X,fork.Y,tip.X,tip.Y,.84f*line,.33f,.73f,1,alpha*(.58f-.13f*j));
                        fork=tip;
                    }
                }
                prev=next;
            }
        }
        r.EndLineBatch();
        r.EndAdditive();
    }

    private void DrawElectric(SpriteRenderer r)
    {
        if (!_ionSite || _intensity < .02f) return;
        float power = _intensity*_arc;
        if (power<.004f) return;
        float x=ScreenX(_ionCenter.X), y=ScreenY(_ionCenter.Y);
        float cloud = MathF.Exp(-1.1f*MathF.Abs(_charge));
        float burst = _charge < 0 ? 0 : MathF.Exp(-2.18f*_charge);
        float radius=430*_zoom;
        DrawStreamers(r,power);
        r.SetLightingPass(true);
        r.BeginAdditive();
        r.FillGlow(x,y-.75f*radius,radius*1.45f,radius*.96f,.23f,.28f,.82f,
            (.095f+.35f*cloud)*power);
        r.FillGlow(x,y,radius*.58f,radius*.32f,.12f,.60f,1,(.09f+.32f*cloud+.21f*burst)*power);
        r.FillGlow(x,y,37*DetailScale,17*DetailScale,.72f,.92f,1,(.44f*cloud+.44f*burst)*power);
        r.SetLightingPass(false);
        r.BeginLineBatch();
        var quality=GraphicsQuality.Active;
        int branches = 3+quality.ParticleCount(6);
        int count=9+quality.ParticleCount(12);
        for (int i=0; i<count; ++i)
        {
            if(i >= branches && i < 9) continue;
            ref var path=ref _paths[i];
            float age = (_charge-path.Delay)/path.Duration;
            bool leader = i < 3 && age < 0;
            if (!leader && (age<0 || age>=1)) continue;
            float growth = leader ? 1 : Smooth(age*(i<9 ? 5.3f : 2.75f));
            float a = leader ? .27f*cloud*power :
                power*(1-Smooth(age))*(i<3 ? .96f : i<9 ? .66f : .54f);
            float previousX=ScreenX(path.Points[0].X), previousY=ScreenY(path.Points[0].Y);
            for (int k=1;k<=32;k++)
            {
                float f = Math.Clamp(growth*32-(k-1),0,1);
                if (f <= 0) break;
                if (leader && k<32*(1-Smooth(1+_charge))) {
                    previousX=ScreenX(path.Points[k].X);
                    previousY=ScreenY(path.Points[k].Y);
                    continue;
                }
                var point = Vector2.Lerp(path.Points[k-1],path.Points[k],f);
                float sx=ScreenX(point.X), sy=ScreenY(point.Y);
                float taper = 1-(k/33f)*.84f;
                if (!leader && i<9)
                {
                    // 主放电、短促回击，再消散。枝杈和地面余电不同时熄灭。
                    float energy=.54f+.71f*MathF.Exp(-9.3f*age)+.41f*MathF.Exp(-30*MathF.Abs(age-.192f));
                    taper*=energy;
                }
                float w = DetailScale*(leader ? .66f : i<3 ? 1.91f : i<9 ? 1.1f : .93f)*taper;
                if (quality.Allows(QualityLevel.Medium))
                    r.ArcLight(previousX,previousY,sx,sy,8*w,.30f,.16f,1,.102f*a*taper);
                r.ArcLight(previousX,previousY,sx,sy,2.9f*w,.14f,.50f,1,.45f*a);
                r.AddLine(previousX,previousY,sx,sy,MathF.Max(1,w),.78f,.97f,1,a);
                previousX=sx;
                previousY=sy;
            }
        }
        r.EndLineBatch();
        r.EndAdditive();
    }
}
#endif
