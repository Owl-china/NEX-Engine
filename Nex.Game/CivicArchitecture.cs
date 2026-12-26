#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    const int Trim=0xd2c9b6,Concrete=0xb9b4a8,Steel=0x757b7b,Slate=0x585d60,Dark=0x343536;
    static readonly int[] Earth=[0xab795f,0x955b46,0x91604e,0x815245,0xb78a6d,0x996c5a,0xa1745d,0x886a58];
    static readonly int[] Pastel=[0xd1c5b0,0xb4b6a8,0x9b9e99,0xd2b48e,0xac7159,0x899893,0xc59776,0xded5c4];
    static readonly int[] Accent=[0x3f665e,0x914235,0xb58447,0x435c69,0x46614e,0xa2603c,0x74473f,0x527173];
    static readonly int[] Pane=[0x213945,0x233342,0x3f6271,0x436372,0x526671,0x172633,0x354d58];
    static readonly int[] Cladding=[0xcbb59b,0x9d9b8e,0x546374,0x8f9396,0xb8b5a9,0x869893,0x71838b,0xbca184];
    readonly CivicPlan plan;
    readonly Random random;
    readonly int variant,wall,accent,roof,patina;
    readonly float seedU,seedV;
    readonly float W,H;
    readonly string style;
    int Pick(int[] colors)=>colors[random.Next(colors.Length)];
    float R()=>random.NextSingle();
    CivicMesh(CivicPlan p,int finish)
    {
        plan=p;W=p.W*30;H=p.H*30;style=p.Style;
        int seed=17;
        foreach(char c in p.Id)seed=unchecked(seed*31+c);
        random=new Random(seed);variant=random.Next(24);
        patina=finish;
        if(finish>0)
        {
            seed=unchecked(seed*13+finish*48611);
            random=new Random(seed);
        }
        seedU=Rand(seed,71)*.93f;seedV=Rand(78,seed)*.97f;
        wall=style switch{
            "Loft" or "Clock" or "Castle" or "Works" or "Arcade"=>Pick(Earth),
            "Tower" or "Twins" or "Deco" or "Terminal"=>Pick(Cladding),
            "Hospital" or "Classical" or "Paris" or "Civic"=>Shade(Trim,.89f+R()*.13f),
            "Barn"=>0xaa4635,"Riad"=>0xd5ad7a,_=>Pick(Pastel)};
        accent=style=="Hospital"?0xb9312b:Pick(Accent);
        roof=variant%3==0?0x975d44:variant%3==1?0x596267:0x74665d;
    }
    internal static Sprite Build(CivicPlan p,GraphicsQuality quality,Climate climate=Climate.Temperate,
        int finish=0,bool usePortraits=true)
    {
        var m=new CivicMesh(p,finish){season=climate};
        if(usePortraits && m.Portrait(quality) is {} sprite)return sprite;
        m.Construct();
        return m.Raster(quality.TerrainFactor,quality.SceneryShadows,quality.FieldDetail);
    }

    int Number=>plan.Id.StartsWith("NXCV",StringComparison.Ordinal) ? int.Parse(plan.Id.AsSpan(4)):0;

    void Construct()
    {
        if(style=="Street"){StreetObject();return;}
        int floors=plan.Storeys;
        if(DistinctLandmark(floors) || Landmark(floors))return;
        if(style is "House" or "Victorian" or "Barn"){Dwelling(floors);return;}
        if(style is "Works" or "Warehouse"){IndustrialLot(floors);return;}
        if(style is "Twins" or "Tower" or "Deco"){HighRise(floors);return;}
        if(style=="Terminal"){PassengerHall(floors);return;}
        if(style=="Classical"){Portico(floors);return;}
        Courtyard(floors);
    }

    void HighRise(int floors)
    {
        bool ornate=style=="Deco";
        float pitch=ornate?11.08f:10.89f;
        int form=Number switch
        {
            21=>1,22=>3,23=>0,24=>2,25=>4,26=>3,27=>2,28=>5,29=>5,30=>1,
            _=>plan.Id switch{"CANEWY05"=>0,"CACHIG05"=>4,"CANEWY06"=>2,_=>variant%6}
        };
        int cladding=ornate?Pick([0xb49f81,0xb8b4a7,0xad9d86,0xa9a394,0x958775,0xb09a80]):
            Pick([0x728080,0x767b78,0x6a777b,0xa9aaa3,0x626763,0x85847d]);
        int curb=ornate?Shade(cladding,1.22f):0x858b88;
        float x=2.9f+R()*1.7f,y=2.32f+R()*2.9f;
        float w=W-x-4.32f,h=H-y-5.76f;
        int podium=(form==0 || floors<5)?0:Math.Clamp(floors/5,1,3);
        if(style=="Twins")podium=2;
        float z=0;
        if(podium>0)
        {
            int color=ornate?Shade(cladding,.97f):Pick([0x9e998e,0x77766c,0x948575,0xb5ae9f,0x898d88]);
            Block(x,y,0,w,h,podium,12.45f,color,form is 4 or 5?"Terminal":"Store");
            z=podium*12.45f+.67f;
            Terrace(x,y,z,w,h,curb,true);
            z+=.36f;
            if(form!=0 && w>44)
            {
                float xx=x+w*(form==1?.65f:.17f);
                for(int k=0;k<3;k++)Planter(xx+4.81f*k,y+h-3.7f,z,4.42f,2.22f,1.04f);
            }
        }
        int left=floors-podium;
        if(style=="Twins")
        {
            float bw=w*(form==3?.414f:.425f),bh=h*.626f;
            TowerShaft(x+.046f*w,y+.057f*h,z,bw,bh,left,pitch,cladding,form,false);
            TowerShaft(x+w*.518f,y+h*.273f,z,bw,bh,left-2,pitch,cladding,form==3?4:1,false);
            if(form==5)
            {
                float a=x+w*.39f,b=y+h*.38f,high=z+pitch*4;
                Box(a,b,high,w*.21f,12,7.63f,0x526567,Glass);
                Box(a,b,high-.43f,w*.21f,12,.56f,Steel,Metal);
                Box(a,b,high+7.63f,w*.21f,12,.61f,Steel,Metal);
            }
            return;
        }
        if(plan.Id=="CACHIG05")
        {
            int[] heights=[19,19,15,19,17,12,14,11,8];
            for(int k=0;k<9;k++)
            {
                float a=x+3+(w-6)*(k%3)/3,b=y+3+(h-6)*(k/3)/3;
                int n=heights[k];float tw=(w-6)/3,th=(h-6)/3;
                Block(a,b,z,tw,th,n,10.13f,0x424847,"Tower",false);
                float high=z+n*10.13f+.65f;
                Terrace(a,b,high,tw,th,0x5e6060,true);
                if(k is 0 or 1)Antenna(a+tw*.5f,b+th*.5f,high,35);
            }
            return;
        }
        float s=podium>0?1:0;
        float ww=w*(1-s*(form==1?.31f:form==2?.38f:.19f)),hh=h*(1-s*(form==4?.29f:form==5?.36f:.22f));
        float x0=x+(w-ww)*(form is 2 or 4?.29f:.47f);
        float y0=y+(h-hh)*(form is 1 or 2?.23f:.43f);
        if(form==5 && !ornate && left>3)
        {
            EllipticTower(x+w*.47f,y+h*.45f,z,w*.421f,h*.386f,left,cladding);
            return;
        }
        if(form==2 && left>3)
        {
            float sw=x+w-x0-ww-2,sh=hh*.87f;
            if(sw>10)
            {
                int flank=Math.Max(2,left*57/100);
                Block(x0+ww,y0+1,z,sw,sh,flank,pitch,Shade(cladding,.83f),style,false);
                Terrace(x0+ww,y0+1,z+pitch*flank+.61f,sw,sh,curb);
            }
        }
        TowerShaft(x0,y0,z,ww,hh,left,pitch,cladding,form,podium==0);
    }

    void TowerShaft(float x,float y,float z,float w,float h,int floors,float pitch,int color,int form,bool entrance)
    {
        bool deco=style=="Deco";
        int steps=floors<=6 || form==0?1:deco && form is 2 or 3?3:form is 1 or 3?2:1;
        int left=floors;
        for(int i=0;i<steps;i++)
        {
            bool final=i==steps-1;
            int n=final?left:Math.Max(1,(int)(left*(i==0?.65f:.52f)));
            Block(x,y,z,w,h,n,pitch,color,style,i==0 && entrance);
            float top=z+pitch*n+.63f;
            Terrace(x,y,top,w,h,deco?Shade(color,1.09f):Steel,!final);
            left-=n;
            if(!final)
            {
                float dx=Min(6.2f,w*.105f),dy=Min(5.7f,h*.119f);
                x+=dx;y+=dy;w-=2*dx;h-=2*dy;z=top+.37f;
            }
            else if(deco && floors>=9 && form%3==0)
            {
                float a=x+w*.58f,b=y+h*.46f;
                for(int j=0;j<5;j++)
                {
                    float r=Min(w,h)*(.20f-.028f*j);
                    Box(a-r,b-r,top+7+j*2,r*2,r*2,2.31f,0x73827b,Copper);
                }
                Antenna(a,b,top+17,11+variant*.26f);
            }
            else if(!deco && floors>11 && variant%3==0)Antenna(x+w*.3f,y+h*.31f,top,21.3f);
        }
    }

    void EllipticTower(float x,float y,float z,float rx,float ry,int floors,int color)
    {
        int sides=Math.Clamp((int)(Max(rx,ry)*1.18f),24,52);
        V P(int j,float h,float r=1)
        {
            float a=Tau*j/sides;
            return new(x+rx*r*Cos(a),y+ry*r*Sin(a),z+h);
        }
        const float pitch=10.62f;
        float high=pitch*floors;
        for(int j=0;j<sides;j++)
        {
            int tint=Shade(0x455c63,.92f+R()*.24f);
            for(int i=0;i<floors;i++)
            {
                float q=i*pitch;
                Poly(P(j,q),P(j+1,q),P(j+1,q+2.05f),P(j,q+2.05f),Shade(color,.79f),Spandrel);
                Poly(P(j,q+2.05f),P(j+1,q+2.05f),P(j+1,q+pitch),P(j,q+pitch),tint,Glass);
                Beam(P(j,q),P(j+1,q),.19f,0x888884);
            }
            Beam(P(j,0),P(j,high+1.2f),.21f,0x575e5c);
            Beam(P(j,high+1.2f),P(j+1,high+1.2f),.31f,Steel);
            faces.Add(new(new(x,y,z+high),P(j,high),P(j+1,high),0x86847a,Membrane));
        }
        Tube(x,y,z+high,Min(rx,ry)*.52f,Min(rx,ry)*.52f,7.7f,Steel,28,Ribbed);
        RoofPlant(x-7.1f,y-3.2f,z+high+7.7f,14.2f,6.4f,3.8f,true);
        Antenna(x+rx*.1f,y-ry*.27f,z+high+7.7f,15);
    }

    void Antenna(float x,float y,float z,float height)
    {
        Tube(x,y,z,.98f,.41f,height*.61f,0x888784,8);
        Tube(x,y,z+height*.59f,.41f,.18f,height*.41f,0xb3b4a9,7);
        for(int k=0;k<3;k++)Tube(x,y,z+height*(.69f+.1f*k),.38f,.35f,.93f,0xa84532,6);
        Tube(x,y,z+height-.17f,.42f,.39f,.51f,0xbe5239,6,Light);
    }


    void Courtyard(int f)
    {
        bool paris=style=="Paris",hospital=style=="Hospital",ri=style=="Riad",hotel=style=="Hotel";
        bool shop=style=="Store",masonry=style is "Arcade" or "Loft";
        float x=2.3f+R()*2.37f,y=2.62f+R()*1.98f;
        float w=W-x-(masonry?2.3f:3.4f+R()*2);
        float h=H-y-(hotel?9.85f:shop?7.79f:4.69f);
        float pitch=style switch{"Paris"=>11.41f,"Loft"=>12.64f,"Hospital"=>12.72f,"Store"=>13.81f,"Riad"=>11.36f,_=>12.01f};
        int form=Number switch{11=>1,12=>4,14=>3,15=>0,16=>1,17=>2,18=>2,19=>3,
             31=>0,32=>1,33=>3,34=>0,35=>3,36=>2,37=>1,38=>4,39=>0,40=>2,
             42=>1,45=>0,50=>3,61=>1,62=>2,63=>4,64=>3,66=>1,67=>4,68=>2,69=>0,70=>3,
             71=>3,72=>4,73=>2,75=>1,76=>2,77=>4,79=>2,80=>0,91=>1,96=>4,_=>variant%5};
        int court=plan.Id switch
        {
            "CAMORR01"=>0,"CAMORR02"=>1,"CAMORR03"=>2,"CAMORR04"=>3,
            "CAMORR07"=>4,"CAMORR08"=>5,"CAMORR09"=>6,"CAMORR10"=>7,
            "NXCV074"=>5,"NXCV094"=>0,_=>0
        };
        if(ri)form=court switch{1 or 5=>1,2 or 6=>3,3=>4,7=>0,_=>2};
        if(masonry && patina!=0)form=patina==1?1:3;
        if(plan.Id=="CAHOSP")form=2;
        if(plan.Id=="CATHOSP")form=1;
        if(w<38 || h<32)form=0;
        bool wing=form!=0;
        float wingH=h*(wing?form==3?.23f:form==4?.59f:.39f:0);
        float d=h-wingH;
        int mainColor=style switch
        {
            "Hospital" when plan.Id=="CAHOSP"=>0xad8067,
            "Hospital" when plan.Id=="CATHOSP"=>0xc1ccca,
            "Hospital"=>Number switch{61=>0xc3a38b,62=>0xbcbfb8,63=>0xb29b7f,64=>0xb4ad94,
                66=>0xc3ad95,67=>0x9ba7a3,68=>0xc9b0a2,69=>0xb98265,_=>0xb9b9ad},
            "Riad"=>Number==74?0xbe9867:Number==94?0xcbbb9c:
                Shade(court switch{0=>0xc5a377,1=>0xbd815b,2=>0xbdb3a2,3=>0xb29171,
                    4=>0xa97b63,5=>0xe0caaa,6=>0xc29265,_=>0xb8a785},.95f+.09f*R()),
            _=>wall
        };
        float top=f*pitch+.64f;
        Block(x,y,0,w,d,f,pitch,mainColor,style);
        void Finish(float a,float b,float z,float tw,float th)
        {
            if(paris && tw>12 && th>13)Mansard(a,b,z,tw,th,9.3f);
            else if(ri)
            {
                CourtyardRoof(a,b,z,tw,th,mainColor,court,tw>w*.75f);
            }
            else if(shop && th>19 && f<=2 && variant%4==1)Hip(a,b,z,tw,th,Min(11,th*.24f),roof,false,Clay);
            else Terrace(a,b,z,tw,th,masonry?0xa59884:Shade(mainColor,.93f));
        }
        if((Number is 62 or 67 || plan.Id=="CATHOSP") && d>33 && w>90)
            AirAmbulance(x,y,top,w,d,mainColor);
        else if(Number is 66 or 75 && d>39 && w>83)
            RoofGarden(x,y,top,w,d,mainColor);
        else if(ri && court==5 || plan.Id=="CAHOSP")
            Hip(x,y,top,w,d,Min(d*.23f,10.91f),ri?0x995a3d:0x565e5e,false,ri?Clay:Ribbed);
        else Finish(x,y,top,w,d);
        float ax=x+w*.5f,ay=y+d,signZ=top;
        if(wing)
        {
            int count=form==2?2:1;
            float span=form switch{1=>.41f,2=>.273f,3=>.61f,_=>.4f};
            for(int i=0;i<count;i++)
            {
                float bw=w*(span+(.5f-R())*.056f);
                float a=form switch{4=>x+(w-bw)*.5f,3=>x+(w-bw)*(variant%3==0?.91f:.11f),
                    1=>x+(variant%2==0?0:w-bw),_=>i==0?x:x+w-bw};
                int floors=form==3?Math.Max(1,f/2):ri?Math.Max(2,f-(court is 1 or 3 or 4?2:0)):Math.Max(1,f-variant%3);
                float high=pitch*floors+.62f;
                int c=hotel || hospital?Shade(mainColor,.84f+R()*.17f):mainColor;
                Block(a,y+d,0,bw,wingH,floors,pitch,c,style);
                Finish(a,y+d,high,bw,wingH);
                if(form!=2){ax=a+bw*.5f;ay=y+h;signZ=high;}
            }
            if((ri || hotel) && form==2)
            {
                float r=Min(w*.108f,wingH*.234f);
                float b=y+d+wingH*.57f;
                Tube(x+w*.5f,b,0,r,r,.67f,0xb9ac91,26,Stone);
                Tube(x+w*.5f,b,.68f,r*.81f,r*.81f,.31f,0x538387,26,Water);
                if(ri)
                {
                    for(int k=0;k<2;k++)Palm(x+w*(.333f+k*.334f),b,0,Number==94?32.2f:21.5f);
                    if(Number==94)for(int k=0;k<2;k++)Palm(x+w*(.19f+k*.61f),H-3,0,26);
                }
                else Tree(x+w*.33f,b,0,5.41f);
            }
        }
        if(hospital || hotel || style=="Civic")
        {
            float s=Min(w*.24f,10.8f),height=10.51f,depth=Min(6.8f,H-ay-.6f);
            Box(ax-s,ay,height,2*s,depth,1.09f,hospital?0x698482:accent,Metal,Concrete);
            Box(ax-s,ay,height-.52f,2*s,depth,.57f,0x544f49,Metal);
            for(int i=0;i<2;i++)Tube(ax+(i==0?-1:1)*s*.89f,ay+depth-.59f,0,.39f,.39f,height,Concrete,9);
            if(hospital)
            {
                float sign=signZ>20?8.96f:6.38f;
                ClinicSign(ax,ay+.79f,Max(height+sign*.64f,signZ-sign*.43f),sign,false);
                ClinicSign(x+w+.74f,y+d*.51f,top-5.1f,8.35f,true);
                // Mark the edge of the ambulance canopy and the forecourt as well as the parapet.
                Box(ax-s,ay+depth-.16f,height-.68f,2*s,.43f,.72f,0x903834,Metal);
                for(int k=0;k<2;k++)
                    Tube(ax+(k-.5f)*s*1.77f,ay+depth-.59f,1.21f,.46f,.46f,1.52f,0x963b2d,8);
            }
        }
        if(style=="Mast")Lattice(W/2,y+d/2,top,Min(13,d*.28f),58,Steel);
        if(shop && w>39 && f<=3)
        {
            bool dining=Number is 31 or 33 or 39 || plan.Id is "CALOND03" or "CASYDN02";
            if(dining)
            {
                int n=Math.Clamp((int)(w/26),1,3);
                for(int i=0;i<n;i++)
                {
                    float a=x+7.35f+i*12.4f,b=H-4.27f;
                    Tube(a,b,0,.22f,.21f,7.19f,Dark,6);
                    Tube(a,b,2.87f,2.16f,2.16f,.24f,0xa48d6b,12);
                    Tube(a,b,7.13f,4.26f,.38f,1.57f,Shade(accent,1.08f),10,Canvas);
                    for(int j=0;j<2;j++)Box(a+(j==0?-3.21f:2.31f),b-.93f,0,1.54f,1.86f,1.96f,0x70543b,Timber);
                }
            }
            else Planter(x+w*.14f,H-3.57f,0,Min(w*.27f,17.45f),2.6f,1.6f);
        }
        if(w>38 && !paris && !masonry)
        {
            Planter(W-4.18f,H-13.2f,0,2.31f,9.61f,1.1f);
            if(variant%2==0 || hotel)Tree(W-4.29f,H-4.34f,0,5.08f);
        }
    }
}
#endif
