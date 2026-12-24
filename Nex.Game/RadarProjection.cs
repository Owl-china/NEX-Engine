using System;

namespace Nex.App;

/// <summary>雷达屏内的局部坐标。正视图横轴朝东、纵轴朝南，格心使用 (x+.5,y+.5)。</summary>
public readonly struct RadarProjection
{
    public readonly bool Projected;
    public readonly int Width, Height;
    private readonly float originU, originV;
    public readonly float ScaleX, ScaleY;
    public float Left => MathF.Floor((SidebarRadarLayout.ScreenWidth-Width)*.5f);
    public float Top => MathF.Floor((SidebarRadarLayout.ScreenHeight-Height)*.5f);

    // 只有方格沙盘直接采用逻辑行列。交错地图每个横格有两个半格，每行也是如此。
    public RadarProjection(int columns,int rows,int minSum,bool projected)
    {
        Projected=projected;
        float w=SidebarRadarLayout.ScreenWidth,h=SidebarRadarLayout.ScreenHeight;
        if (projected)
        {
            float scale=Math.Min(w/(2*columns),h/rows);
            Width=Math.Max(1,(int)MathF.Round(scale*2*columns));
            Height=Math.Max(1,(int)MathF.Round(scale*rows));
            originU=.5f-columns;
            originV=minSum+.5f;
            ScaleX=Width/(2f*columns);
            ScaleY=Height/(2f*rows);
        }
        else
        {
            Width=(int)w;
            Height=(int)h;
            ScaleX=w/columns;
            ScaleY=h/rows;
            originU=originV=0;
        }
    }

    public (float X,float Y) Point(float x,float y) => Projected
        ? ((x-y-originU)*ScaleX,(x+y-originV)*ScaleY)
        : (x*ScaleX,y*ScaleY);

    public (float X,float Y) World(float x,float y)
    {
        float u=x/ScaleX+originU,v=y/ScaleY+originV;
        return Projected ? ((v+u)*.5f,(v-u)*.5f) : (u,v);
    }

    public bool TryWorld(float x,float y,out float tx,out float ty)
    {
        x-=Left;
        y-=Top;
        if(x<0 || x>=Width || y<0 || y>=Height)
        {
            tx=ty=0;
            return false;
        }
        (tx,ty)=World(x,y);
        return true;
    }
}
