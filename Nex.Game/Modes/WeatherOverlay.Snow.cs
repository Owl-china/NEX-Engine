#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine;

namespace Nex.App;

// GPU 单次合成与兼容路径使用完全相同的降雪、消融曲线。
public static class SnowMaterial
{
    public static Vector3 Phases(float cover)
    {
        static float Opacity(float x)
        {
            float t=Math.Clamp(x,0,1);
            float a=t*t*(3-2*t);
            return a < .001f ? 0 : a;
        }
        return new(Opacity(cover/.36f),Opacity((cover-.09f)/.62f),Opacity((cover-.32f)/.68f));
    }
}

internal sealed partial class WeatherOverlay
{
    // 三层分别代表最早附着的雪粒、逐渐扩展的雪斑、填满空隙的新雪。
    private const int SnowTiles = 16, SnowPasses = 3;
    private Texture[]? _snowLayers;
    private Texture? _snowAtlas;
    private static long _nextSurface;
    private long _surfaceRevision;
    // 后台只算像素，纹理上传留给渲染线程。
    private static readonly Task<byte[]> SnowPixels = Task.Run(BuildSnowPixels);

    // Only the compatibility path expands the atlas to three RGBA textures.
    private static Texture[] SnowLayers()
    {
        const int size=Samples*SnowTiles;
        var data=SnowPixels.Result;
        var rgba=new byte[data.Length];
        var textures=new Texture[SnowPasses];
        for (int i=0;i<SnowPasses;i++)
        {
            for (int p=0;p<data.Length;p+=4)
            {
                float light=data[p+3]/255f;
                rgba[p]=(byte)(207+42*light);
                rgba[p+1]=(byte)(224+28*light);
                rgba[p+2]=(byte)(240+15*light);
                rgba[p+3]=data[p+i];
            }
            textures[i]=Texture.FromTiledPixels(size,size,rgba);
        }
        return textures;
    }

    private static byte[] BuildSnowPixels()
    {
        const int w=Samples*SnowTiles, h=w;
        var packed=new byte[w*h*4];
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            float u=(x+.5f)/w, v=(y+.5f)/h;
            // 连续地图坐标叠加弯曲的多尺度噪声。所有阶段共享同一组落点。
            float warp=(Field(u+.31f,v,8)-.5f)*.083f;
            float a=u+warp, b=v-warp*.64f;
            float fleck=Field(u,v,256);
            float n=.32f*Field(a,b,4)+.29f*Field(a,b,16)+.19f*Field(a,b,32)
                +.13f*Field(a,b,64)+.07f*fleck;
            float light=.72f*n+.28f*fleck;
            int j=(y*w+x)*4;
            packed[j]=(byte)(178*Smooth((n+.19f*fleck-.58f)/.26f));
            packed[j+1]=(byte)(190*Smooth((n-.34f)/.29f));
            packed[j+2]=(byte)(126+75*Smooth((n-.26f)/.48f));
            packed[j+3]=(byte)(light*255+.5f);
        }
        return packed;
    }
}
#endif
