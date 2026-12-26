#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Nex.App;
using Nex.Engine.Formats;
using Nex.Engine.Rendering;

namespace Nex.Tests;

internal static class UrbanArtTests
{
    internal static void Run(TestRunner t)
    {
        t.Check(UrbanSurface.Setting(null)==UrbanDesign.Quay &&
            UrbanSurface.Setting("invalid")==UrbanDesign.Quay &&
            UrbanSurface.Setting("QUAY")==UrbanDesign.Quay &&
            new[]{"stone","quay","shower","garden"}.Select(UrbanSurface.Setting).Distinct().Count()==4,
            "默认老港砖石，四种城市外观分别可选");
        CheckQuayDepth(t);
        CheckDecks(t);
        CheckFamilies(t);
        CheckDistrict(t);
        CheckWallJoins(t);
        CheckRoads(t);
        CheckMaterials(t);
    }

    static void CheckDecks(TestRunner t)
    {
        // A literal, a back-reference and a run. A section of rows must decode to
        // exactly 512x512 bytes. Keep invalid and truncated packs out of the renderer.
        var small=new List<byte>();
        for(int i=0;i<32;i++)small.AddRange(new byte[]{9,0,0,32,129,24,0,1,254,252,31,255,128});
        var parsed=MapIni.Parse(System.Text.Encoding.ASCII.GetBytes("[OverlayPack]\n1="+
            Convert.ToBase64String(small.ToArray())+"\n[OverlayDataPack]\n1=A===\n"));
        var plane=UrbanCrossings.Plane(parsed.Get("OverlayPack"));
        t.Check(plane is {Length:262144} && plane[0]==24 && plane[3]==24 && plane[4]==255 && plane[^1]==255 &&
            UrbanCrossings.Plane(parsed.Get("OverlayDataPack"))==null && UrbanCrossings.Plane(null)==null,
            "高架图层按原块解包，缺层或损坏时保留现有地表");
        var a=new byte[512*512];var b=new byte[a.Length];
        int p=7*512+27;
        var heads=new Dictionary<int,int>{{p,4},{p+12,4},{p+18,4},{p+512*6,4}};
        var valid=new HashSet<int>();
        for(int i=1;i<=17;i++)if(i!=12){a[p+i]=24;valid.Add(p+i);}
        for(int i=1;i<=5;i++){int k=p+i*512;a[k]=25;b[k]=9;valid.Add(k);}
        var parts=UrbanCrossings.Sections(a,b,heads,valid);
        t.Check(parts.Count==4 && parts.Sum(d=>d.Cells)==21 &&
            parts.Count(d=>d.First)==2 && parts.Count(d=>d.Last)==2 && parts.Count(d=>d.PierAfter)==1 &&
            parts.All(d=>d.Cells<=7 && d.Level==4) &&
            parts.Any(d=>d.AlongX && d.X==28 && d.Y==6) &&
            parts.Any(d=>!d.AlongX && d.X==26 && d.Y==8),
            "两向桥面按三格宽原位投影，长桥有界，桥墩不重复设栏");
        b[p+3]=6;
        heads[p+512*6]=5;
        t.Check(UrbanCrossings.Sections(a,b,heads,valid).Sum(d=>d.Cells)==5,
            "缺段桥和高度不匹配的两岸不补桥");
        valid.Remove(p+13);
        t.Check(UrbanCrossings.Sections(a,b,heads,valid).Count==0,"不在地图之外补桥");
    }

    static void CheckQuayDepth(TestRunner t)
    {
        // (2,2) at level 0 and (4,4) at level 4 project onto the same diamond.
        foreach(float scale in new[]{1f,.625f})
        {
            var levels=new byte[64];
            var shore=new Shoreline(8,levels,new int[256]);
            var ground=new IsoTileSurface(144,144){OffsetX=13,OffsetY=9};
            int sx=(int)(62*scale)-ground.OffsetX,sy=(int)(90*scale)-ground.OffsetY;
            shore.ClipWater(ground,32,15,scale,2,2);
            t.Check(shore.Patch(2,2)==null,"无高岸的水格保留原网格 "+scale);
            ground.HeightBuffer[sy*ground.Width+sx]=60;
            shore.ClipWater(ground,32,15,scale,2,2);
            int v=(Shoreline.N+2)*Shoreline.N/2;
            var p=shore.Patch(2,2);
            t.Check(p!=null && p[v].Wall==1 && p[v].Water==0 && p[0].Wall==0 &&
                p[v].Weight==0 && p[v].Distance==0,
                "高处岸面仅遮挡对应的水面样点，保留原水深与潮线 "+scale);
            levels[4*8+4]=4;
            shore.ClipWater(ground,32,15,scale,4,4);
            t.Check(shore.Patch(4,4)==null,"同高程不误裁 "+scale);
        }
    }

