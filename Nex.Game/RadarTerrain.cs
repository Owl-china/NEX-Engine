#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 只在载入时生成一次。全球总览和雷达取自同一个地理栅格，按像素面积缩小
    // 以保留细小岛屿和海岸，避免大图直接缩放时只抽到零散地格。
    private Texture BuildFrontRadar()
    {
        int minSum=_map!.Width-1;
        if (!_weatherLab)
        {
            minSum=int.MaxValue;
            foreach (var tile in _map.Tiles)
                minSum=Math.Min(minSum,tile.X+tile.Y);
        }
        _radar=new RadarProjection(_map.Width,_map.Height,minSum,true);
        int w=_radar.Width,h=_radar.Height;
        var pixels=new byte[w*h*4];
        // Reuse the 4x terrain samples before reduction to the sidebar thumbnail.
        byte[]? detail=_earth==null&&FlightUI&&DrawerRules.Active is {Enabled:true,TacticalZoom:true}
            ?new byte[w*h*16*4]:null;
        byte[]? atlas=_earth?.Atlas();
        if (atlas!=null)
            _earthAtlas=Texture.FromPixels(EarthMap.Width+1,EarthMap.Size,atlas);

        for (int j=0;j<h;j++)
        for (int i=0;i<w;i++)
        {
            int r=0,g=0,b=0,n=0;
            if (atlas!=null)
            {
                const int width=EarthMap.Width+1;
                int x1=(i+1)*width/w,y1=(j+1)*EarthMap.Size/h;
                for(int y=j*EarthMap.Size/h;y<y1;y++)
                for(int x=i*width/w;x<x1;x++)
                {
                    int p=(y*width+x)*4;
                    r+=atlas[p]; g+=atlas[p+1]; b+=atlas[p+2]; n++;
                }
            }
            else
            {
                for(int sy=0;sy<4;sy++)
                for(int sx=0;sx<4;sx++)
                {
                    var (tx,ty)=_radar.World(i+(sx+.5f)/4,j+(sy+.5f)/4);
                    int x=(int)MathF.Floor(tx),y=(int)MathF.Floor(ty);
                    if (!_world.IsInside(x,y) || !_mapCells![y*_mapSize+x]) continue;
                    var c=RadarCellColor(x,y);
                    if(detail!=null)
                    {
                        int dst=((j*4+sy)*(w*4)+i*4+sx)*4;
                        int level=_world.LevelAt(x,y);
                        int shade=Math.Clamp(level*2+(_world.LevelAt(x+1,y+1)-_world.LevelAt(x-1,y-1))*8,-33,48);
                        detail[dst]=(byte)Math.Clamp(c.R+shade,0,255);
                        detail[dst+1]=(byte)Math.Clamp(c.G+shade,0,255);
                        detail[dst+2]=(byte)Math.Clamp(c.B+shade,0,255);
                        detail[dst+3]=255;
                    }
                    r+=c.R; g+=c.G; b+=c.B; n++;
                }
            }
            int k=(j*w+i)*4;
            pixels[k]=n==0 ? (byte)18 : (byte)(r/n);
            pixels[k+1]=n==0 ? (byte)22 : (byte)(g/n);
            pixels[k+2]=n==0 ? (byte)20 : (byte)(b/n);
            pixels[k+3]=255;
        }
        if(detail!=null)_detailTerrain=Texture.FromPixels(w*4,h*4,detail);
        return Texture.FromPixels(w,h,pixels);
    }

    // 2:1 地图上下余量用作经度标尺。亮标跟随视口，冰原上也能辨认位置。
    private void DrawLongitudeScale(float left,float top,float center)
    {
        float bottom=top+_radar.Height*SidebarScale;
        for(int i=0;i<=24;i++)
        {
            float x=left+MathF.Round(i*(_radar.Width*SidebarScale-1)/24f);
            int h=i%6==0 ? 6 : i%2==0 ? 4 : 2;
            Renderer.Fill(x,top-h-2,1,h,.4f,.64f,.63f,.75f);
            Renderer.Fill(x,bottom+2,1,h,.4f,.64f,.63f,.75f);
        }
        center=Math.Clamp(MathF.Round(center),left+2,left+_radar.Width*SidebarScale-3);
        Renderer.FillTriangle(center-2.5f,top-7,center+2.5f,top-7,center,top-1,1f,.83f,.32f,1);
        Renderer.FillTriangle(center-2.5f,bottom+7,center+2.5f,bottom+7,center,bottom+1,1f,.83f,.32f,1);
    }

    // 按当前地形高度校正视野框中心。极小视野保留可辨识的边框。
    private (float X,float Y,float Right,float Bottom) RadarWindow()
    {
        float sx=SidebarLeft*.5f,sy=Height*.5f;
        float u=(_cameraX+sx-_viewOriginX)/(TileWidth*Zoom*.5f);
        float v=(_cameraY+sy-_viewOriginY)/(TileHeight*Zoom*.5f);
        float z=GroundLevel((v+u)*.5f,(v-u)*.5f);
        var (x,y)=_radar.Point((v+z+u)*.5f,(v+z-u)*.5f);
        float dx=Math.Max(3.5f,SidebarLeft*_radar.ScaleX/(TileWidth*Zoom));
        float dy=Math.Max(2.5f,Height*_radar.ScaleY/(TileHeight*Zoom));
        return (x-dx,y-dy,x+dx,y+dy);
    }
}
#endif
