#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed class HoverTrack
    {
        internal Vector2 Position;
        internal float Speed, Emission;
        internal HullProfile Shape;
        internal float NextWash;
        internal int Cycle;
        internal List<SprayDrop>? Drops;
    }

    private readonly Dictionary<Unit,HoverTrack> _hoverTracks = new();

    private static HullProfile Skirt(Unit unit, VoxelUnitArt art)
    {
        var size = art.Waterline() / TileHeight;
        return HullProfile.FromDimensions(size.X, size.Y, unit.Weight);
    }

    private void UpdateHoverWake(Unit unit, float dt, bool distant)
    {
        var (x,y) = unit.RenderPosition(_battleClock.Fraction);
        var position = new Vector2(x+.5f,y+.5f);
        if (!_hoverTracks.TryGetValue(unit,out var track))
        {
            if (!_unitArts.TryGetValue(ArtKeyOf(unit),out var art)) return;
            _hoverTracks[unit] = track = new HoverTrack { Position=position, Shape=Skirt(unit,art) };
        }
        float travel = Vector2.Distance(position,track.Position);
        track.Position = position;
        if (travel > 1.2f || dt > .25f)
        {
            track.Speed = track.Emission = 0;
            track.Drops?.Clear();
            track.NextWash = 0;
            return;
        }
        if (dt > 0)
            track.Speed = float.Lerp(track.Speed, Math.Min(unit.Speed*1.3f,travel/dt), 1-MathF.Exp(-10*dt));
        bool transport=unit.IsNaval && unit.CargoCapacity>0;
        if (transport)
            UpdateCushion(unit,track,UnitRules.Get(unit.Type)?.CushionWash ?? 1);
        if (track.Speed <= .06f) return;
        // 速度较快时缩短时间步，防止转弯或低帧率时尾迹断成点列。
        float interval = Math.Min(distant ? .14f : .105f, .42f/track.Speed);
        track.Emission += dt;
        bool emit = track.Emission >= interval;
        if (emit) track.Emission %= interval;
        _sea.Wakes.Hover(position,unit.BodyAngle,track.Shape,track.Speed,_sea.Time,emit,transport,unit.HoverVelocity);
    }

    private void UpdateCushion(Unit unit,HoverTrack track,float amount)
    {
        float time=_sea.Time;
        if(track.Drops is {} active)
        {
            int keep=0;
            for(int i=0;i<active.Count;i++)
            {
                var drop=active[i];
                float t=time-drop.Born;
                if(t<0 || t>=drop.Rise/3.8f)continue;
                var p=drop.At(t);
                if(_waterDepth.WaveFactor(p.X,p.Y)<=0 || _waterDepth.Ice?.Blocked((int)p.X,(int)p.Y)==true)continue;
                active[keep++]=drop;
            }
            active.RemoveRange(keep,active.Count-keep);
        }
        if(amount<=0)return;
        float radius=track.Shape.Length*.80f+track.Shape.Beam*.32f;
        float drive=Math.Clamp(track.Speed/2,0,1);
        float gain=amount*(1-.44f*drive);
        var optics=OceanOptics.Config;
        float froth=optics.CushionFroth*(1+drive);
        _sea.Wakes.Cushion(track.Position,radius,gain,time+unit.Id*.73f,froth);
        if(time<track.NextWash)return;
        track.NextWash=time+TransportSettings.Active.CushionInterval;
        track.Cycle++;
        var (s,c)=MathF.SinCos(unit.BodyAngle);
        Vector2 carry=new Vector2(c,s)*(track.Speed*.38f);
        // Let the pressure waves escape even if the spray budget is zero.
        float spray=optics.CushionSpray*(.65f+1.35f*drive);
        int count=(int)MathF.Ceiling(GraphicsQuality.Active.WeatherCount(8)*MathF.Min(1,spray));
        // 每次在不同方位释放三簇水花，采样方向与艇身朝向无关。
        for(int k=0;k<3;k++)
        {
            float seed=unit.Id*.73f+track.Cycle*4.21f+k*1.7f;
            float angle=unit.Id+track.Cycle*2.399963f+k*MathF.Tau/3+.44f*MathF.Sin(seed);
            var (ny,nx)=MathF.SinCos(angle);
            Vector2 normal=new(nx,ny);
            float pulse=.79f+.21f*MathF.Sin(time*5.6f+seed);
            float wet=_sea.Wakes.ReleaseCushion(track.Position+normal*radius,normal,radius,gain*pulse,time,froth);
            if(count==0 || wet<.05f || !IsUnitInView(unit))continue;
            for(int i=0;i<count;i++)
            {
                float drop=seed+i*2.4f;
                var (dy,dx)=MathF.SinCos(angle+.48f*MathF.Sin(drop));
                Vector2 outward=new(dx,dy);
                var p=track.Position+outward*(radius+.074f*MathF.Cos(drop*2));
                if(!WaterPoint(p,out _,out float h) || _waterDepth.Ice?.Blocked((int)p.X,(int)p.Y)==true) continue;
                var velocity=outward*(1.08f+.42f*MathF.Cos(drop*3))+carry;
                (track.Drops??=new()).Add(new(p,velocity,_sea.SurfaceWind,h+.015f,
                    1.16f+.38f*MathF.Sin(drop*2),time,1.32f+.38f*MathF.Cos(drop),MathF.Min(.9f,1.14f*wet*spray),default));
            }
        }
    }

    private void DrawCushionSpray(HoverTrack track)
    {
        if(track.Drops is {} drops) BowSpray.DrawDrops(this,drops);
    }

    // 气垫的投影始终落在承接面上。随模型连续旋转，艇身的悬浮高度和上下振动不传给阴影。
    private void DrawHoverShadow(Unit unit, VoxelUnitArt art, float alpha)
    {
        var shape = _hoverTracks.TryGetValue(unit,out var track) ? track.Shape : Skirt(unit,art);
        var (x,y) = unit.RenderPosition(_battleClock.Fraction);
        var (sin,cos) = MathF.SinCos(unit.BodyAngle);
        float scale = TileHeight * Zoom;
        var anchor = RawFeetPosition(unit);
        float baseZ = GroundLift(x,y);
        float shadow = ObjectShadowAt(anchor.X,anchor.Y);
        float sun = UseSun ? (_sunDawn*2-1)*_sunLow : 0;
        float shiftX = .11f+.18f*sun, shiftY = .21f+.04f*MathF.Abs(sun);
        // 复用海底投影网格的暂存区，提交后不保留顶点引用。
        const int nx=12, ny=10;
        int k=0;
        for(int j=0;j<=ny;j++)
        for(int i=0;i<=nx;i++)
        {
            int v=i+j*(nx+1);
            float f=(2f*i/nx-1)*1.46f, b=(2f*j/ny-1)*1.6f;
            float along=f*shape.Length, across=b*shape.Beam;
            float dx=along*cos-across*sin, dy=along*sin+across*cos;
            float px=x+dx+shiftY+.5f*shiftX, py=y+dy+shiftY-.5f*shiftX;
            float cover=_waterDepth?.WaveFactor(px+.5f,py+.5f) ?? 0;
            float level=GroundLift(px,py)-baseZ;
            float wave=cover>0 ? _sea.HeightAt(px+.5f,py+.5f,_waterDepth)*SeaWaves.HeightScale : 0;
            float a=f*f, c=b*b;
            float edge=Math.Clamp((1.97f-a*a-.72f*c*c)/1.89f,0,1);
            float opacity=alpha*(.72f+.28f*SunShadow)*shadow*(.60f-.07f*cover)*edge*edge*(3-2*edge);
            // 不把高台投影跨越崖壁拉到下层。
            opacity*=Math.Clamp(1.15f-2.2f*MathF.Abs(level)/scale,0,1);
            _shadeXY[2*v]=anchor.X+scale*(dx-dy+shiftX);
            _shadeXY[2*v+1]=anchor.Y+scale*(.5f*(dx+dy)+shiftY-.36f*wave*cover)
                -Math.Clamp(level,-.24f*scale,.24f*scale);
            _shadeColor[v]=0x100a04u | ((uint)(255*opacity)<<24);
            if(i==0 || j==0)continue;
            _shadeIndices[k++]=v-nx-2; _shadeIndices[k++]=v-nx-1; _shadeIndices[k++]=v;
            _shadeIndices[k++]=v-nx-2; _shadeIndices[k++]=v; _shadeIndices[k++]=v-1;
        }
        Renderer.DrawColoredMesh(_shadeXY,_shadeColor,_shadeIndices,k);
    }
}
#endif
