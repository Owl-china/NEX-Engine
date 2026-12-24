#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 展示入口只选择原地图上的镜头，不改海床、气候和单位。
    private bool FocusMarineView()
    {
        Seabed? wanted=_launchMode switch {
            "coral"=>Seabed.Coral, "seagrass"=>Seabed.Grass, "trench"=>Seabed.Trench, _=>null
        };
        if(wanted==null)return false;
        if(_world.Sea is not {} sea)return true;
        bool deep=wanted==Seabed.Trench;
        float zoom=deep?1.8f:3.2f;
        int spanX=(int)MathF.Ceiling(Width/(120*zoom))+1;
        int spanY=(int)MathF.Ceiling(Height/(60*zoom))+1;
        int best=int.MinValue;
        (int X,int Y)? focus=null;
        foreach(var (x,y,_) in _waterCells)
        {
            if(sea[x,y].Bed!=wanted)continue;
            int score=0;
            if(_mapCells!=null)
            {
                for(int dx=-spanX;dx<=spanX;dx+=2*spanX)
                for(int dy=-spanY;dy<=spanY;dy+=2*spanY)
                {
                    int col=x+dx+dy,row=y-dx+dy;
                    if((uint)col>=_mapSize || (uint)row>=_mapSize || !_mapCells[row*_mapSize+col])score-=3000;
                }
            }
            if(deep)score-=(int)(160*WaterDepthMap.TrenchDistance(x+.5f,y+.5f));
            for(int j=-6;j<=6;j++)
            for(int i=-6;i<=6;i++)
            {
                int a=x+i,b=y+j;
                if(sea.KindAt(a,b)==WaterKind.None){score-=5;continue;}
                if(sea[a,b].Bed==wanted)score+=55/(2+i*i+j*j);
                if(sea[a,b].Kind==WaterKind.Beach)score+=deep?-3:1;
            }
            if(score<=best)continue;
            best=score;
            focus=(x,y);
        }
        if(focus is not {} target)return false;
        _zoom=zoom;
        var point=TileToScreen(target.X,target.Y);
        _cameraX+=point.X+TileHeight*Zoom-Width/2f;
        _cameraY+=point.Y-GroundLift(target.X,target.Y)-Height/2f;
        return true;
    }
}
#endif
