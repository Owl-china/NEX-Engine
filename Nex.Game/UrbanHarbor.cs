#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    // Large surfaces keep a coherent coursing. The dirt in recesses responds to
    // the measured brightness of the stone and the distance from the street edge.
    static Vector3 HarborPaving(HarborAtlas atlas,float u,float v,float wear,float grime,float grain,
        float aa,int mip,bool brick)
    {
        int i=(int)Floor((u+15)/390),j=(int)Floor((v+15)/330);
        float lot=Hash(i+92,j-37),inv=Hash(i-7,j+23);
        float s=Wrap(u+15,390),t=Wrap(v+15,330);
        float joint=Min(Abs(s),Abs(t));
        float laid=Noise(u*.028f+4,v*.024f);
        float subsidence=Noise(u*.013f,v*.018f);
        float x=u+7+.40f*laid,y=v-21+subsidence*.74f;
        Vector3 c;
        if(brick)
            c=inv switch
            {
                < -.29f=>atlas.Piazza.At(x,y,mip),
                < .34f=>atlas.Bond.At(x,y,mip),
                _=>atlas.Clay.At(x,y,mip)
            };
        else
            c=lot switch
            {
                < -.21f=>atlas.Bow.At(x,y,mip),
                < .07f=>atlas.Setts.At(x,y,mip),
                < .35f=>atlas.Flags.At(x,y,mip),
                _=>atlas.Lime.At(x,y,mip)
            };
        // Aerial scan at a second, independent scale. Abrasion only lightens
        // the high points. The darker joints retain mineral dirt and water.
        float bed=brick?101:lot<.07f?122:135;
        float cavity=Smooth(3,-19,c.Y-bed);
        float exposure=atlas.Loam.At(.93f*v-.36f*u,.93f*u+.36f*v,mip).Y-102;
        float oxide=atlas.Patina.At(x*.66f,y*.66f,mip).Y-90;
        float dark=Smooth(.21f,.56f,-subsidence-.021f*oxide-.008f*exposure+.37f*grime);
        c+=new Vector3(exposure*.43f+oxide*.14f+grain*.30f+laid*6+wear*8);
        c+=new Vector3(brick?3:5,5,5)*((1-cavity)*Smooth(-.29f,.36f,exposure*.014f+laid));
        c-=new Vector3(22,18,17)*(dark*(.60f+cavity*.86f));
        c-=new Vector3(7,8,9)*(grime*(.51f+cavity));
        if(dark>.36f && cavity>.09f)
        {
            float moss=Smooth(-.34f,.32f,Noise(x*.39f,y*.36f)+.05f*grain);
            c=Vector3.Lerp(c,new Vector3(59,64,40),.38f*dark*cavity*moss);
        }
        if(joint<2.6f)
        {
            float a=Abs(s)<Abs(t)?v:u;
            float b=Abs(s)<Abs(t)?s:t;
            var border=atlas.Coursing.At(a,b+4,mip);
            float width=brick?1.54f:1.16f;
            border*=brick?new Vector3(.96f,.88f,.80f):new Vector3(1.04f,1.05f,1.06f);
            c=Vector3.Lerp(c,border,Stripe(joint,width,aa)*.84f);
            c+=new Vector3(Stripe(joint-width-.29f,.15f,aa)*14-Stripe(joint-width,.11f,aa)*27);
        }
        return Ironwork(c,u,v,grain*.62f,aa,brick);
    }

    static Vector3 Ironwork(Vector3 c,float u,float v,float grain,float aa,bool brick)
    {
        // Valve boxes and cast covers sit off the geometric centre of the footpath.
        int i=(int)Floor((u+36)/82),j=(int)Floor((v+12)/67);
        float p=Hash(i,j);
        if(p<(brick?.28f:.025f))return c;
        float x=u-82*i-p*33+2;
        if(Abs(x)>5)return c;
        float y=v-67*j-19-Hash(j+21,i-3)*47;
        if(Abs(y)>5)return c;
        bool box=p>.36f;
        float r=box?Max(Abs(x)*.89f,Abs(y)*1.27f):Sqrt(x*x+y*y);
        float cut=Max(Stripe(Wrap(x+y,1.06f),.104f,aa),Stripe(Wrap(x-y,1.06f),.104f,aa));
        float rim=Stripe(r-2.52f,.134f,aa),bedding=Stripe(r-3.18f,.27f,aa);
        c-=new Vector3(21*bedding+22*Smooth(4.3f,2.1f,r));
        var metal=new Vector3(65,61,54)+new Vector3(cut*26+grain+rim*41-Stripe(r-2.24f,.15f,aa)*29);
        metal+=new Vector3(Stripe(r-.58f,.13f,aa)*22+Stripe(y+.85f,.63f,aa)*9);
        return Vector3.Lerp(c,metal,Stripe(r,2.87f,aa));
    }


    static Vector3 HarborCommons(HarborAtlas atlas,TemperateHd.ParkSampler bank,Kind id,int x,int y,
        float u,float v,Vector3 src,float wear,float edge,float grain,float aa,Vector4 ground)
    {
        int mip=aa>=1?2:aa>=.5f?1:0;
        // The aerial photograph determines which part of the verge is bare.
        // Use mostly one surface at any point, retaining its actual grain instead
        // of averaging every source into a featureless green wash.
        float patch=Noise(u/32f+3.7f,v/35f);
        float grit=Noise(u*.49f,v*.53f);
        float mix=(u+v)*.00291f+(u-v)*.00172f+wear*.72f;
        float drift=Noise(u*.016f+3,v*.018f-1);
        float s=u+.85f*patch,t=v+1.3f*drift;
        var pasture=atlas.Pasture.At(.6f*s-.8f*t,.8f*s+.6f*t,mip);
        var middle=atlas.Loam.At(-v+15,u+26,mip);
        var turf=atlas.Sward.At(u+11,v+33,mip);
        var leaf=atlas.Leaves.At(.6f*u-.8f*v,.8f*u+.6f*v,mip);
        float canopy=(pasture.Y-80)*.018f+(middle.Y-102)*.009f;
        float growth=drift*.59f+patch*.34f+wear*.33f+canopy;
        float thickness=Smooth(.16f,-.23f,growth+grit*.32f-ground.Z*.38f);
        var lawn=Vector3.Lerp(turf,leaf,thickness);
        var meadow=bank.At(thickness>.52f?1:0,x,y,mix,new(79,90,51));
        var c=Vector3.Lerp(lawn,pasture,.24f+.48f*Smooth(-.10f,.36f,patch+drift*.5f));
        c=Neutral(Vector3.Lerp(c,meadow,.18f),.83f);
        float drought=Smooth(.03f,.52f,growth+grit*.36f);
        c+=new Vector3(14,8,2)*drought+new Vector3(patch*12+wear*8+grain*.39f);
        c+=new Vector3(1,5,4)*thickness;
        if(id==Kind.Field)
        {
            float paint=Smooth(92,175,src.Z)*Smooth(15,65,src.Y-100);
            c=Vector3.Lerp(c,src*.87f+new Vector3(7,3,2),paint);
            if(src.Y-src.X<3 && src.Z<100)c=Vector3.Lerp(c,src,.56f);
            return c;
        }
        float trampled=Smooth(.08f,.51f,patch+wear*.43f+grit*.34f);
        float baseDirt=Sat(ground.X+ground.Z*.105f);
        float scatter=grit*.21f+.009f*grain+(middle.X-116)*.005f;
        float bare=Smooth(.22f,.63f,baseDirt+scatter);
        bare=Max(bare,Smooth(.35f,.75f,growth+scatter+edge*.14f)*.77f);
        if(bare>.01f || ground.Y>.023f)
        {
            var cobble=atlas.Scree.At(u,v,mip);
            if(bare>.01f)
            {
                var gravel=atlas.Verge.At(u+growth*.34f,v,mip);
                var earth=atlas.Soil.At(v-3,-u+20,mip);
                var material=Vector3.Lerp(earth,middle,.26f+.58f*trampled);
                var dust=Vector3.Lerp(material,cobble,.19f+.2f*ground.Z);
                var dirt=dust+new Vector3(grain*.33f+wear*7+grit*4-3);
                float fringe=Smooth(.04f,.46f,bare)*Smooth(1.01f,.55f,bare);
                dirt=Vector3.Lerp(dirt,gravel,fringe*.84f);
                c=Vector3.Lerp(c,dirt,bare);
            }
            if(ground.Y>.023f)
            {
                float coast=Smooth(.12f,.94f,ground.Y+growth*.16f+grit*.27f+grain*.011f);
                var beach=bank.At(3,x,y,mix,new(178,155,117))*.39f+
                    (cobble+new Vector3(43,38,26))*.61f+new Vector3(grain*.41f+wear*11);
                c=Vector3.Lerp(c,beach,coast);
            }
        }
        if(id==Kind.Beach && ground.X>.012f)
        {
            float pit=Smooth(.02f,.51f,ground.X+grain*.007f+grit*.09f);
            var compost=atlas.Litter.At(u,v,mip)*.54f+atlas.Soil.At(u,-v,mip)*.37f;
            c=Vector3.Lerp(c,compost,pit*.87f);
        }
        if(id==Kind.Dirt)
        {
            float track=Smooth(.18f,.51f,ground.X+grit*.11f);
            float roll=Smooth(6,26,src.X-src.Y);
            var rut=atlas.Soil.At(v,u,mip)+new Vector3(5,1,-5);
            c=Vector3.Lerp(c,rut,track*.71f);
            c-=new Vector3(track*roll*13);
        }
        return c+new Vector3(ground.W-edge*8);
    }

    static Vector3 HarborEdge(HarborAtlas atlas,Vector3 c,Kind id,float depth,float course,float wear,
        float grain,float aa,float u,float v,int mip,bool cut,float grassEdge)
    {
        if(depth>=4)return c;
        float chips=Noise(u*.52f,v*.51f)+grain*.022f;
        if(Natural(id))
        {
            var soil=atlas.Verge.At(u,v,mip)*new Vector3(.83f,.79f,.76f);
            float damp=Noise(u*.105f+13,v*.093f+41);
            float encroach=Smooth(2.56f,.05f,depth+chips*.72f-damp)*Smooth(-.25f,.3f,wear+chips+damp*.56f);
            float grass=Smooth(3.92f,.21f,depth)*Smooth(-.21f,.47f,-wear+chips*.53f);
            c=Vector3.Lerp(c,soil,encroach)-new Vector3(Smooth(2.3f,-.32f,depth)*17);
            if(grass>.001f)c=Vector3.Lerp(c,atlas.Leaves.At(u+.3f,v+2,mip)*.83f,grass*.84f);
            if(cut && depth<aa*.64f)
            {
                var lip=atlas.Flags.At(u+.46f,v+13,mip)+new Vector3(chips*14+grain+wear*12-12);
                c=Vector3.Lerp(c,lip,Sat(.5f-(depth-chips*.06f)/aa));
                c-=new Vector3(Stripe(depth,.14f,aa)*33);
            }
            return c;
        }
        if(id is not (Kind.Brick or Kind.Paving))return c;
        bool brick=id==Kind.Brick;
        var stone=atlas.Flags.At(u+.46f,v+13,mip);
        float width=brick?1.36f:1.16f;
        float x=depth+chips*(cut?.103f:.19f);
        float slit=Stripe(Wrap(course,brick?3.36f:6.31f),.12f,aa);
        stone*=brick?new Vector3(.83f,.78f,.73f):new Vector3(1.02f,1.01f,.99f);
        stone+=new Vector3(chips*14+grain+wear*12-slit*35+Stripe(x-.48f,.14f,aa)*23);
        c=Vector3.Lerp(c,stone,Sat(.5f+(width-x)/aa));
        if(cut && depth<.55f*aa)
        {
            var under=atlas.Shingle.At(u,v,mip)*new Vector3(.64f,.65f,.57f);
            c=Vector3.Lerp(under,c,Sat(.5f+x/aa));
        }
        c-=new Vector3(Stripe(x,.14f,aa)*41+Stripe(x-width,.14f,aa)*29+Smooth(3.2f,.85f,depth)*7);
        if(grassEdge<=0)return c;
        // The same drainage pattern continues across the border on the grass
        // and stone sides. Exclude quay walls, sand and adjacent paving.
        float wet=Noise(u*.105f+13,v*.093f+41);
        float stain=Smooth(-.06f,.41f,wet+chips*.23f+wear*.34f)*grassEdge;
        if(stain>0)
        {
            float dirt=Smooth(3.66f,.31f,depth-chips*1.07f)*stain;
            c-=new Vector3(23,20,16)*dirt;
            float creep=Smooth(.14f,.52f,wet+chips*.68f+.017f*grain-depth*.125f);
            if(creep>0)
            {
                var spill=atlas.Leaves.At(u+.3f,v+2,mip)*.83f;
                c=Vector3.Lerp(c,spill,creep*dirt);
            }
        }
        return c;
    }
}
#endif
