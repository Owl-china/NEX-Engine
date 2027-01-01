#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Rendering;

namespace Nex.Tests;

internal static class CliffArtTests
{
    static void CheckIceSheet(TestRunner t,CliffKit kit)
    {
        const int rise=CliffSurface.FaceRise;
        t.Equal(60,rise,"四级断面每级 15 像素");
        t.Check(CliffSurface.EncodeRise(42,56,0)==1 &&
            CliffSurface.EncodeRise(102,56,0)==61 &&
            CliffSurface.EncodeRise(147,56,3)==61,"断面高度按自身基面换算");
        const int w=100,h=126;
        var data=new byte[w*h];
        for(int i=9;i<w-12;i++)
        for(int j=6;j<105;j++)
        {
            int elevation=j<19?0:j<30?rise:Math.Max(0,rise-(j-30));
            data[j*w+i]=(byte)(1+elevation);
        }
        var profile=new System.Numerics.Vector4[w*h];
        CliffSurface.BuildSection(data,profile,w,h);
        t.Check(profile[19*w+31].Z==0 && profile[16*w+31].W<0 &&
            profile[22*w+31].W>0 && profile[60*w+31].Y==.5f &&
            profile[60*w+31].X>0 && profile[97*w+31].X<0,
            "后沿上下侧、直壁中段、崖脚与无样本区域分离");
        IceCrown Make(bool closed,bool raised=false)
        {
            var crown=new IceCrown(kit);
            for(int x=4;x<=12;x++)for(int y=9;y<=15;y++)
            {
                if(x!=4 && x!=12 && y!=9 && y!=15)continue;
                if(!closed && x==8 && y==9)continue;
                crown.Add(x,y,raised && y==9 ? 8:4);
            }
            return crown;
        }
        var open=Make(false);
        var broken=Make(true,true);
        var sheet=Make(true);
        t.Check(open.All.Count==0 && broken.All.Count==0 && sheet.All.Count==1,
            "坡口和错层不会封冻，闭环同高冰崖生成一块冰盖");
        var a=sheet.All[0];
        t.Check(a.Sample(-120,240)==1 && a.Sample(620,400)==0 &&
            a.Sample(-255,172.5f) is >0 and <1 && a.Intersects(-256,128,256,256) &&
            !a.Intersects(700,700,64,64),"负坐标冰盖内外、跨块边界与软过渡");
        var soil=new System.Numerics.Vector3(161,148,136);
        var first=CliffSurface.SnowBridge(soil,-21.25f,133.75f,1,1,true,.67f);
        t.Check(first!=soil && first.Z>first.X &&
            CliffSurface.SnowBridge(soil,-21.25f,133.75f,0,1,true,.67f)==soil &&
            first==CliffSurface.SnowBridge(soil,-21.25f,133.75f,1,1,true,.67f),
            "冰盖强度为零保留底色，往返取样一致");
        var sunny=PolarIce.Surface(1,.8f,1,.58f,0,0,0,0);
        var shaded=PolarIce.Surface(.3f,.08f,.78f,.1f,0,0,0,0);
        t.Check(shaded.X<sunny.X && shaded.Z-shaded.X>sunny.Z-sunny.X,"压实冰层保留蓝灰背光，雪冠保留亮部");
    }

