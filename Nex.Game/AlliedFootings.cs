#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 图集上下各一层。每层为 2x，顶端透明行已裁掉，左右和底部各保留 20 游戏像素。
    private const int FootPad = 20;
    private static readonly bool UseFootings =
        Environment.GetEnvironmentVariable("NEX_V1_FOOTINGS") != "0";
    private readonly Dictionary<(string Id,string Zone),DecodedImage?> _footSources = new();
    private readonly Dictionary<(string Id,string Zone),UInt128> _footCoverage = new();
    private readonly Dictionary<(string Id,string Zone,UInt128 Shore),Texture> _footTextures = new();
    private readonly Dictionary<(string Id,int X,int Y),Texture?> _footSites = new();

    private string FootZone(int tx,int ty)
    {
        int i=TerrainZoneAt(tx,ty);
        var theater=(uint)i<_zoneTheaters.Length?_zoneTheaters[i]:_theater;
        return theater==TheaterProfile.Desert?"des":theater==TheaterProfile.Snow?"sno":"tem";
    }

    private DecodedImage? FootSource(string id,string zone,V1Layout m)
    {
        if (_footSources.TryGetValue((id,zone),out var cached)) return cached;
        var path=Path.Combine(V1Root,"Footing",zone,id+".png");
        try
        {
            if (File.Exists(path))
            {
                var a=PngDecoder.Decode(path);
                if (a.Width==2*(m.W+2*FootPad) && a.Height%4==0 && a.Height<=4*(m.H+2*FootPad))
                    return _footSources[(id,zone)]=a;
            }
        }
        catch (Exception e) when (V1AssetError(e)) { Console.Error.WriteLine($"Footing: {e.Message}"); }
        return _footSources[(id,zone)]=null;
    }

    // 原点格周围的水域形状。相同建筑与剧场在陆地上共用一张纹理，不按建筑实例复制。
    private UInt128 ShoreAt(int tx,int ty)
    {
        UInt128 bits=0;
        for (int y=-3;y<=7;y++)
        for (int x=-3;x<=7;x++)
            if (_world.TerrainAt(tx+x,ty+y)==TerrainType.Water)
                bits|=UInt128.One<<((y+3)*11+x+3);
        return bits;
    }

    private static UInt128 FootCell(float dx,float dy,int x,int y)
    {
        float a=(dx-FootPad+(x+.5f)*.5f)/TileWidth;
        float b=(dy+(y+.5f)*.5f)/TileHeight;
        int u=(int)MathF.Floor(b+a)+3, v=(int)MathF.Floor(b-a)+3;
        return (uint)u<11 && (uint)v<11 ? UInt128.One<<(v*11+u) : 0;
    }

    private static DecodedImage ClipFoot(DecodedImage src,UInt128 shore,float dx,float dy,bool dock)
    {
        if (shore==0 && !dock) return src;
        var p=(byte[])src.Rgba.Clone();
        int half=src.Height/2, stride=src.Width*half*4;
        for(int y=0;y<half;y++)
        for(int x=0;x<src.Width;x++)
        {
            int j=4*(y*src.Width+x)+3;
            if ((p[j]|p[j+stride])==0) continue;
            bool water=(shore&FootCell(dx,dy,x,y))!=0;
            if (water!=dock) p[j]=p[j+stride]=0;
        }
        return new DecodedImage(src.Width,src.Height,p);
    }

    private Texture? FootTexture(V1Sprite sprite,int tx,int ty,float left,float top)
    {
        if (!UseFootings) return null;
        string id=sprite.Id;
        var site=(id,tx,ty);
        if (_footSites.TryGetValue(site,out var result)) return result;
        if (_footSites.Count>=2048) _footSites.Clear();
        string zone=FootZone(tx,ty);
        if (FootSource(id,zone,sprite.Layout) is not {} src) return _footSites[site]=null;
        var shore=ShoreAt(tx,ty);
        var tile=TileToScreen(tx,ty);
        float dx=MathF.Round((left-tile.X)/Zoom-TileWidth/2,1);
        float dy=MathF.Round((top-tile.Y)/Zoom+sprite.Layout.H+FootPad-src.Height*.25f,1);
        // 只保留与地基非透明像素相交的水格，避免周围海岸变化产生重复贴图。
        if (shore!=0)
        {
            if (!_footCoverage.TryGetValue((id,zone),out var mask))
            {
                int half=src.Height/2, stride=src.Width*half*4;
                for (int y=0;y<half;y++)
                for (int x=0;x<src.Width;x++)
                {
                    int i=(y*src.Width+x)*4+3;
                    if ((src.Rgba[i]|src.Rgba[i+stride])!=0) mask|=FootCell(dx,dy,x,y);
                }
                _footCoverage[(id,zone)]=mask;
            }
            shore &= mask;
        }
        if (shore==0 && id=="GAYARD") return _footSites[site]=null;
        var key=(id,zone,shore);
        if (!_footTextures.TryGetValue(key,out var texture))
        {
            // 拖动建造预览经过长海岸时限制裁切缓存。溢出时宁可不画临水附层。
            if (shore!=0 && _footTextures.Count>=128) return null;
            texture=V1Upload(ClipFoot(src,shore,dx,dy,id=="GAYARD"));
            _footTextures.Add(key,texture);
        }
        return _footSites[site]=texture;
    }

    private void DrawFoot(Texture? t,V1Layout m,float left,float top,float alpha,bool front)
    {
        if (t==null || alpha<=0) return;
        int height=t.Height/2;
        Renderer.DrawRegion(t,0,front?height:0,t.Width,height,
            left-FootPad*Zoom,top+(m.H+FootPad-height*.5f)*Zoom,
            t.Width*.5f*Zoom,height*.5f*Zoom,alpha);
    }

    // 静态地图景物使用 1x；边缘按预乘透明度平均，避免透明像素造成黑边。
    private static DecodedImage HalfFoot(DecodedImage src,bool front)
    {
        int w=src.Width/2,h=src.Height/4;
        var dst=new byte[w*h*4];
        var p=src.Rgba;
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int j=4*(y*w+x), i=8*((y+(front?h:0))*src.Width+x), k=i+4*src.Width;
            int a=p[i+3],b=p[i+7],c=p[k+3],d=p[k+7],sum=a+b+c+d;
            if (sum==0) continue;
            for(int t=0;t<3;t++) dst[j+t]=(byte)((a*p[i+t]+b*p[i+4+t]+c*p[k+t]+d*p[k+4+t])/sum);
            dst[j+3]=(byte)((sum+2)/4);
        }
        return new DecodedImage(w,h,dst);
    }

    private void ReleaseFootings()
    {
        foreach(var texture in _footTextures.Values) texture.Dispose();
        _footSites.Clear();
        _footTextures.Clear();
        _footSources.Clear();
        _footCoverage.Clear();
    }
}
#endif
