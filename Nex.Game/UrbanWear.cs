#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class UrbanSurface
{
    static Vector3 HarborAsphalt(HarborAtlas atlas,float u,float v,float wear,float dust,float grain,
        float aa,int mip,bool lot)
    {
        // Survey, oxidised binder and fine aggregate are at different scales and
        // orientations. The mineral surface stays registered through junctions.
        var aerial=atlas.Quay.At(u+16,v-53,mip);
        var aggregate=atlas.Tar.At(u*.8f+v*.6f,v*.8f-u*.6f,mip);
        var oxide=atlas.Oxide.At(v*.86f-u*.51f,u*.86f+v*.51f,mip);
        float age=Noise(u*.018f+17,v*.015f-9);
        float patina=Sat(.37f+age*.49f+wear*.32f+dust*.33f+(lot?.12f:0));
        var c=Vector3.Lerp(aerial,oxide,patina*.62f);
        c+=(aggregate-new Vector3(83,83,79))*.59f+new Vector3(grain*.30f+wear*11+age*8);
        float cut=Noise(v*.59f,u*.51f)+grain*.021f;
        float chip=Noise(u*.24f,v*.18f);
        float closed=Smooth(76,50,oxide.Y);
        if(dust>.13f || lot)
        {
            float erosion=Smooth(.16f,.51f,age*.64f+chip*.46f+cut*.27f-wear*.38f+closed*.23f);
            if(erosion>.001f)
            {
                c=Vector3.Lerp(c,atlas.Repair.At(u,v,mip),erosion*(lot?.58f:dust));
                c-=new Vector3(erosion*6*patina);
            }
        }
        // Saw cuts and unequal overlays. Their edges weather more quickly than
        // the patch itself. Long crown seams are interrupted by the newer asphalt.
        int row=(int)Floor((v+13)/85),col=(int)Floor((u+37)/118);
        float id=Hash(row-85,col+7);
        if(id>-.015f)
        {
            float x=u-col*118-18+id*29;
            float y=v-row*85-28-Hash(col-11,row+9)*27;
            if(id>.34f)(x,y)=(y,x);
            float a=Abs(x)-(id>.34f?19:13+id*50),b=Abs(y+.017f*x*id)-(id>.32f?3.4f:9.9f);
            float d=Max(a,b)+.86f*chip+.34f*cut+.044f*grain;
            if(d<2.4f)
            {
                var patch=atlas.Tar.At(v+id*67,-u+12,mip);
                patch+=new Vector3((id<.14f?5:-21)+wear*9+grain*.54f);
                float mask=Smooth(.23f+aa*.5f,-.23f-aa*.5f,d);
                c=Vector3.Lerp(c,patch,mask*.80f);
                float crack=Stripe(d,.205f+.12f*cut,aa);
                c-=new Vector3(crack*(17+13*patina)+Smooth(1.7f,0,Abs(d))*4-Stripe(d-.46f,.19f,aa)*9);
            }
        }
        // A crack follows a weak layer in the asphalt, with short secondary
        // breaks in the more oxidised areas. Keep it below the paint layer.
        float weather=Smooth(.18f,.44f,-age*.60f+wear*.70f+closed*.15f);
        if(weather>0)
        {
            float fault=Noise(u*.026f-2.4f,v*.029f+6.7f);
            if(Abs(fault)<.16f)
            {
                float crack=fault*38+chip*1.67f+cut*.62f;
                float broken=Stripe(crack,.23f+.14f*patina,aa);
                c-=new Vector3((broken*28+Smooth(.9f,.2f,Abs(crack))*6)*weather);
            }
        }
        float dx=Wrap(u+39,151),dy=Wrap(v-36,189);
        if(Abs(dx)<6 && Abs(dy)<6)
        {
            float r=Sqrt(dx*dx+dy*dy);
            c+=new Vector3(Stripe(r-2.86f,.32f,aa)*10-Smooth(4.2f,1.9f,r)*14);
            float rib=Max(Stripe(Wrap(dx+dy,.97f),.11f,aa),Stripe(Wrap(dx-dy,.97f),.11f,aa));
            var cover=new Vector3(49,47,42)+new Vector3(grain+rib*22+wear*13
                -Stripe(r-2.24f,.18f,aa)*28+Stripe(r-1.97f,.11f,aa)*40);
            c=Vector3.Lerp(c,cover,Stripe(r,2.51f,aa));
        }
        return c;
    }

    // Longitudinal tyre contact is tied to the existing lane geometry. t is
    // the signed transverse offset from a lane centre, not a screen-space stripe.
    static Vector3 WheelPath(HarborAtlas atlas,Vector3 c,float u,float v,float along,
        float d,bool narrow,bool bend,float strength,float wear,float grain,int mip)
    {
        if(strength<.01f || d<0)return c;
        float t=Wrap(d-(narrow?7.42f:9.125f),narrow?14.84f:18.25f);
        float guide=Noise(u*.011f+23,v*.014f+6);
        t+=guide*2.18f+wear*.53f;
        float spacing=narrow?3.73f:4.12f;
        float r=Abs(Abs(t)-spacing);
        float drift=Noise(u*.049f,v*.046f);
        float wheel=Smooth(3.6f+drift,0,r);
        float tread=wheel>0?atlas.Tread.At(along*.88f,t*1.92f+18,mip).Y-87:0;
        float fine=Smooth(1.31f+drift,.12f,r);
        float shoulder=Smooth(4.9f,8.6f,Abs(t));
        float glaze=Sat(.45f+wear*.65f+guide*.33f-grain*.009f+(bend?.11f:0));
        float compression=(wheel*9+fine*5)*glaze;
        float loose=(2.5f+3*drift)*shoulder;
        float fleck=Smooth(.33f,.49f,drift+guide*.33f)*fine;
        c+=new Vector3(strength*(loose-compression+wheel*(tread*.26f+1.2f)-fleck*6));
        return c+new Vector3(3,2,-1)*(strength*shoulder);
    }

    static float OldPaint(float u,float v,float wear,float grain,float aa,float fade)
    {
        float grit=Noise(u*1.62f,v*1.53f);
        float scrape=Noise(u*.27f,v*.35f);
        float age=Noise(v*.036f+81,u*.057f-17);
        float flake=grit*.79f+scrape*.73f+age*.62f+grain*.029f+wear*.37f;
        float strength=Smooth(-.39f,-.09f,flake);
        return Sat(.62f+scrape*.22f+grit*.24f+age*.19f+grain*.011f+wear*.18f)
            *float.Lerp(.19f+.20f*aa,1,strength)*fade;
    }

    static Vector3 RecoveredPaint(Vector3 c,float yellow,float white,float fade,float grain)
    {
        // A faded mineral paint takes on the tones of the aggregate underneath.
        float pore=Sat((c.Y-46)*.015f);
        var grit=new Vector3((c.Y-78)*.42f+grain*.94f);
        if(yellow>0)c=Vector3.Lerp(c,new Vector3(215,169,88)+grit,yellow*fade*(.86f+.22f*pore));
        if(white>0)c=Vector3.Lerp(c,new Vector3(211,207,189)+grit,white*fade*(.83f+.23f*pore));
        return c;
    }


    static Vector3 SlotDrain(Vector3 c,float transverse,float along,float grain,float aa,float u,float v)
    {
        float x=Wrap(along-18,103.1f);
        if(Abs(x)>9.8f || transverse>5.9f)return c;
        float y=transverse-1.33f;
        float blockage=Noise(u*.34f,v*.43f)+grain*.021f;
        float stain=Smooth(1.32f,.12f,x*x*.011f+y*y*.05f+blockage*.42f);
        c-=new Vector3(22,20,16)*stain;
        if(Abs(y)>1.89f || Abs(x)>3.8f)return c;
        float d=Max(Abs(x)-3.21f,Abs(y)-1.02f);
        float iron=Stripe(Wrap(x,.77f),.114f,aa);
        var grate=new Vector3(28,28,25)+new Vector3(iron*40+grain+Stripe(d+.17f,.16f,aa)*52);
        float leaf=Smooth(.14f,.49f,blockage)*Smooth(0,1.1f,-y);
        grate=Vector3.Lerp(grate,new Vector3(115,93,55),leaf*.91f);
        c+=new Vector3(Stripe(d-.21f,.15f,aa)*14-Stripe(d,.25f,aa)*33);
        return Vector3.Lerp(c,grate,Sat(.5f-d/aa));
    }

    static Vector3 HarborKerb(HarborAtlas atlas,Vector3 c,float delta,float along,float u,float v,
        float wear,float grain,float aa,int mip,bool drain,float facing=0)
    {
        if(delta< -6.2f)return c;
        float edge=Noise(u*.099f,v*.087f);
        float chip=Noise(u*.52f,v*.67f)+grain*.018f;
        float cross=delta+.14f*chip+.21f*edge;
        float joints=Wrap(along+.13f*chip,5.72f);
        float divide=Stripe(joints,.114f,aa);
        float shade=Sat(.50f-facing*.72f);
        if(cross<.62f)
        {
            float drift=Noise(u*.26f,v*.22f);
            float grit=Smooth(-5.96f,-.32f,cross+edge*1.7f+chip*.84f);
            float loose=Smooth(-.28f,.41f,drift+chip*.53f-delta*.018f-wear*.65f);
            var rubbish=atlas.Litter.At(u,v,mip);
            float grout=Stripe(cross+2.41f,.138f,aa);
            var gutter=atlas.Flags.At(u*.67f,v*.67f,mip)*.72f+new Vector3(12*wear+grain*.42f+chip*9);
            gutter-=new Vector3(divide*19+grout*24);
            var silt=atlas.Verge.At(v,-u,mip);
            c=Vector3.Lerp(c,silt,.41f*grit*loose);
            c=Vector3.Lerp(c,gutter,Sat((cross+2.41f)/aa+.5f)*.76f);
            c=Vector3.Lerp(c,rubbish,grit*loose*.82f);
            c-=new Vector3(grout*18+Smooth(-2.15f,0,cross)*(22+27*shade)+Stripe(cross+.13f,.20f,aa)*15);
            if(drain && delta<.2f)c=SlotDrain(c,-cross,along,grain,aa,u,v);
        }
        if(cross< -aa*.52f)return c;
        var path=HarborPaving(atlas,u,v,wear,1-Smooth(.6f,4,delta),grain,aa,mip,false);
        float n=Hash((int)Floor((along+2.86f)/5.72f),31);
        float width=1.24f+.16f*chip+.27f*n;
        if(cross<4.85f)
        {
            var edgeStone=atlas.Flags.At(u+.37f,v+13,mip)+new Vector3(17,17,17);
            edgeStone+=new Vector3(grain*.51f+chip*13+wear*11+n*18-divide*53);
            edgeStone-=new Vector3(Smooth(.64f,.12f,cross)*(25+shade*53)-Stripe(cross-.59f,.14f,aa)*(31-shade*12));
            float gap=Stripe(cross-width,.16f,aa);
            path=Vector3.Lerp(path,edgeStone,Sat((width-cross)/aa+.5f));
            path-=new Vector3(gap*35+Smooth(3.6f,1.62f,cross)*5);
            float grime=Smooth(3.76f,1.12f,cross)*Smooth(.17f,.42f,edge+chip*.53f-wear*.43f);
            if(grime>0 && cross>1)
            {
                var moss=atlas.Moss.At(v,u,mip);
                var tint=Vector3.Lerp(new Vector3(58,65,40),moss,Sat((moss.X-81)*.032f));
                path=Vector3.Lerp(path,tint,grime*.69f);
            }
        }
        return Vector3.Lerp(c,path,Sat(cross/aa+.5f));
    }

    static Vector3 BayWear(HarborAtlas atlas,Vector3 c,float u,float v,float mid,
        float row,float entrance,float grain,float wear,int mip,float usage,float dx,float dy)
    {
        // Stable bay-centred offsets: only some used spaces have a leak, and
        // reversing into the space puts it under the other end of the vehicle.
        float band=Smooth(20.2f,12,row)*Smooth(.53f,3.15f,row);
        float rim=Smooth(3.46f,.42f,Abs(Abs(mid+dx*1.4f)-3.87f));
        float stain=Noise(u*.082f,v*.116f)+grain*.014f;
        c-=new Vector3(10,10,9)*rim*band*(.40f-.16f*wear)*(.21f+.79f*usage);
        float leaked=Smooth(.23f,.89f,usage-dx*.54f+dy*.35f+wear*.36f);
        if(leaked>0 && band>0)
        {
            float pan=mid+wear*1.32f+dx*3.53f;
            float cross=row-(dy<-.18f?15.15f:5.12f)-3.37f*dy-2.23f*stain;
            float drip=Noise(u*.63f,v*.58f)+grain*.019f;
            float oil=Smooth(1.16f,.06f,pan*pan*(.13f+dy*.064f)+cross*cross*.083f+.71f*stain+.43f*drip);
            c-=new Vector3(26,24,20)*(oil*leaked*band*(.61f+.68f*Smooth(.36f,-.21f,drip)));
        }
        c+=new Vector3(7,6,4)*Smooth(2.3f,.4f,row);
        if(row<3.5f && entrance>20)
        {
            float dirt=Smooth(3.4f,.6f,row)*Smooth(.19f,.47f,stain+wear*.73f);
            if(dirt>0)c=Vector3.Lerp(c,atlas.Litter.At(u+10,-v,mip),dirt*.61f);
        }
        return c;
    }
}
#endif