    static void CheckProjection(TestRunner t,GraphicsQuality q,CliffKit city)
    {
        var original=CliffArt.Loaded;
        string? style=Environment.GetEnvironmentVariable("NEX_CLIFF_STYLE");
        string? master=Environment.GetEnvironmentVariable("NEX_CLIFF_V2");
        try
        {
            CliffArt.Loaded=new CliffArt {Style='D',Relief=24};
            Environment.SetEnvironmentVariable("NEX_CLIFF_V2",null);
            Environment.SetEnvironmentVariable("NEX_CLIFF_STYLE",null);
            var first=CliffArt.Begin(q,"sno");
            Environment.SetEnvironmentVariable("NEX_CLIFF_STYLE","b");
            var next=CliffArt.Begin(q,"sno");
            Environment.SetEnvironmentVariable("NEX_CLIFF_STYLE","0");
            t.Check(CliffArt.Begin(q,"sno")==null && first?.Style=='D' && next?.Style=='B' &&
                Math.Abs(next.Relief-.24f)<.0001f,"局内悬崖配置固定，启动选择优先，0 恢复原版");
            Environment.SetEnvironmentVariable("NEX_CLIFF_STYLE","C");
            Environment.SetEnvironmentVariable("NEX_CLIFF_V2","0");
            t.Check(CliffArt.Begin(q,"lun")==null,"总开关关闭时月球也回退");
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEX_CLIFF_STYLE",style);
            Environment.SetEnvironmentVariable("NEX_CLIFF_V2",master);
            CliffArt.Loaded=original;
        }
        bool stable=true;
        foreach(var tag in new[]{CliffTag.Wall,CliffTag.Wall|CliffTag.Bank,CliffTag.Wall|CliffTag.Ramp})
        for(int i=0;i<32;i++)
        {
            byte stamp=CliffSurface.EncodeMask(tag,i);
            stable&=(stamp&31)==i && CliffSurface.DecodeMask(stamp)==tag;
        }
        t.Check(stable,"多层驳岸保存基面、朝向和坡道类型");
        const int n=Shoreline.N;
        var right=CliffSurface.Apron(1);
        var left=CliffSurface.Apron(-1);
        t.Check(right[0].Water==0 && right[n*(n+1)].Water==1 && right[n].Water==0 &&
            Enumerable.Range(0,right.Length).All(k=>right[k].Equals(left[(k%(n+1))*(n+1)+k/(n+1)])),
            "斜驳岸的两种朝向共用镜像的三角水面");
        var palette=Nex.Engine.Formats.Palette.Load(new byte[768]);
        var urban=new UrbanSurface(palette,false,null,city);
        var road=urban.Mask("proad",0,0x02c1);
        var quay=urban.Mask("wcliff",0,0,5);
        t.Check(road.GetColor(9).Item3==193 && road.GetColor(9).Item1>=UrbanSurface.RouteTag &&
            quay.GetColor(9).Item3==197 && urban.Mask("wcliff",0,0,8).GetColor(9).Item3==200,
            "道路纹理坐标和墙体高程使用独立缓存键");
        const int width=96,height=118,k=16*width+12;
        var mask=new IsoTileSurface(width,height);
        var raw=mask.Pixels;
        raw[k*4]=UrbanSurface.RouteTag+1;raw[k*4+2]=193;raw[k*4+3]=255;
        mask.ZBuffer[k]=29;
        raw[k*4+4]=(byte)UrbanSurface.Kind.Coping;raw[k*4+6]=129;raw[k*4+7]=255;
        mask.ZBuffer[k+1]=77;
        raw[k*4+8]=(byte)UrbanSurface.Kind.Paving;raw[k*4+10]=193;raw[k*4+11]=255;
        mask.ZBuffer[k+2]=48;
        CliffSurface.RestoreWalls(mask,0);
        t.Check(raw[k*4]==UrbanSurface.RouteTag+1 && raw[k*4+4]==(byte)UrbanSurface.Kind.Coping &&
            raw[k*4+8]==(byte)UrbanSurface.Kind.Wall,"道路、背面压顶与立墙在同一片区互不覆盖");
        CliffSurface.AlignSlant(mask,6,48,1,1,0);
        t.Check(mask.ZBuffer[k]==29 && mask.ZBuffer[k+2]!=48,"修整斜墙不改变道路投影");
    }
    // Same grass and albedo on both levels. Move the plateau to the other
    // side of the screen to catch any lighting based only on image-space Y.
    static void CheckTerraces(TestRunner t,string missing)
    {
        const int pad=CliffKit.Border,width=83,height=128,stride=width+2*pad;
        foreach(var tier in new[]{QualityLevel.VeryLow,QualityLevel.Low,QualityLevel.Medium,QualityLevel.High,QualityLevel.Ultra})
        foreach(bool rear in new[]{false,true})
        {
            var q=GraphicsQuality.Resolve(tier,0,1904,1041);
            var kit=new CliffKit(new CliffArt{Debris=0},q,"tem",missing);
            int f=q.TerrainFactor,top=rear?54:33,bottom=rear?74:93;
            var input=new IsoTileSurface(stride,height+2*pad);
            var tags=new CliffTag[stride*input.Height];
            var pixels=new byte[width*height*f*f*4];
            for(int y=0;y<input.Height;y++)
            for(int x=0;x<stride;x++)
            {
                int i=y*stride+x,v=y-pad;
                bool body=v>=top && v<bottom;
                int rise=rear?(v<top?0:60):Math.Clamp(bottom-v,0,60);
                input.ZBuffer[i]=(short)(v+90+rise-14);
                input.Pixels[i*4]=input.Pixels[i*4+1]=input.Pixels[i*4+2]=115;
                input.Pixels[i*4+3]=255;
                tags[i]=body?CliffTag.Rock:CliffTag.Soil;
            }
            for(int p=0;p<pixels.Length;p+=4)
            {
                pixels[p]=91;pixels[p+1]=99;pixels[p+2]=62;pixels[p+3]=255;
            }
            var z=(short[])input.ZBuffer.Clone();
            CliffSurface.Paint(input,tags,pixels,-81,0,f,pad,kit,1,null,null);
            float Green(int y)
            {
                int v=0;
                for(int j=y*f;j<(y+5)*f;j++)
                for(int i=0;i<width*f;i++)v+=pixels[4*(j*width*f+i)+1];
                return v/(float)(width*5*f*f);
            }
            float upper=Green(rear?bottom+5:top-10),lower=Green(rear?top-10:bottom+5);
            t.Check(upper>lower+9 && upper>98 && lower<97,
                $"常温台地与崖脚按实测高度区分，缺图回退 {tier} 背崖={rear} 高{upper:F1} 低{lower:F1}");
            t.Check(z.SequenceEqual(input.ZBuffer) && Green(0)==99 && Green(height-5)==99,
                $"远处地色与原始深度保持不变 {tier} 背崖={rear}");
        }
    }

