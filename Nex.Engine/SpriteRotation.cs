#if NEX_BETA
using System;
using Vertex = Nex.Engine.Native.DxRenderer.Vertex;

namespace Nex.Engine;

public sealed partial class SpriteRenderer
{
    // 一片尖细的木屑使用一个四边形。断口端受光，另一端收窄、变暗。
    public void DrawWindChip(float x,float y,float dx,float dy,float width,
        float r,float g,float b,float opacity,float grain)
    {
        float length=MathF.Sqrt(dx*dx+dy*dy);
        if(length<.001f || opacity<=0)return;
        float scale=.5f*width/length,nx=-dy*scale,ny=dx*scale;
        float tip=.1f+.38f*grain,stagger=.22f*(grain-.5f);
        uint lit=Color(r,g,b,opacity),bark=Color(.66f*r,.71f*g,.74f*b,opacity);
        uint far=Color(.78f*r,.78f*g,.79f*b,opacity*(.36f+.4f*grain));
        DrawList.Quad(0,Point(x+nx,y+ny,bark),Point(x-nx+dx*stagger,y-ny+dy*stagger,lit),
            Point(x+dx-nx*tip,y+dy-ny*tip,far),Point(x+.9f*dx+nx*tip,y+.9f*dy+ny*tip,far));
    }

    // 叶簇以质心为轴，四个扇区预留不同的缺口，边缘透明度沿原始纹理衰减。
    public void DrawTornPatch(Texture texture,int left,int top,int width,int height,float x,float y,
        float w,float h,float turn,float opacity,float tone,float seed)
    {
        var (s,c)=MathF.SinCos(turn);
        float du=(float)width/texture.Width,dv=(float)height/texture.Height;
        float u0=(float)left/texture.Width+du*.5f,v0=(float)top/texture.Height+dv*.5f;
        uint core=Color(tone,tone,tone,opacity);
        uint edge=Color(tone*.8f,tone*.85f,tone*.82f,opacity*(.21f+.24f*seed));
        Vertex At(float u,float v,uint tint)=>new(x+c*u*w-s*v*h,y+s*u*w+c*v*h,0,u0+du*u,v0+dv*v,tint);
        Vertex mid=At(0,0,core);
        float a=.14f+.21f*seed,b=.37f-.17f*seed;
        var n=At(-.15f+.12f*seed,-.5f,core);
        var e=At(.5f,-.13f*seed,edge);
        var south=At(.2f-.17f*seed,.5f,edge);
        var west=At(-.5f,.13f,core);
        DrawList.Quad(texture.Id,mid,west,At(-.5f+a,-.5f+b,edge),n);
        DrawList.Quad(texture.Id,mid,n,At(.5f-b,-.5f+a,edge),e);
        DrawList.Quad(texture.Id,mid,e,At(.5f-.65f*a,.5f-b,edge),south);
        DrawList.Quad(texture.Id,mid,south,At(-.5f+b,.5f-a,edge),west);
    }

    // 围绕实际的锚点旋转，保持原图的 UV 区域。沿用普通精灵批次。
    public void DrawTurned(Texture texture,float sourceX,float sourceY,float sourceWidth,float sourceHeight,
        float x,float y,float w,float h,float pivotX,float pivotY,float radians,
        float alpha=1,float r=1,float g=1,float b=1)
    {
        float u=sourceX/texture.Width,v=sourceY/texture.Height;
        float right=(sourceX+sourceWidth)/texture.Width,bottom=(sourceY+sourceHeight)/texture.Height;
        uint tint=Color(r,g,b,alpha);
        TurnedQuad(texture,x,y,w,h,pivotX,pivotY,radians,u,v,right,bottom,tint,tint,tint,tint);
    }

    private void TurnedQuad(Texture texture,float x,float y,float w,float h,float pivotX,float pivotY,
        float radians,float u,float v,float right,float bottom,uint tl,uint tr,uint br,uint bl)
    {
        var (s,c)=MathF.SinCos(radians);
        float ax=pivotX+c*(x-pivotX)-s*(y-pivotY);
        float ay=pivotY+s*(x-pivotX)+c*(y-pivotY);
        DrawList.Quad(texture.Id,new Vertex(ax,ay,0,u,v,tl),new(ax+c*w,ay+s*w,0,right,v,tr),
            new(ax+c*w-s*h,ay+s*w+c*h,0,right,bottom,br),new(ax-s*h,ay+c*h,0,u,bottom,bl));
    }
}
#endif
