#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// Visual-only fields derived from the original diamond, never stored in GameWorld.
// X: forest / shelter, Y: moisture, Z: exposed ridge, W: regional variation.
internal sealed partial class SkirmishLandscape
{
    private readonly int _size;
    private readonly Vector4[] _soil;
    private readonly bool[] _lakeEdge;
    internal readonly float Strength;
    internal AshSoil? VolcanicSoil { get; init; }
    internal readonly int Seed;

    public SkirmishLandscape(MapFile map, GameWorld world, SkirmishArtProfile profile)
    {
        Seed=profile.Seed;
        Strength=profile.GroundStrength*.01f;
        int n=_size=world.Width;
        _soil=new Vector4[n*n];
        _lakeEdge=new bool[n*n];
        var tiles=new byte[n*n];
        var woods=new byte[n*n];
        var coast=new byte[n*n];
        Array.Fill(coast,(byte)10);
        foreach(var tile in map.Tiles)
        {
            int x=tile.X,y=tile.Y;
            if (!world.IsInside(x,y)) continue;
            int k=y*n+x;
            bool water=world.TerrainAt(x,y)==TerrainType.Water;
            tiles[k]=water?(byte)2:(byte)1;
            if(water)coast[k]=0;
        }
        foreach(var o in map.Overlays)
        {
            if (!o.Name.StartsWith("TREE",StringComparison.OrdinalIgnoreCase)) continue;
            for(int j=Math.Max(0,o.Y-4);j<=Math.Min(n-1,o.Y+4);j++)
            for(int i=Math.Max(0,o.X-4);i<=Math.Min(n-1,o.X+4);i++)
            {
                int d=(i-o.X)*(i-o.X)+(j-o.Y)*(j-o.Y);
                woods[j*n+i]=(byte)Math.Min(100,woods[j*n+i]+Math.Max(0,18-d));
            }
        }
        // Enclosed water bodies get reeds. Ocean-connected channels keep marine wrack.
        var basin=new System.Collections.Generic.List<int>();
        for(int k=0;k<tiles.Length;k++)
        {
            if(tiles[k]!=2)continue;
            basin.Clear(); basin.Add(k);tiles[k]=3;
            bool enclosed=true;
            for(int p=0;p<basin.Count;p++)
            {
                int x=basin[p]%n,y=basin[p]/n;
                for(int j=y-1;j<=y+1;j++)
                for(int i=x-1;i<=x+1;i++)
                {
                    if(!world.IsInside(i,j) || tiles[j*n+i]==0){enclosed=false;continue;}
                    if(tiles[j*n+i]!=2)continue;
                    tiles[j*n+i]=3;
                    basin.Add(j*n+i);
                }
            }
            if(!enclosed || basin.Count>map.Tiles.Count/8)continue;
            RegisterBasin(basin);
            foreach(int p in basin) _lakeEdge[p-1]=_lakeEdge[p+1]=_lakeEdge[p-n]=_lakeEdge[p+n]=true;
        }
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int k=j*n+i;
            if(i>0)coast[k]=(byte)Math.Min(coast[k],coast[k-1]+1);
            if(j>0)coast[k]=(byte)Math.Min(coast[k],coast[k-n]+1);
        }
        for(int j=n-1;j>=0;j--)
        for(int i=n-1;i>=0;i--)
        {
            int k=j*n+i;
            if(i<n-1)coast[k]=(byte)Math.Min(coast[k],coast[k+1]+1);
            if(j<n-1)coast[k]=(byte)Math.Min(coast[k],coast[k+n]+1);
            if(tiles[k]==0)continue;
            float humidity=1-coast[k]*.1f;
            int z=world.LevelAt(i,j);
            float rise=0;
            for(int v=Math.Max(0,j-2);v<=Math.Min(n-1,j+2);v+=2)
            for(int u=Math.Max(0,i-2);u<=Math.Min(n-1,i+2);u+=2)
                if(tiles[v*n+u]!=0)rise=Math.Max(rise,z-world.LevelAt(u,v));
            _soil[k]=new(woods[k]*.01f,humidity*humidity,Math.Min(1,rise*.33f),Noise(i,j,Seed));
        }
    }

    private static float Noise(int x,int y,int seed)
    {
        static float Hash(int x,int y,int seed)
        {
            uint a=unchecked((uint)(x*73856093^y*19349663^seed));
            a=unchecked((a^(a>>16))*0x7feb352du);
            return ((a^(a>>15))&65535)/65535f;
        }
        static float Smooth(float t)=>t*t*(3-2*t);
        int u=x/9,v=y/9;
        float dx=Smooth((x%9)/9f),dy=Smooth((y%9)/9f);
        return float.Lerp(float.Lerp(Hash(u,v,seed),Hash(u+1,v,seed),dx),
            float.Lerp(Hash(u,v+1,seed),Hash(u+1,v+1,seed),dx),dy);
    }

    public bool Inland(int x,int y)=>_lakeEdge[y*_size+x];
    public Vector4 Cell(int x,int y)=>_soil[y*_size+x];
    internal Vector4 Sample(float px,float py)
    {
        float x=py/30+px/60,y=py/30-px/60;
        int i=(int)x,j=(int)y;
        if(x<0 || y<0 || i>=_size-1 || j>=_size-1)return default;
        int p=j*_size+i;
        return Vector4.Lerp(Vector4.Lerp(_soil[p],_soil[p+1],x-i),
                            Vector4.Lerp(_soil[p+_size],_soil[p+_size+1],x-i),y-j);
    }
}

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        internal SkirmishLandscape? Landscape;

        // Reuse the now-consumed source mask. Coordinates include the native height
        // displacement, so the same meadow and sand crests meet across chunk edges.
        private void PrepareEcology(SkirmishLandscape field,int first,int last,int offset)
        {
            for(int j=first;j<last;j++)
            for(int i=0;i<w;i++)
            {
                int k=j*w+i;
                int x=left+i,y=top+j+SiteLift(k);
                var e=field.Sample(x+.5f,y+.5f);
                var v=variation[k];
                if(climateField!=null)
                {
                    SiteAt(k,offset,x,y,e,v,field);
                    if(Landscape==null)continue;
                }
                float dry=(e.W-.5f)*1.35f+v.X*.32f+v.Y*.21f;
                float wet=Clamp(.75f*e.Y+.7f*e.X-.24f*dry);
                float rock=Clamp(.68f*e.Z+.32f*dry+.12f*v.Z);
                float wind=0;
                if (source.desert || source.snow)
                {
                    float sweep=.018f*x+.066f*y+2.6f*e.W+v.Y+.41f*v.X;
                    float ripple=MathF.Sin(sweep);
                    float crest=Smooth(.26f,.98f,ripple);
                    wind=(crest-.27f)*(1-wet)*(1-e.Z);
                    dry+=wind*.43f;
                }
                land[k]=new(wet,rock,dry,wind);
            }
        }

        private Vector3 EcoSurface(Vector3 color,Vector4 e,Vector4 d,Vector4 a,int t,float grain,float strength)
        {
            // Existing pavement, water, gravel bands, scripted sand and wheel tracks stay legible.
            float amount=strength*Smooth(-.8f,-1.55f,d.Z)*(1-Clamp(d.X*6))*(1-Clamp(a.W+a.X*.8f));
            if(amount<.001f)return color;
            float moisture=Clamp(e.X+grain*.09f);
            float exposure=Clamp(e.Y+.18f*grain);
            float dry=Smooth(.08f,.8f,e.Z+.26f*grain);
            if(source.desert)
            {
                if(dry>.01f)color=Mix(color,Tex(3,t),amount*dry);
                if(moisture>.01f)color=Mix(color,Tex(1,t),amount*moisture*.9f);
                color+=amount*(new Vector3(28,23,13)*e.W+new Vector3(7,2,-5)*dry);
            }
            else if(source.snow)
            {
                float drift=Clamp(.52f+e.W-.42f*e.Z);
                color=Mix(color,Tex(0,t)+new Vector3(18,19,21),amount*drift);
                color+=amount*(new Vector3(19,21,24)*e.W+new Vector3(-14,-6,4)*moisture);
            }
            else
            {
                float green=Clamp(moisture+.42f*(1-dry));
                if(green>.01f)color=Mix(color,Tex(1,t),amount*green);
                if(dry>.01f)color=Mix(color,Tex(2,t),amount*dry*.79f);
                color+=amount*(new Vector3(-8,10,-3)*green+new Vector3(17,9,-5)*dry);
            }
            if(exposure>.035f)color=Mix(color,Tex(5,t),amount*exposure*.72f);
            return color;
        }
    }
}
#endif