    public static void Run(TestRunner t)
    {
        var options=new CliffArt().Apply(UnitRules.ParseSections(
            "[CliffArt]\nStyle=c\nRelief=79\nShade=165\nMargins=-1\nDebris=67"));
        var changed=options.Apply(UnitRules.ParseSections("[CliffArt]\nStyle=D\nMargins=110\nDebris=abc"));
        t.Check(options.Style=='C' && options.Shade==150 && options.Margins==0 && changed.Style=='D' &&
            changed.Relief==79 && changed.Debris==67 && changed.Margins==110,"悬崖规则叠加、范围及坏值回退");
        t.Check(CliffArt.Choice("0",'B')=='0' && CliffArt.Choice(" A ",'C')=='A' &&
            CliffArt.Choice("Other",'D')=='D',"悬崖原版开关和单局选择");
        var legacy=options.Apply(UnitRules.ParseSections("[CliffArt]\nSolidContours=0"));
        t.Check(options.SolidContours && !legacy.SolidContours &&
            !legacy.Apply(UnitRules.ParseSections("[CliffArt]\nSolidContours=abc")).SolidContours &&
            legacy.Apply(UnitRules.ParseSections("[CliffArt]\nSolidContours=1")).SolidContours,
            "实体轮廓默认开启，支持逐层关闭、无效值回退和重新开启");
        var q=GraphicsQuality.Resolve(QualityLevel.Ultra,0,1920,1080);
        string missing=Path.Combine(AppContext.BaseDirectory,"cliff-test-without-assets");
        CliffKit Kit(string name,char style='A')=>new(new CliffArt{Style=style},q,name,missing);
        var snow=Kit("sno");var city=Kit("ubn");var moon=Kit("lun");
        t.Check(snow.Family("cliff")==CliffTag.Rock && snow.Family("clifx")==CliffTag.Ice &&
            snow.Family("rmpx")== (CliffTag.Ice|CliffTag.Ramp) &&
            snow.Family("crevas")== (CliffTag.Ice|CliffTag.Fissure) &&
            snow.Family("wclifx")== (CliffTag.Ice|CliffTag.Bank) &&
            moon.Family("crevas")== (CliffTag.Moon|CliffTag.Fissure) &&
            moon.Family("cliff")==CliffTag.Skip,"区分积雪岩壁、冰川、冰裂隙和月面断层");
        t.Check(city.Family("wclifx")== (CliffTag.Rock|CliffTag.Bank) &&
            city.Family("wclifa")== (CliffTag.Wall|CliffTag.Bank) &&
            city.Family("cliffc")==CliffTag.Wall && city.Family("proad")==0 &&
            city.Family("bridge")==0 && city.Family("w-a-").HasFlag(CliffTag.Cascade),
            "城市自然崖与挡墙、桥路和瀑布的分类");
        t.Check(snow.Classify(snow.Family("wclifx"),4,21,81)==0 &&
            snow.Classify(snow.Family("clifx"),226,239,249)==CliffTag.Soil &&
            city.Classify(city.Family("wcliff"),31,66,149)==CliffTag.Skip &&
            moon.Classify(moon.Family("crevas"),33,37,42)==moon.Family("crevas"),
            "雪顶、积水和裂谷保留原始覆盖关系");
        t.Check(snow.Stone(CliffTag.Ice)==null && city.Stone(CliffTag.Wall)==null &&
            moon.Stone(CliffTag.Moon)==null,"悬崖纹理缺失时使用程序材质");

        t.Check(new CliffTerrainRules().CliffSets.All(name=>CliffKit.Family(name)!=CliffTag.Skip) &&
            city.Family("mramx")==city.Family("rampx") && Kit("des").Family("mram")==Kit("des").Family("ramp"),
            "全部规则崖族及同形坡口可参与轮廓生成");
        CheckIceSheet(t,snow);
        CheckProjection(t,q,city);
        CheckTerraces(t,missing);
        const int x0=-37,y0=-23,w=68,h=44;
        bool intact=true;
        byte[] Paint(CliffKit kit,CliffTag face,int x,int y,int width,int height,int f,byte[]? faces=null)
        {
            const int pad=CliffKit.Border;
            int stride=width+2*pad;
            var src=new IsoTileSurface(stride,height+2*pad);
            var tags=new CliffTag[stride*src.Height];
            var relative=new byte[tags.Length];
            var rgba=new byte[width*height*4*f*f];
            for(int j=0;j<src.Height;j++)
            for(int i=0;i<stride;i++)
            {
                int wx=x+i-pad,wy=y+j-pad;
                int cut=Math.Abs(wx+8)/2-14;
                int k=j*stride+i;
                bool wall=wy>=cut && wy<cut+23+(wx/6)%2;
                tags[k]=wx is 11 or 12 ? CliffTag.Skip : wall?face:CliffTag.Soil;
                // A light vein and a material hole inside the vertical face.
                if(faces!=null && wx is >=-15 and <=-7 && wy is >=-4 and <=-2 &&
                    face is CliffTag.Rock or CliffTag.Ice)tags[k]=CliffTag.Soil;
                if(face is CliffTag.Rock or CliffTag.Ice && wx is not (11 or 12))
                    relative[k]=(byte)(1+Math.Clamp(3*(cut+21-wy),0,CliffSurface.FaceRise));
                src.ZBuffer[k]=(short)(wall?cut+60:wy);
                src.HeightBuffer[k]=wall?cut+46-wy:0;
                src.Pixels[4*k]=src.Pixels[4*k+1]=src.Pixels[4*k+2]=(byte)(70+((wx*5+wy*7)&63));
                src.Pixels[4*k+3]=255;
            }
            for(int j=0;j<height*f;j++)
            for(int i=0;i<width*f;i++)
            {
                int k=4*(j*width*f+i);
                rgba[k]=112;rgba[k+1]=104;rgba[k+2]=99;
                rgba[k+3]=(byte)(x+i/f==12 || kit.Lunar?0:255);
            }
            var depth=(short[])src.ZBuffer.Clone();
            var levels=src.HeightBuffer.ToArray();
            CliffSurface.Paint(src,tags,rgba,x,y,f,pad,kit,1,null,null,levels:relative,faces:faces);
            intact &= depth.SequenceEqual(src.ZBuffer) && levels.SequenceEqual(src.HeightBuffer);
            for(int j=0;j<height*f;j++)
            for(int i=0;i<width*f;i++)
            {
                if(x+i/f is not (11 or 12))continue;
                int k=4*(j*width*f+i);
                intact &= rgba[k]==112 && rgba[k+1]==104 && rgba[k+2]==99 &&
                    rgba[k+3]==(x+i/f==12 || kit.Lunar?0:255);
            }
            return rgba;
        }
        bool Continuous(CliffKit kit,CliffTag type,int f)
        {
            byte[] outline=CliffPixels.Allocate(w,h,true);
            var whole=Paint(kit,type,x0,y0,w,h,f,outline);
            if(!outline.Contains(CliffPixels.Face))return false;
            for(int j=0;j<h;j++)
                if(outline[j*w+11-x0]!=0 || outline[j*w+12-x0]!=0)return false;
            if(type is CliffTag.Rock or CliffTag.Ice && outline[(-3-y0)*w-10-x0]!=CliffPixels.Face)return false;
            if(!whole.Where((b,n)=>n%4==0).Any(v=>v!=112))return false;
            for(int a=0;a<2;a++)
            for(int b=0;b<2;b++)
            {
                int x=a*w/2,y=b*h/2;
                var quadrant=CliffPixels.Allocate(w/2,h/2,true);
                var part=Paint(kit,type,x0+x,y0+y,w/2,h/2,f,quadrant);
                for(int j=0;j<h/2;j++)
                    if(!quadrant.AsSpan(j*w/2,w/2).SequenceEqual(outline.AsSpan((y+j)*w+x,w/2)))return false;
                var localHeight=CliffPixels.Heights(quadrant,w*h/4);
                var wholeHeight=CliffPixels.Heights(outline,w*h);
                for(int j=0;j<h/2;j++)
                    if(!localHeight.Slice(j*w/2,w/2).SequenceEqual(wholeHeight.Slice((y+j)*w+x,w/2)))return false;
                int stride=4*(w/2)*f;
                for(int j=0;j<h*f/2;j++)
                    if(!part.AsSpan(j*stride,stride).SequenceEqual(
                        whole.AsSpan(4*((y*f+j)*w*f+x*f),stride)))return false;
            }
            byte[] other=CliffPixels.Allocate(w,h,true);
            Paint(kit,type,x0,y0,w,h,f==1?2:1,other);
            if(!outline.SequenceEqual(other))return false;
            return whole.SequenceEqual(Paint(kit,type,x0,y0,w,h,f,other));
        }
        for(int tier=1;tier<=5;tier++)
        {
            var quality=GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080);
            var kit=new CliffKit(new CliffArt{Style="ABCD"[(tier-1)%4]},quality,"tem",missing);
            t.Check(Continuous(kit,CliffTag.Rock,quality.TerrainFactor),"悬崖负坐标与四分块平移折返 "+tier);
        }
        foreach(char style in "ABCD")
        {
            var kit=Kit("urb",style);
            t.Check(Continuous(kit,CliffTag.Wall|CliffTag.Bank,2),"城市挡墙换向和拼缝 "+style);
        }
        t.Check(Continuous(snow,CliffTag.Ice,4) && Continuous(moon,CliffTag.Moon|CliffTag.Fissure,2),
            "冰川与月面边界拼缝和折返");
        t.Check(Continuous(Kit("des"),CliffTag.Rock,1) &&
            Continuous(snow,CliffTag.Ice|CliffTag.Fissure,1) &&
            Continuous(Kit("tem"),CliffTag.Rock|CliffTag.Bank|CliffTag.Fissure,2) &&
            Continuous(Kit("tem"),CliffTag.Rock|CliffTag.Bank|CliffTag.Cascade,1),
            "沙漠、冰裂隙、洞岸和瀑布岩岸的实体轮廓跨页且不依赖采样级别");
        foreach(int tier in new[]{1,5})
        {
            var quality=GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080);
            var natural=new CliffKit(new CliffArt(),quality,"tem");
            var disable=new CliffArt().Apply(UnitRules.ParseSections("[CliffArt]\nTemperate=0"));
            var muted=new CliffKit(disable,quality,"tem");
            int factor=quality.TerrainFactor;
            t.Check(Continuous(natural,CliffTag.Rock,factor) &&
                (natural.Projection(3)!=null)!=Paint(natural,CliffTag.Rock,x0,y0,w,h,factor).SequenceEqual(
                    Paint(muted,CliffTag.Rock,x0,y0,w,h,factor)),
                "温带强度开关、分块平移和折返 "+tier);
        }
        var tuning=new CliffArt().Apply(UnitRules.ParseSections(
            "[CliffArt]\nSandstone=125\nSnowLedges=40\nGlacier=-2\nTemperate=41"));
        t.Check(tuning.Sandstone==100 && tuning.SnowLedges==40 && tuning.Glacier==0 && tuning.Temperate==41,
            "四类自然悬崖分别限制在百分之零到一百");
        var defaults=new CliffArt();
        CliffArt Define(string value)=>defaults.Apply(UnitRules.ParseSections("[CliffArt]\nDefinition="+value));
        t.Check(defaults.Definition==100 && Define("-1").Definition==0 && Define("145").Definition==100 &&
            Define("abc").Definition==100 && Define("47").Definition==47,"崖体清晰度默认值、范围与无效值回退");
        // Measure adjacent luminance changes in the same synthetic scene.
        // Skip transparent pixels and never wrap across rows.
        static long EdgeEnergy(byte[] rgba,int stride)
        {
            int L(int i)=>26*rgba[i]+63*rgba[i+1]+11*rgba[i+2];
            long sum=0;
            for(int i=0;i<rgba.Length;i+=4)
            {
                if(rgba[i+3]==0)continue;
                if(i%stride!=0 && rgba[i-1]>0)sum+=Math.Abs(L(i)-L(i-4));
                if(i>=stride && rgba[i-stride+3]>0)sum+=Math.Abs(L(i)-L(i-stride));
            }
            return sum;
        }
        var previous=new CliffArt {Sandstone=0,SnowLedges=0,Glacier=0};
        byte[] Sample(CliffArt config,string climate,CliffTag tag) =>
            Paint(new CliffKit(config,q,climate,missing),tag,x0,y0,w,h,2);
        foreach(var (climate,tag,setting) in new[]{
            ("des",CliffTag.Rock,previous with { Sandstone=100 }),
            ("sno",CliffTag.Rock,previous with { SnowLedges=100 }),
            ("sno",CliffTag.Ice,previous with { Glacier=100 })})
        {
            var next=Sample(setting,climate,tag);
            var soft=Sample(Define("0"),climate,tag);
            var half=Sample(Define("50"),climate,tag);
            long low=EdgeEnergy(soft,w*2*4),full=EdgeEnergy(next,w*2*4);
            t.Check(full>low && !half.SequenceEqual(soft) && !half.SequenceEqual(next),
                "断面明暗分界与中间档 "+climate+tag);
            var off=setting.Apply(UnitRules.ParseSections("[CliffArt]\nModelStrength=0"));
            t.Check(Sample(off,climate,tag).SequenceEqual(Sample(off with { Definition=0 },climate,tag)),
                "关闭模型后清晰度不影响原有外观 "+climate+tag);
            t.Check(!next.SequenceEqual(Sample(off,climate,tag)) &&
                next.SequenceEqual(Sample(off.Apply(UnitRules.ParseSections("[CliffArt]\nModelStrength=130")),climate,tag)),
                "三维断面开关及上限 "+climate+tag);
            t.Check(!next.SequenceEqual(Sample(previous,climate,tag)) &&
                next.SequenceEqual(Sample(new CliffArt(),climate,tag)),"独立开关与缺图回退 "+climate+tag);
            foreach(var tier in new[]{1,2,3,4,5})
            {
                var quality=GraphicsQuality.Resolve((QualityLevel)tier,0,1920,1080);
                var kit=new CliffKit(setting,quality,climate,missing);
                t.Check(Continuous(kit,tag|CliffTag.Ramp,quality.TerrainFactor),
                    "坡口整块与四块拼接一致 "+climate+tag+tier);
                var live=new CliffKit(setting,quality,climate);
                var old=new CliffKit(setting with {FieldModels=false},quality,climate);
                int id=tag==CliffTag.Ice?2:climate=="des"?0:1;
                bool available=live.Projection(id)!=null;
                t.Check(Continuous(live,tag,quality.TerrainFactor),"带高度的崖体整块与四块拼接一致 "+climate+tag+tier);
                var a=Paint(live,tag,x0,y0,w,h,quality.TerrainFactor);
                var b=Paint(old,tag,x0,y0,w,h,quality.TerrainFactor);
                t.Check(available!=a.SequenceEqual(b) && Continuous(live,tag|CliffTag.Ramp,quality.TerrainFactor),
                    "实景模型逐类回退、坡口分块与折返 "+climate+tag+tier);
                if(tier is 1 or 5)
                {
                    var special=tag|(id==2?CliffTag.Fissure:CliffTag.Cascade);
                    t.Check(Paint(live,special,x0,y0,w,h,quality.TerrainFactor).SequenceEqual(
                        Paint(old,special,x0,y0,w,h,quality.TerrainFactor)),"特殊断面沿用原逻辑 "+climate+tag+tier);
                }
            }
        }
        foreach(var (climate,tag) in new[]{
            ("tem",CliffTag.Rock),("urb",CliffTag.Wall),("sno",CliffTag.Ice|CliffTag.Fissure),
            ("des",CliffTag.Bank|CliffTag.Cascade|CliffTag.Rock)})
            t.Check(Sample(previous,climate,tag).SequenceEqual(Sample(new CliffArt(),climate,tag)),
                "保持不相关地形 "+climate+tag);
        t.Check(Continuous(snow,CliffTag.Ice|CliffTag.Bank,2),"冰岸接缝和折返");
        t.Check(intact,"悬崖重制不改高度、深度、遮罩外的路面与透明水面");
        var variants="ABCD".Select(c=>Paint(Kit("tem",c),CliffTag.Rock,x0,y0,w,h,1)).ToArray();
        t.Check(Enumerable.Range(0,4).All(i=>variants.Skip(i+1).All(v=>!v.SequenceEqual(variants[i]))),
            "基础档缺图时四种节理仍可区分");
    }
}
#endif