    static void CheckFamilies(TestRunner t)
    {
        var plans=CivicPlan.All;
        t.Check(plans.Count==352 && CivicMesh.Streetscape.Keys.All(id=>!plans.ContainsKey(id)),
            "252 座地图建筑和 100 座新增建筑不含街具");
        bool shouldHide=Ra2Game.HiddenLight("marker",
            IniFile.ParseText("[MARKER]\nImage=GALITE\nInvisibleInGame=yes\n"),null,null);
        var source=IniFile.ParseText("[L]\nImage=GALITE\nInvisibleInGame=1\n");
        var show=IniFile.ParseText("[L]\nInvisibleInGame=no\n");
        var hide=IniFile.ParseText("[L]\nInvisibleInGame=true\n");
        t.Check(shouldHide && !Ra2Game.HiddenLight("L",source,show,null) &&
            Ra2Game.HiddenLight("L",source,show,hide) && !Ra2Game.HiddenLight("GALITE",null,null,null) &&
            !Ra2Game.HiddenLight("L",source,null,IniFile.ParseText("[L]\nImage=CAHOSP\n")),
            "光源占位服从主规则、本地与 Beta 覆盖，保留可见路灯和建筑");
        foreach(int count in new[]{2,3})
        {
            var row=Enumerable.Range(0,count).Select(i=>Ra2Game.SiteFinish(118+i*3,109,count,3,2)).ToArray();
            var col=Enumerable.Range(0,count).Select(i=>Ra2Game.SiteFinish(127,105+i*3,count,2,3)).ToArray();
            t.Check(row.Distinct().Count()==count && col.Distinct().Count()==count &&
                row[0]==Ra2Game.SiteFinish(118,109,count,3,2),
                "相邻街面用满外观且与观察顺序无关 "+count);
        }
        var lo=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1280,720);
        var hi=GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080);
        var streetNames=new[]{"CAMSC02","CAMSC03","CAMSC04","CAMSC05","CAMSC06","CAMSC11","CAMSC12A",
            "CAMISC06","CABARR01","CASIN03S","CASIN03E","CALIT01E","CAPOL01S"};
        var art=new HashSet<string>();
        foreach(string id in streetNames)
        {
            var prop=CivicMesh.Streetscape[id];
            var firstView=CivicMesh.Build(prop,lo);
            var detail=CivicMesh.Build(prop,hi);
            t.Check(prop.W==(id=="CAMISC06"?2:1) && prop.H==1 && !plans.ContainsKey(id) &&
                firstView.Pixels.Any(c=>c!=0) && detail.Pixels.Length==firstView.Pixels.Length*16 &&
                (firstView.W,firstView.H,firstView.X,firstView.Y)==(detail.W,detail.H,detail.X,detail.Y) &&
                art.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(detail.Pixels))),
                "原图小型街具独立、可见、跨档对齐 "+id);
        }
        foreach(string id in new[]{"CACHIG01","CALOND05","NXCV062","NXCV089"})
        {
            var p=plans[id];
            var a=CivicMesh.Build(p,lo);
            var b=CivicMesh.Build(p,hi);
            var winter=CivicMesh.Build(p,lo,CivicMesh.Climate.Snow);
            var dry=CivicMesh.Build(p,lo,CivicMesh.Climate.Arid);
            t.Check((a.X,a.Y,a.W,a.H)==(b.X,b.Y,b.W,b.H) && a.Pixels.Length*16==b.Pixels.Length &&
                a.Shadow.Length==0 && b.Shadow.Length==b.ShadowW*b.ShadowH*4 && b.Shadow.Any(x=>x>0),
                "档位不移动楼体与投影原点 "+id);
            t.Check((a.X,a.Y,a.W,a.H)==(winter.X,winter.Y,winter.W,winter.H) &&
                (a.X,a.Y,a.W,a.H)==(dry.X,dry.Y,dry.W,dry.H) &&
                !winter.Pixels.SequenceEqual(dry.Pixels) &&
                a.Pixels.SequenceEqual(CivicMesh.Build(p,lo).Pixels),"跨气候回到同一街区 "+id);
        }
        var first=CivicMesh.Build(plans["CACHIG01"],lo,finish:1);
        var next=CivicMesh.Build(plans["CACHIG01"],lo,finish:2);
        t.Check(!first.Pixels.SequenceEqual(next.Pixels) &&
            first.Pixels.SequenceEqual(CivicMesh.Build(plans["CACHIG01"],lo,finish:1).Pixels),
            "连排楼天窗和后退翼楼稳定");
    }

    static void CheckWallJoins(TestRunner t)
    {
        var q=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080);
        foreach(char part in "CDEF")
        {
            var img=CivicMesh.Build(CivicPlan.All["CARUS02"+part],q);
            int step=part is 'D' or 'F'?30:-30;
            int joined=0;
            for(int y=15;y<img.H;y++)for(int x=0;x<img.W;x++)
            {
                int other=x-step;
                if((uint)other<(uint)img.W && img.Pixels[4*(y*img.W+x)+3]>40 &&
                   img.Pixels[4*((y-15)*img.W+other)+3]>40)joined++;
            }
            t.Check(joined>24,"连续城墙在投影方向保持连接 "+part);
        }
    }

    static void CheckDistrict(TestRunner t)
    {
        var centers=Enumerable.Range(1,100).Select(UrbanDistrict.Selected).ToArray();
        bool exact=centers.Select((site,i)=>site.Building.Id==$"NXCV{i+1:000}").All(ok=>ok);
        var taken=new HashSet<(int,int)>();
        foreach(var p in UrbanDistrict.All)
            for(int x=p.X;x<p.X+p.Building.W;x++)
            for(int y=p.Y;y<p.Y+p.Building.H;y++)
            {
                exact &= taken.Add((x,y)) && p.Inside(x,y);
                exact &= Math.Abs(x-y)<UrbanDistrict.Size && x+y>=UrbanDistrict.Size-1 &&
                         x+y<=UrbanDistrict.Size*3-2;
            }
        t.Check(exact,"展区 100 个焦点、周边地块不重叠且在地图内");
        List<(int X,int Y,int Depth,string Type,bool Building)> Place(bool fine)
        {
            var list=new List<(int,int,int,string,bool)>();
            UrbanDistrict.Place(list,fine);
            return list;
        }
        var low=Place(false);
        var high=Place(true);
        t.Check(high.Count>low.Count && high.SequenceEqual(Place(true)) &&
            high.Where(s=>s.Type.StartsWith("NXCV")).SequenceEqual(low.Where(s=>s.Type.StartsWith("NXCV"))) &&
            high.Count(s=>s.Type.StartsWith("NXCV"))==100 &&
            low.All(s=>!s.Type.StartsWith("CIVICAR")) &&
            high.All(s=>s.Depth==s.X+s.Y && (CivicPlan.All.ContainsKey(s.Type) || !taken.Contains((s.X,s.Y)))),
            "进出展区顺序稳定，屋址不随可选布景密度变化");
    }

    static void CheckRoads(TestRunner t)
    {
        const int originX=4,originY=15,level=11;
        foreach(var (family,index,cols,rows) in new[]{
            ("proad",0,1,3),("proad",15,4,5),("proad",18,5,4),("proadc",13,3,1),
            ("droadj",8,3,3),("droadj",10,4,4),("droadc",14,2,2),
            ("droads",16,4,2),("droads",49,2,4),("rough",2,7,4),("pavefx",3,1,1),("pavfxb",0,1,1)})
        {
            ushort Phase(int i)=>UrbanSurface.RoadPhase(family,index,new MapTileEntry{
                X=(short)(originX+i%cols),Y=(short)(originY+i/cols),Level=level,SubTileIndex=(byte)i});
            ushort phase=Phase(0);
            bool consistent=phase!=0;
            for(int i=0;i<cols*rows;i++)
            {
                consistent &= phase==Phase(i);
                float Expected(int offset)=>15+30*offset;
                float u=30*originX-15*level+30*(i%cols);
                float v=30*originY-15*level+30*(i/cols);
                consistent &= Math.Abs(UrbanSurface.SectionPosition(u,phase&15)-Expected(i%cols))<.001f &&
                    Math.Abs(UrbanSurface.SectionPosition(v,(phase>>4)&15)-Expected(i/cols))<.001f;
            }
            t.Check(consistent,$"跨子格和奇数高程的道路相位 {family} {index+1}");
        }
        int Transition(string family,int tile,int y)
        {
            ushort p=UrbanSurface.RoadPhase(family,tile-1,new MapTileEntry());
            byte[] pixels=[(byte)(UrbanSurface.RouteTag+(p>>8)),0,(byte)p,255];
            byte original=pixels[0];
            int tag=UrbanSurface.TransitionTags(pixels,1,0,y)[0];
            return original==pixels[0]?tag:-1;
        }
        t.Check(Transition("pavefx",1,-6)>UrbanSurface.RouteTag &&
            Transition("pavefx",1,6)==(int)UrbanSurface.Kind.Lawn &&
            Transition("pavfxb",5,-6)==(int)UrbanSurface.Kind.Paving &&
            Transition("pavfxb",5,6)==(int)UrbanSurface.Kind.Brick &&
            Transition("pavfxc",1,-6)==(int)UrbanSurface.Kind.Brick &&
            Transition("pavfxc",1,6)==(int)UrbanSurface.Kind.Lawn,"斜街只占用转接瓦片的对应半边");
        t.Check(UrbanSurface.RoadPhase("water",0,new MapTileEntry())==0,"不把水面标记为路段");
        var surface=new UrbanSurface(Palette.Load(new byte[768]),false){Design=UrbanDesign.Quay};
        var route=UrbanSurface.RoadPhase("droadj",9,new MapTileEntry{X=1,Y=2,Level=3});
        byte[] Part(int left,int top,int size,GraphicsQuality q)
        {
            int pad=UrbanSurface.Pad;
            var mask=new IsoTileSurface(size+pad*2,size+pad*2);
            for(int y=0;y<mask.Height;y++)for(int x=0;x<mask.Width;x++)
            {
                int px=left+x-pad,py=top+y-pad,k=4*(y*mask.Width+x);
                mask.Pixels[k]=(byte)(px+2*py<67 ? UrbanSurface.RouteTag+(route>>8) :
                    px< -29?(int)UrbanSurface.Kind.Lawn:(int)UrbanSurface.Kind.Brick);
                mask.Pixels[k+2]=(byte)route;
                mask.Pixels[k+3]=255;
            }
            return surface.Render(mask,left,top,q.TerrainFactor,q);
        }
        foreach(var rank in new[]{QualityLevel.VeryLow,QualityLevel.Low,QualityLevel.Medium,
            QualityLevel.High,QualityLevel.Ultra})
        {
            var q=GraphicsQuality.Resolve(rank,0,1920,1080);
            const int size=16,ox=-46,oy=32;
            var whole=Part(ox,oy,size*2,q);
            int rows=size*q.TerrainFactor,stride=rows*4;
            bool ok=whole.Any(c=>c!=0);
            foreach(int i in new[]{0,3,1,2,0})
            {
                int x=i%2,y=i/2;
                var image=Part(ox+x*size,oy+y*size,size,q);
                for(int j=0;j<rows;j++)
                    ok &= whole.AsSpan(((j+y*rows)*2+x)*stride,stride).SequenceEqual(image.AsSpan(j*stride,stride));
            }
            t.Check(ok,"斜路、砖地和草坪在四个分块往返不露缝 "+rank);
        }
    }

    static void CheckMaterials(TestRunner t)
    {
        var missing=Path.Combine(Path.GetTempPath(),"nex-no-art-"+Guid.NewGuid().ToString("N"));
        var materials=new CivicMaterials(missing);
        var baseColor=new Vector3(81,77,66);
        t.Check(Enum.GetValues<CivicMaterials.Finish>().All(f=>!materials.Has(f) &&
            materials.Read(f,.4f,-.91f,2,baseColor)==baseColor) && CivicMesh.PortraitPlate(missing,'K')==null,
            "地表材质和专用楼体缺图时不阻断加载");
        bool fallback=CivicMesh.Portraits.Count==34;
        var low=GraphicsQuality.Resolve(QualityLevel.VeryLow,0,1920,1080);
        foreach(var (id,s) in CivicMesh.Portraits)
        {
            fallback &= s.Left>=0 && s.Top>=0 && s.Right<=1254 && s.Bottom<=1254 &&
                s.Right>s.Left && s.Bottom>s.Top && s.NativeWidth>0;
            var image=CivicMesh.Build(CivicPlan.All[id],low,usePortraits:false);
            fallback &= image.W>0 && image.H>0 && image.Pixels.Where((v,i)=>i%4==3).Any(a=>a!=0);
        }
        t.Check(fallback,"34 处专用外观均有独立的无图几何回退");
    }
}
#endif
