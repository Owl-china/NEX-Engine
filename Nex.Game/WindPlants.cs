#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly record struct Patch(int Left,int Top,int Width,int Height,V Center);

    // 素材边界包含阴影和透明留白，尤其是高分辨率树图。按可见本体量取一次，绝不按贴图分辨率放大树高。
    private sealed class PlantShape
    {
        internal readonly V Root,Center;
        internal readonly float Orientation;
        internal readonly float Width,Length;
        internal readonly int Scale,BodyRows;
        internal readonly bool Timber;
        internal readonly Patch[] Parts;
        internal PlantShape(DecorationSprite s)
        {
            Scale=Math.Max(1,(int)Round(Sqrt(s.Body.Length/(4f*s.Width*s.Height))));
            int w=s.Width*Scale,h=s.Height*Scale;
            int left=w,top=h,right=-1,bottom=-1;
            double sx=0,sy=0,xx=0,yy=0,xy=0,total=0;
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                if(s.Body[(j*w+i)*4+3]<38)continue;
                // 取可见树皮的长轴，避免把原图自带的斜率再叠加到翻滚角上。
                sx+=i;sy+=j;xx+=i*i;yy+=j*j;xy+=i*j;total++;
                left=Math.Min(left,i);right=Math.Max(right,i);top=Math.Min(top,j);bottom=Math.Max(bottom,j);
            }
            if(right<left)
            {
                left=top=0;
                right=w-1;bottom=h-1;
            }
            Center=new((left+right+1f)/(2*Scale),(top+bottom+1f)/(2*Scale));
            Orientation=.5f*(float)Math.Atan2(2*(total*xy-sx*sy),total*(xx-yy)-sx*sx+sy*sy);
            // 高档树图在树根附近带一层地衣或积雪。沿树干切开，保留根盘的原始坐标和朝向。
            Timber=!s.IsGroundCover && s.Sways && (bottom-top+1f)/Scale>WeatherEvents.TreeFall.ShrubHeight;
            BodyRows=h;
            if(Timber)
            {
                int hinge=Math.Clamp((s.BaseRow-10)*Scale,Math.Max(top+1,bottom-10*Scale),bottom+1);
                BodyRows=hinge;
                bottom=hinge-1;
            }
            int x0=w,x1=-1;
            for(int j=Math.Max(top,bottom-Scale*2);j<=bottom;j++)
            for(int i=left;i<=right;i++)
            {
                if(s.Body[(j*w+i)*4+3]<80)continue;
                x0=Math.Min(x0,i);x1=Math.Max(x1,i);
            }
            Root=new(x0<=x1 ? (x0+x1+1)*.5f/Scale : s.Width*.5f,(bottom+1f)/Scale);
            Length=(bottom-top+1f)/Scale;
            Width=(right-left+1f)/Scale;
            var parts=new List<Patch>();
            int cols=Math.Clamp((int)Ceiling(Width/8),3,6),rows=Math.Clamp((int)Ceiling(Length/9),3,7);
            for(int j=0;j<rows;j++)
            for(int i=0;i<cols;i++)
            {
                int x=left+(right+1-left)*i/cols,y=top+(bottom+1-top)*j/rows;
                int x2=left+(right+1-left)*(i+1)/cols,y2=top+(bottom+1-top)*(j+1)/rows;
                bool used=false;
                for(int v=y;v<y2 && !used;v++)
                for(int u=x;u<x2;u++)
                    if(s.Body[(v*w+u)*4+3]>=24){used=true;break;}
                if(!used)continue;
                V mid=new((x+x2)*.5f/Scale,(y+y2)*.5f/Scale);
                parts.Add(new(x,y,x2-x,y2-y,mid-Root));
            }
            Parts=parts.ToArray();
        }
    }

    private static V Turn(V v,float angle)
    {
        var (s,c)=SinCos(angle);
        return new(c*v.X-s*v.Y,s*v.X+c*v.Y);
    }

    private V ToSurface(WindRemnant a,V ground)
    {
        V p=a.Hit.Point,q=p+VortexField.Tiles(ground);
        float hill=_world.Vortex.OnMap(_world,q) ? GroundLevel(q.X,q.Y)-GroundLevel(p.X,p.Y) : 0;
        return a.Screen+Zoom*new V(ground.X,ground.Y*.5f-hill*TileHeight*.5f);
    }

    private void DrawRootPlate(DecorationSprite sprite,PlantShape shape,float left,float top,float z,float alpha)
    {
        sprite.EnsureTextures();
        var tex=sprite.BodyTexture;
        float h=tex.Height-shape.BodyRows;
        if(h<=0 || alpha<=0)return;
        Renderer.DrawRegion(tex,0,shape.BodyRows,tex.Width,h,left,top+shape.Root.Y*z,
            sprite.Width*z,h*z/shape.Scale,alpha);
    }

    private void DrawPlantContact(WindRemnant a,float alpha)
    {
        var f=a.Fall!;
        float z=Zoom,x=a.Screen.X,y=a.Screen.Y;
        Renderer.FillGlow(x,y,z*8,z*3.6f,.065f,.04f,.025f,.78f*alpha,10);
        var g=f.Ground;
        float rest=VortexField.Ease(f.Angle/f.Stop);
        V tip=ToSurface(a,g*.71f);
        float radius=Min(a.Shape!.Width*.53f,f.Length*.46f)*z;
        Renderer.FillGlow(tip.X,tip.Y,radius,radius*.56f,.055f,.046f,.027f,(.12f+.66f*rest)*alpha,16);
        Renderer.ArcLight(x,y,tip.X,tip.Y,3*z,.048f,.029f,.015f,.56f*rest*alpha);
    }

    private void DrawWindPlant(WindRemnant a,float age,float alpha)
    {
        var f=a.Fall;
        float z=Zoom,x=a.Screen.X,y=a.Screen.Y;
        var sprite=_decorations[a.Hit.Object].Sprite;
        var shape=a.Shape!;
        sprite.EnsureTextures();
        // 边缘风力不足以拔起时，树根始终固定在原地，只有树冠撞地。
        V axis=f?.Projected??new V(0,-1);
        float span=Max(.18f,axis.Length());
        float turn=Atan2(axis.X,-axis.Y);
        float shade=f!=null ? 1-.19f*VortexField.Ease(f.Angle/f.Stop) : 1;
        Renderer.DrawTurned(sprite.BodyTexture,0,0,sprite.BodyTexture.Width,shape.BodyRows,
            x-shape.Root.X*z,y-shape.Root.Y*z*span,sprite.Width*z,shape.BodyRows*z*span/shape.Scale,
            x,y,turn,alpha,shade,shade,shade*.99f);
        if(f is {ImpactAt:>=0})
        {
            V dust=ToSurface(a,f.Ground*.76f);
            DrawWindPuff(dust.X,dust.Y,age-f.ImpactAt,a.Hit.Object,false);
        }
    }

    private void DrawCarriedPlant(WindRemnant a,PlantFlight air)
    {
        int id=a.Hit.Object;
        var sprite=_decorations[id].Sprite;
        sprite.EnsureTextures();
        var shape=a.Shape!;
        float z=Zoom;
        var flight=air.Flight;
        float alpha=air.Alpha,t=air.Fraction;
        V axis=a.Fall?.Projected??new V(0,-1);
        float half=shape.Length*.5f;
        float takeoff=VortexField.Ease(flight.Height/Max(1,air.Rule.BreakHeight*flight.HeightLimit));
        // 交接时中心、根点和投影比例与倒伏姿态一致，离开地面之后才绕质心转动。
        float angle=Atan2(axis.X,-axis.Y)+takeoff*(flight.Yaw*.46f+flight.Roll*.34f);
        float span=float.Lerp(Max(.18f,axis.Length()),1-.17f*Abs(Sin(flight.Pitch)),takeoff);
        V center=a.Screen+z*(V.Lerp(axis*half,new(0,-half),takeoff)-new V(0,flight.Height));
        // 开裂最初几帧保留连续的原轮廓，叶簇轮廓从第一帧就是不规则的。
        float separate=VortexField.Ease(t*9);
        if(separate<1)
        {
            float shade=a.Ash ? 1-.34f*takeoff : 1;
            var image=sprite.BodyTexture;
            Renderer.DrawTurned(image,0,0,image.Width,shape.BodyRows,center.X-shape.Root.X*z,
                center.Y-(shape.Root.Y-half)*z*span,sprite.Width*z,shape.BodyRows*z*span/shape.Scale,
                center.X,center.Y,angle,alpha*(1-separate),shade,shade*shade,shade*shade);
            if(a.Ash)DrawWindFire(center.X,center.Y,z*AshSize(a),alpha*(1-separate)*(.35f+.65f*takeoff),id);
            if(separate<=0)return;
        }

        alpha*=separate;
        float apart=VortexField.Ease(t*3.5f);
        if(air.Timber && !a.Ash)
        {
            int count=air.Rule.WoodPieces;
            for(int i=0;i<count;i++)
            {
                float part=(i+.5f)/count;
                float seed=Hash01(id,i+97);
                float len=shape.Length*(.82f+.18f*seed)/count;
                var centerOffset=Turn(new(0,half*(.91f-1.68f*part)*span),angle);
                float phase=a.Spin*(i%2==0 ? -1 : 1)*(1.45f+1.74f*seed);
                V pos=center+z*(centerOffset*(1-.64f*apart)+air.Offset(part,phase));
                float roll=angle-PI*.5f+t*(i%2==0 ? -1 : 1)*(3.2f+seed*4.8f);
                V rod=Turn(V.UnitX,roll)*(.5f*len*z*(.85f+.15f*Cos(t*10+seed)));
                float r=Math.Clamp(shape.Length*(.035f-.014f*part),1.08f,3.5f);
                DrawLog(pos-rod,pos+rod,r*z,alpha,id+i);
            }
        }
        // 叶簇仍使用原树或灌木的颜色。风柱中的每片继承原位置，再按涡流方向逐渐分离。
        for(int i=0;i<shape.Parts.Length;i++)
        {
            var cell=shape.Parts[i];
            float seed=Hash01(id,i+49),mass=Hash01(i+117,id);
            // 按枝叶到主干的横向距离筛去树皮，保留贴近树根的外层枝条。
            if(!a.Ash && air.Timber && Abs(cell.Center.X)<shape.Width*.16f &&
                -cell.Center.Y<shape.Length*(.24f+.15f*seed))continue;
            V local=Turn(new(cell.Center.X,(cell.Center.Y+half)*span),angle);
            float phase=(seed-.5f)*8*a.Spin;
            V pt=center+z*(local*(1-.48f*apart)+air.Offset(mass,phase));
            float spin=angle+phase*t*2.46f;
            float fade=alpha*(1-VortexField.Ease((t-.34f-.34f*seed)*3.3f));
            float scale=z/shape.Scale*(.86f+.22f*seed)*(1-apart*(.34f+.32f*mass));
            float tone=1-.19f*apart;
            if(a.Ash)
            {
                float burn=VortexField.Ease((t-.21f*seed)*3);
                fade=alpha*(1-burn);
                scale=z/shape.Scale*(1-burn*.78f);
                tone=.64f-burn*.55f;
                if(burn>0 && burn<1)
                    Renderer.FillGlow(pt.X,pt.Y,cell.Width*scale,cell.Height*scale,1,.23f,.03f,
                        .47f*alpha*Sin(burn*PI),7);
            }
            if(fade<=.003f)continue;
            float h=cell.Height*scale*span*(1-apart*.52f*Abs(Sin(spin*1.4f)));
            Renderer.DrawTornPatch(sprite.BodyTexture,cell.Left,cell.Top,cell.Width,cell.Height,
                pt.X,pt.Y,cell.Width*scale,h,spin,fade,tone,mass);
            if(!a.Ash && i%4==0 && t>.05f)
                Renderer.DrawWindChip(pt.X,pt.Y,Cos(spin)*z*(3+3*seed),Sin(spin)*z*(3+3*seed),
                    .71f*z,.29f,.203f,.087f,fade,mass);
        }
        if(a.Ash)DrawWindAsh(a,center,t,alpha);
    }


    private PlantShape ShapeOf(DecorationSprite sprite)
    {
        if(!_windShapes.TryGetValue(sprite,out var shape))
            _windShapes.Add(sprite,shape=new(sprite));
        return shape;
    }

    // 复用地图已有的两种不规则木段，保持树皮、断枝和环境的色调一致。没有自然素材时保留几何断木。
    private void DrawLog(V start,V end,float radius,float alpha,int seed)
    {
        var wood=NatureSprite(NatureKind.Log,(seed&1)!=0);
        if(wood==null)
        {
            DrawTimber(start,end,radius,alpha,seed);
            return;
        }
        wood.EnsureTextures();
        var shape=ShapeOf(wood);
        var v=end-start;
        float span=v.Length();
        float scale=Max(span,3.2f*radius)/shape.Width;
        var mid=(start+end)*.5f;
        float turn=Atan2(v.Y,v.X)-shape.Orientation;
        float x=mid.X-shape.Center.X*scale,y=mid.Y-shape.Center.Y*scale;
        var texture=wood.BodyTexture;
        Renderer.DrawTurned(texture,0,0,texture.Width,texture.Height,x,y,wood.Width*scale,wood.Height*scale,
            mid.X,mid.Y,turn,alpha,1,.95f,.90f);
        // 露出的新鲜木芯只占断口的一部分，方向由木段长轴决定。
        var split=(seed&2)==0 ? start : end;
        float r=radius*(.61f+.16f*Hash01(seed,11));
        Renderer.AddCircle(split.X,split.Y,r*.74f,r,.71f,.54f,.33f,alpha*.94f,6);
        if(span>radius)
        {
            V splinter=(split-mid)*radius*1.91f/span;
            Renderer.DrawWindChip(split.X,split.Y,splinter.X,splinter.Y,
                .53f*radius,.62f,.448f,.287f,.89f*alpha,.62f);
        }
    }

    private void DrawTimber(V p,V q,float r,float alpha,int seed)
    {
        V axis=q-p;
        float length=axis.Length();
        V u=length>.01f ? axis/length : V.UnitX;
        V normal=new(-u.Y,u.X);
        if(normal.Y>0)normal=-normal;
        void Bark(V a,V b,float width,float red,float green,float blue) =>
            Renderer.DrawLine(a.X,a.Y,b.X,b.Y,width,red,green,blue,alpha);
        Bark(p,q,2.1f*r,.15f,.091f,.051f);
        Bark(p+normal*r*.18f,q+normal*r*.14f,1.38f*r,.36f,.212f,.104f);
        Bark(p+normal*r*.67f,q+normal*r*.64f,.38f*r,.56f,.386f,.207f);
        for(int i=0;i<3;i++)
        {
            float t=Hash01(seed,i+813)*.72f;
            var a=p+axis*t+normal*((Hash01(seed,i+89)-.5f)*1.42f*r);
            Bark(a,a+axis*.22f,.22f*r,.212f,.13f,.067f);
        }
        foreach(int sign in (ReadOnlySpan<int>)[-1,1])
        {
            var end=sign<0 ? p : q;
            Renderer.AddCircle(end.X,end.Y,r*.93f,r*.81f,.65f,.454f,.256f,alpha,7);
            var split=end+u*(sign*r*(1.15f+Hash01(seed,54+sign)));
            var lip=end+normal*(sign*r*.84f);
            Renderer.FillTriangle(end.X,end.Y,lip.X,lip.Y,split.X,split.Y,.8f,.605f,.346f,alpha);
            Bark(end,end-normal*r*.54f+u*(r*.96f*sign),.49f*r,.51f,.32f,.17f);
        }
    }
}
#endif
