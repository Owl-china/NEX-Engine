#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class OceanMesh
{
    private const int MaxPoints=BatchSize*(Steps+1)*(Steps+1);
    private Task<(byte[] Reef,byte[] Grass,byte[] Cliff,float Ledge,byte[]? Rock)>? _seabedTask;
    private Texture? _reefArt,_grassArt,_cliffArt,_rockArt;
    private Task<byte[]>? _openingTask;
    private Texture? _openingArt;
    private Vector4[]? _iceVertices;
    private Vector4[] _iceLayer=>_iceVertices!;
    internal Texture? ShelfIce;
    private float _shoreIce;
    internal void EnableIce(bool on,float shoreIce=0)
    {
        _shoreIce=on?shoreIce:0;
        _iceVertices=on?new Vector4[MaxPoints]:null;
    }
    private readonly Vector4[] _openingLayer=new Vector4[MaxPoints];
    private readonly int[] _habitats=new int[MaxProjectionTiles];
    private readonly Vector4[] _groundLayer=new Vector4[MaxPoints];
    private WaterLink[]? _groundLinks;
    private readonly WaterOverlayVertex[] _groundPoints=new WaterOverlayVertex[MaxPoints];

    private float _seabedCover,_ledgeRequest,_ledge,_rockRequest;
    private const int RockLayer=32;
    private void PrepareSeabed()
    {
        if(_openingArt==null)_openingTask??=Task.Run(DeepOpeningArt.Build);
        var gardens=ShelfHabitats.Capture(OceanOptics.Config);
        float ledge=OceanOptics.Config.ReefMosaic*Saturate(gardens.Reefs);
        float rock=OceanOptics.Config.RockRelief;
        if((_reefArt!=null||_seabedTask!=null) && _seabedCover==gardens.Reefs &&
            _ledgeRequest==ledge && _rockRequest==rock)return;
        // Rules can be reloaded between matches on the same mesh.
        _seabedCover=gardens.Reefs;
        _ledgeRequest=ledge;
        if(_rockRequest!=rock) { _cliffArt?.Dispose(); _cliffArt=null; }
        _rockRequest=rock;
        ReleaseProjectionCache();
        _reefArt?.Dispose(); _reefArt=null;
        _grassArt?.Dispose(); _grassArt=null;
        _rockArt?.Dispose(); _rockArt=null;
        bool needCliff=_cliffArt==null;
        _seabedTask=Task.Run(()=>
        {
            var (reef,grass)=SeabedArt.Build();
            gardens.ExistingBeds(reef);
            var path=System.IO.Path.Combine(AppContext.BaseDirectory,"Assets","WeatherOcean","ReefLedge.dds");
            float mix=SeabedArt.BlendLedge(path,reef,grass,ledge);
            var shelf=SeabedArt.ShelfRock(rock);
            return (reef,grass,needCliff?BuildCliff(shelf,rock):Array.Empty<byte>(),mix,shelf);
        });
    }
    private void UploadSeabed()
    {
        if(_cachedSea!=Floor || _wallCache.Count>8192)
        {
            _wallCache.Clear();
            _cachedSea=Floor;
        }
        if(_reefArt!=null)return;
        PrepareSeabed();
        var (reef,grass,cliff,ledge,rock)=_seabedTask!.GetAwaiter().GetResult();
        _ledge=ledge;
        _reefArt=Texture.FromTiledPixels(SeabedArt.Width,SeabedArt.Height,reef);
        _grassArt=Texture.FromTiledPixels(SeabedArt.Width,SeabedArt.Height,grass);
        if(rock!=null) _rockArt=Texture.FromTiledPixels(SeabedArt.Width,SeabedArt.Height,rock);
        _cliffArt??=Texture.FromTiledPixels(CliffWidth,CliffHeight,cliff);
        _openingArt??=Texture.FromTiledPixels(DeepOpeningArt.Width,DeepOpeningArt.Height,
            _openingTask!.GetAwaiter().GetResult());
        _openingTask=null;
        _seabedTask=null;
    }

    private readonly record struct Habitat(int Flags,Vector2 NW,Vector2 N,Vector2 NE,Vector2 W,Vector2 C,
        Vector2 E,Vector2 SW,Vector2 S,Vector2 SE,Vector2[]? Cliff,DeepOpening? Opening,byte ReefEdges);
    private Habitat HabitatAt(int x,int y)
    {
        if(Floor==null)return default;
        int mask=0;
        var kind=Floor.KindAt(x,y);
        bool shallow=kind==WaterKind.Shallow;
        if(!shallow && kind!=WaterKind.Coastal || Floor[x,y].Pond)return default;
        // 石头与珊瑚共用一条顶点通道。浅水中的小石群独占自己的格子，两侧都向交界处渐隐。
        static bool Stone(Seabed bed)=>bed is Seabed.Rock or Seabed.Reef;
        bool rock=!shallow || Stone(Floor[x,y].Bed);
        bool Allowed(int a,int b)=>Floor.KindAt(a,b)==kind && !Floor[a,b].Pond &&
            (!shallow || Stone(Floor[a,b].Bed)==rock);
        float colonies=shallow && Floor.Bands.Allows(kind,Seabed.Coral) ? OceanOptics.Config.ReefCover : 0;
        Vector2 Cover(int a,int b)
        {
            if(!Allowed(a,b))return default;
            switch(Floor[a,b].Bed)
            {
                case Seabed.Rock or Seabed.Reef:
                    mask|=RockLayer;return Vector2.UnitX;
                case Seabed.Coral when shallow:
                    mask|=1;return Vector2.UnitX;
                case Seabed.Grass when shallow:
                    mask|=2;
                    // Mixed colonies are decoration, never new obstructions.
                    // Keep their coral component on the clipped reef plane.
                    if(colonies>0)
                    {
                        float living=Smooth((Floor[a,b].Depth(.5f,.5f)-1.5f)*.62f)*colonies;
                        if(living>0)
                        {
                            mask|=1;
                            return new Vector2(living,1);
                        }
                    }
                    return Vector2.UnitY;
                case Seabed.Trench when !shallow:mask|=4;break;
            }
            return default;
        }
        var nw=Cover(x-1,y-1);var n=Cover(x,y-1);var ne=Cover(x+1,y-1);
        var w=Cover(x-1,y);var c=Cover(x,y);var e=Cover(x+1,y);
        var sw=Cover(x-1,y+1);var s=Cover(x,y+1);var se=Cover(x+1,y+1);
        var cliff=(mask&4)==0 ? null : _wallCache.GetOrAdd((x,y),static (k,map)=>WallPatch(map,k.X,k.Y),Floor);
        var opening=Floor.OpeningAt(x,y);
        if(opening!=null)mask|=8;
        // Cache only the edges bordering other depth classes. Never submit a
        // coral patch on a wading tile, even when its neighbour is all reef.
        byte edges=0;
        if((mask&(3|RockLayer))!=0)
        {
            if(!Allowed(x-1,y))edges|=1;
            if(!Allowed(x+1,y))edges|=2;
            if(!Allowed(x,y-1))edges|=4;
            if(!Allowed(x,y+1))edges|=8;
            // At concave corners the diagonal dry cell touches two
            // shallow edges. Both sides must fade to the same endpoint.
            if((edges&5)==0 && !Allowed(x-1,y-1))edges|=16;
            if((edges&6)==0 && !Allowed(x+1,y-1))edges|=32;
            if((edges&9)==0 && !Allowed(x-1,y+1))edges|=64;
            if((edges&10)==0 && !Allowed(x+1,y+1))edges|=128;
        }
        return new(mask,nw,n,ne,w,c,e,sw,s,se,cliff,opening,edges);
    }

    private static Vector2 BedCover(in Habitat h,float u,float v)
    {
        bool left=u<.5f,top=v<.5f;
        float a=left?u+.5f:u-.5f,b=top?v+.5f:v-.5f;
        var m=Vector2.Lerp(left?h.W:h.C,left?h.C:h.E,a);
        return top?Vector2.Lerp(Vector2.Lerp(left?h.NW:h.N,left?h.N:h.NE,a),m,b)
            :Vector2.Lerp(m,Vector2.Lerp(left?h.SW:h.S,left?h.S:h.SE,a),b);
    }

    private void ApplyHabitat(in Habitat h,WaterKind kind,int vertex,int x,int y,float u,float v,float depth,
        float grain,float wave,float ripple,float time,float cap,float storm,ref uint color)
    {
        if(h.Cliff is {} cliff)
            ShadeTrench(cliff,vertex,x,y,u,v,depth,grain,wave,ripple,cap,storm,ref color);
        if(h.Opening is {} hole)
        {
            float dx=x/(float)Steps-hole.X,dy=y/(float)Steps-hole.Y;
            float scale=.35355339f/hole.Radius;
            float s=Saturate(.5f+scale*(dx-dy+.057f*ripple+.03f*grain));
            float t=Saturate(.5f+scale*(dx+dy+.07f*wave+.04f*grain));
            float size=hole.IsPit?1:1/3f;
            float tx=hole.IsPit?s:(s+hole.Kind-1)*size;
            float ty=hole.IsPit?t*.75f:.75f+.25f*t;
            float illumination=222+22*wave+10*grain;
            float transmission=_rockArt!=null ? _rockRequest*Smooth((depth-9)*.12f) : 0;
            float alpha=(1-Saturate(cap))*(.90f-.28f*storm)*(1-.19f*transmission);
            _openingLayer[vertex]=new(tx,ty,alpha,illumination);
        }
        if((h.Flags&(3|RockLayer))==0)return;
        bool stone=(h.Flags&RockLayer)!=0;
        // 格心插值，沿共边从同一对格心采样。静态颗粒打散边缘，折射只改变纹理坐标。
        bool left=u<.5f,top=v<.5f;
        var cover=BedCover(h,u,v);
        float light=(1-Saturate(cap))*(1-.32f*storm)*Smooth(depth);
        float relief=_ledge;
        float spur=relief>0 || stone ? (stone ? 1 : relief)*
            (.87f*grain+.72f*_bed[SeaWaves.Index(2*x+y,x-2*y)]+.55f*SampleShelf(ShelfBars,x,y)) : 0;
        float edge=.71f*grain+spur;
        float reef=Smooth(cover.X*(1.46f+edge+.52f*relief)-.13f+.045f*relief)*light;
        float clip=1;
        if(h.ReefEdges!=0)
        {
            float clearance=1;
            if((h.ReefEdges&1)!=0)clearance=u;
            if((h.ReefEdges&2)!=0)clearance=MathF.Min(clearance,1-u);
            if((h.ReefEdges&4)!=0)clearance=MathF.Min(clearance,v);
            if((h.ReefEdges&8)!=0)clearance=MathF.Min(clearance,1-v);
            if(h.ReefEdges>=16 && (h.ReefEdges&(top ? left?16:32 : left?64:128))!=0)
                clearance=MathF.Min(clearance,(left?u:1-u)+(top?v:1-v));
            clip=Smooth(clearance*MathF.Max(1.94f,3.75f+1.95f*grain+2.1f*spur)-.19f);
            reef*=clip;
        }
        // At the boundary use the clipped coverage, not the per-cell
        // classification: the same seagrass weight meets both sides.
        float fringe=relief*SampleShelf(ShelfRipples,x,y);
        float grass=Smooth(cover.Y*(1.39f+edge+.28f*relief+.47f*fringe)
            -.17f+.09f*relief)*light*clip*(1-.78f*reef);
        // Attenuate the deep end without moving the roots or the navigable boundary.
        float falloff=Smooth((depth-5.2f)*.18f)*relief;
        grass*=1-.21f*falloff;
        // 缺少岩石图时仍按同一遮罩留下基础岩影。
        reef*=stone ? (_rockArt==null ? .58f : _rockRequest)*(1-.42f*Smooth((depth-6)*.14f)) : 1-.48f*falloff;
        // Evaluate a second, slightly displaced footprint on the seaward
        // side. At a cell boundary this uses the same adjacent centre samples.
        // The shadow belongs to the bottom, independent of the moving wave.
        float shade=MathF.Max(reef*(stone ? 1 : relief),grass*relief);
        if(shade>0)
        {
            var source=BedCover(h,u-.32f,v-.17f);
            float shoulder=Smooth(source.X+.46f*source.Y+.23f*grain);
            float shadow=shade*(.41f+.59f*shoulder)*(1-Saturate(cap));
            float cast=.32f+(stone ? .40f*reef : .11f*grass*relief);
            float edgeLight=stone ? 38*reef*(cover.X-source.X) : 0;
            color=Pack((color&255)*(1-cast*shadow)+edgeLight,((color>>8)&255)*(1-cast*shadow)+edgeLight,
                (color>>16)*(1-.78f*cast*shadow)+.78f*edgeLight);
        }
        float sway=grass*(.035f*MathF.Sin(time*1.35f+.065f*x-.031f*y+grain)+.12f*fringe);
        float span=stone && kind==WaterKind.Shallow ? 6.6f : 10+1.85f*relief;
        float lens=1-.56f*relief;
        _groundLayer[vertex]=new Vector4(((x-y)/(float)Steps+(.18f*ripple+.13f*grain)*lens+sway)/span,
            ((x+y)/(float)Steps+(.15f*wave+.1f*grain)*lens)/span,reef,grass);
    }

    // 同一海面深度测试，保留白沫和舰艇尾迹。只提交有群落的格子。
    private void DrawSeabed(SpriteRenderer renderer, int batchStart, int count)
    {
        int active = 0;
        for (int k=0; k<count; k++) active |= _habitats[batchStart+k];
        if (active == 0) return;
        float reefOpacity=.61f+.21f*Saturate(_seabedCover)+.09f*_ledge;
        float grassOpacity=.85f+.13f*_ledge;
        // Stone below plants, openings and ice.
        for(int slotBit=0;slotBit<=(ShelfIce==null?4:5);slotBit++)
        {
            int bit=slotBit==0 ? RockLayer : 1<<(slotBit-1);
            if ((active & bit) == 0) continue;
            var texture=bit switch { RockLayer=>_rockArt,1=>_reefArt,2=>_grassArt,4=>_cliffArt,16=>ShelfIce,_=>Laboratory?.Karst()??_openingArt };
            if(texture==null)continue;
            bool linked=!_computed && renderer.CanLinkSea(_grid,_vertices,batchStart*_grid.VerticesPerTile,count,texture);
            if(linked) _groundLinks??=new WaterLink[MaxPoints];
            int points=0;
            for(int slot=0;slot<count;slot++)
            {
                if((_habitats[batchStart+slot]&bit)==0)continue;
                int first=slot*_grid.VerticesPerTile;
                int start = points;
                uint visible = 0;
                for(int j=first;j<first+_grid.VerticesPerTile;j++,points++)
                {
                    int source=batchStart*_grid.VerticesPerTile+j;
                    ref readonly var p=ref _vertices[source];
                    var layer=bit==16?_iceLayer[source]:bit==8?_openingLayer[source]:bit==4?_wallLayer[source]:_groundLayer[source];
                    float alpha=bit==RockLayer ? layer.Z : bit>=4?layer.Z:bit==1?layer.Z*reefOpacity:layer.W*grassOpacity;
                    float green=(p.Color>>8)&255;
                    uint value=bit==RockLayer ? Channel(171+.73f*green) :
                        bit>=4?Channel(layer.W):Channel(112+.96f*green+
                            _ledge*(18+.79f*MathF.Max(0,138-green)-.55f*MathF.Max(0,green-115)));
                    // 岸冰坐落在潮线上。覆盖率取自岸距，退潮时不随水膜一起消失。
                    uint opacity=Channel(alpha*(bit==16 && _shoreIce>0 ? 255u : p.Color>>24));
                    visible |= opacity;
                    uint rgba=value*0x10101u | (opacity<<24);
                    float scale=bit==2 ? 1+.57f*_ledge : bit==RockLayer ? 1.18f : 1;
                    float vScale=bit==2 ? 1+.87f*_ledge : scale;
                    if(linked) _groundLinks![points]=new((uint)j,layer.X*scale,layer.Y*vScale,rgba);
                    else _groundPoints[points]=new(p.X,p.Y,p.Z,layer.X*scale,layer.Y*vScale,rgba);
                }
                if (visible == 0) points = start;
            }
            if(points==0)continue;
            if(linked)
            {
                renderer.DrawLinkedSea(_grid,points/_grid.VerticesPerTile,_groundLinks!,texture!);
                continue;
            }
            renderer.DrawWaterOverlay(_grid,points/_grid.VerticesPerTile,_groundPoints,texture);
        }
    }
}
#endif
