#if NEX_BETA
using System;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CivicMesh
{
    // The core sits behind the glass plane. Real masonry reveals, sills and balconies project
    // independently. Each bay shares the same local coordinates on either visible elevation.
    void Block(float x,float y,float z,float w,float h,int floors,float pitch,int color,string type,bool entrance=true)
    {
        if(w<2 || h<2 || floors<=0)return;
        bool modern=type is "Tower" or "Twins" or "Terminal";
        bool narrow=type is "Deco" or "Paris" or "Classical" or "Clock" or "Castle" or "Riad";
        bool residential=type is "House" or "Victorian" or "Barn";
        bool street=type is "Loft" or "Arcade" or "Store" or "Paris" or "Hotel" or "Civic";
        bool retail=type=="Store" || (street && variant%4!=0) || type=="Terminal";
        bool masonry=type is "Loft" or "Works" or "Castle" or "Arcade" || (type=="Victorian" && variant%2==0);
        bool resort=type=="Hotel" || plan.Id.StartsWith("CAMIAM",StringComparison.Ordinal);
        bool ward=type=="Hospital";
        if(ward && (plan.Id=="CAHOSP" || Number is 61 or 69))masonry=true;
        if(ward && Number is 63 or 66)resort=true;
        bool ribbon=ward && !masonry && !resort && Number!=68 || type=="Civic" && variant%3==1;
        bool classical=type is "Classical" or "Paris" or "Clock" or "Civic";
        bool deco=type=="Deco";
        bool skin=modern && (variant%3!=1 || type=="Twins");
        bool factory=type is "Works" or "Warehouse";
        int trim=modern?Shade(color,.86f):masonry?Shade(Concrete,.91f):residential?Trim:Shade(color,1.087f);
        int frame=residential?Shade(Trim,.99f):classical?Shade(Concrete,.86f):
            masonry || type=="Store"?0x58554b:variant%2==0?0x4a4c4b:0x757977;
        int coping=modern?0x707574:residential?0xbeb9ab:masonry?0x978e7e:Shade(trim,.88f);
        int glass=Pick(Pane);
        byte surface=masonry?Brick:residential?Siding:modern?CladdingMetal:
            classical || deco?Stone:ribbon?ConcretePanel:Plaster;
        float top=z+pitch*floors;
        float inset=modern?.31f:residential?.64f:(narrow?1.22f:.88f);
        float thickness=inset+.24f;
        Box(x,y,z,w-thickness,h-thickness,top-z,Shade(color,.52f),surface,0x635e53);
        for(int side=0;side<2;side++)
        {
            bool front=side==0;
            float width=front?w:h;
            V o=front?new V(x,y+h,0):new V(x+w,y,0);
            V dir=front?V.UnitX:V.UnitY;
            V outwards=front?V.UnitY:V.UnitX;
            V At(float u,float v,float depth)=>o+dir*u+outwards*depth+V.UnitZ*v;
            void FaceBox(float start,float level,float span,float height,float offset,float depth,int c,byte mat=Plaster)
            {
                var p=At(start,level,offset);
                if(front)Box(p.X,p.Y,p.Z,span,depth,height,c,mat);
                else Box(p.X,p.Y,p.Z,depth,span,height,c,mat);
            }
            void Wall(float start,float level,float span,float height,int c,byte material)
                =>FaceBox(start,level,span,height,-thickness-.04f,thickness+.04f,c,material);
            float bayspan=modern?(skin?5.9f:8.2f):factory?15:ribbon?12.5f:deco?7.3f:
                type=="Paris"?8.35f:residential?13.4f:type=="Riad"?10.3f:type=="Store"?15.8f:
                type=="Victorian"?8.2f:10.2f;
            int count=Math.Max(1,(int)Round((width-2.5f)/(bayspan*(.92f+.14f*seedU))));
            float margin=Min(width*.127f,modern?.59f:deco?1.47f:residential?1.78f:2.04f);
            float bay=(width-margin*2)/count;
            float ratio=skin?.968f:modern?.78f:deco?.67f:ribbon?.93f:factory?.85f:narrow?.50f:
                residential?.47f:resort?.73f:masonry?.68f:.61f;
            int door=variant%4==0 && count>2?1:count/2;
            if(front && type=="Store" && count>2 && variant%2==0)door=count-2;
            bool sharedBalcony=!residential && front && (resort || type=="Paris");
            bool fireEscape=masonry && width>46 && floors>=3 && side==((variant+patina)%2) && type!="Castle" && (variant+patina)%3!=0;
            int escapeBay=Math.Min(count-1,Math.Max(0,(variant+patina*2)%(Math.Max(2,count-1))));
            Wall(0,z,margin,top-z,color,surface);
            Wall(width-margin,z,margin,top-z,color,surface);
            if(!modern && !residential)
                FaceBox(-.14f,z,width+.28f,1.1f,-.1f,.43f,Shade(color,.68f),Stone);
            if(type=="Paris" || type=="Classical")
            {
                for(int j=0;j<2;j++)
                for(int r=0;r<Math.Min(9,floors*4);r++)
                    FaceBox(j==0?-.14f:width-2.11f,z+r*2.35f,2.1f,2.17f,-.12f,.61f,trim,Stone);
            }
            for(int f=0;f<floors;f++)
            {
                float baseZ=z+pitch*f;
                bool atStreet=f==0 && entrance && z<2;
                bool storefront=atStreet && retail;
                bool terrace=sharedBalcony && f>0 && (resort || f==1 || f==floors-1);
                float sill=storefront?.86f:modern?1.27f:residential?pitch*.246f:
                    terrace?1.26f:ribbon?3.37f:deco?2.06f:pitch*.204f;
                float head=pitch-(storefront?2.74f:modern?.79f:deco?1.48f:residential?2.49f:2.37f);
                if(head<sill+1.5f)head=sill+1.5f;
                float gh=head-sill;
                if(terrace || f==1 && (classical || deco || type=="Arcade"))
                {
                    float reach=terrace?(resort?3.55f:2.49f):.92f;
                    FaceBox(-.28f,baseZ+.11f,width+.56f,.61f,0,reach,trim,Stone);
                    FaceBox(-.29f,baseZ-.18f,width+.58f,.33f,0,reach*.72f,coping,Stone);
                    if(terrace)
                    {
                        float zrail=baseZ+3.55f;
                        int rails=resort?Math.Max(3,count*2):(int)(width/1.23f);
                        if(resort)
                            Sheet(At(.3f,baseZ+1,reach-.15f),dir*(width-.6f),V.UnitZ*2.16f,0x526b70,Glass);
                        for(int j=0;j<=rails;j++)
                            FaceBox(.20f+(width-.47f)*j/rails,baseZ+.68f,.145f,2.76f,reach-.24f,.19f,Dark,Metal);
                        FaceBox(0,zrail-.15f,width,.15f,reach-.28f,.27f,Steel,Metal);
                    }
                }
                if(modern || ribbon)
                {
                    var band=modern?Spandrel:ConcretePanel;
                    int c=modern?(skin?Shade(glass,.84f):color):Shade(color,1.04f);
                    Wall(margin,baseZ+head,width-2*margin,pitch-head,c,band);
                    if(skin)FaceBox(margin,baseZ+head,width-2*margin,.16f,0,.19f,frame,Metal);
                    if(ribbon)FaceBox(0,baseZ+head+.26f,width,.68f,0,1.28f,trim,CladdingMetal);
                }
                else Wall(margin,baseZ+head,width-2*margin,pitch-head,color,surface);
                for(int j=0;j<count;j++)
                {
                    float start=margin+bay*j,mid=start+bay*.5f;
                    bool entry=atStreet && j==door && front;
                    float bw=bay*(entry?Min(.925f,Max(.62f,9.5f/bay)):storefront?.9f:ratio);
                    float bx=mid-bw*.5f,by=baseZ+(entry?.24f:sill);
                    float bh=baseZ+head-by;
                    int jamb=storefront?Shade(color,.84f):color;
                    byte pier=storefront?Stone:surface;
                    if(bx-start>.02f)
                    {
                        Wall(start,baseZ,bx-start,head,jamb,pier);
                        Wall(bx+bw,baseZ,bx-start,head,jamb,pier);
                    }
                    int below=entry?Slate:modern && !storefront?Shade(glass,.79f):color;
                    Wall(bx,baseZ,bw,by-baseZ,below,modern && !entry?Spandrel:surface);
                    if(entry)
                    {
                        FaceBox(bx-.28f,baseZ,bw+.56f,.44f,-.51f,2.2f,Concrete,Stone);
                        if(residential || type=="Riad" || type=="Barn")
                        {
                            FaceBox(bx,by,bw,bh,-inset,.28f,Shade(accent,.75f),Timber);
                            Sheet(At(bx+bw*.185f,by+bh*.49f,.29f-inset),dir*(bw*.63f),V.UnitZ*(bh*.37f),glass,Curtain);
                            FaceBox(bx+bw*.8f,by+bh*.37f,.35f,.62f,.05f-inset,.43f,0xc49655,Metal);
                            FaceBox(bx-.31f,by+bh,bw+.62f,.69f,-.16f,.74f,trim,Timber);
                            continue;
                        }
                        int cols=Math.Clamp((int)(bw/4),2,4);
                        Sheet(At(bx,by,-inset),dir*bw,V.UnitZ*bh,Dark,ShopGlass);
                        for(int m=0;m<=cols;m++)
                            FaceBox(bx+bw*m/cols-.15f,by,.3f,bh,-inset,.41f,frame,Metal);
                        FaceBox(bx,by+bh*.79f,bw,.29f,-inset,.44f,frame,Metal);
                        FaceBox(mid-.71f,by+bh*.22f,.17f,2.25f,.22f-inset,.42f,Concrete,Metal);
                        FaceBox(mid+.46f,by+bh*.22f,.17f,2.25f,.22f-inset,.42f,Concrete,Metal);
                        if(!storefront && width>21 && type!="Classical")
                        {
                            float cw=Min(width*.7f,bw+6.3f);
                            FaceBox(mid-cw/2,by+bh-.72f,cw,.57f,-.31f,4.92f,Shade(accent,.77f),Metal);
                            for(float sign=-1;sign<=1;sign+=2)
                                Beam(At(mid+sign*cw*.42f,by+bh-.52f,4.2f),At(mid+sign*cw*.42f,by+bh+1.84f,.15f),.083f,Steel);
                        }
                        continue;
                    }
                    float insetGlass=-inset+.027f;
                    byte window=storefront?ShopGlass:factory || type=="Loft" && variant%3==1?Industrial:
                        modern || ribbon || deco && variant%2==0 || type=="Civic"?Glass:Curtain;
                    int tint=window==Glass?glass:window==Industrial?Dark:Shade(glass,.79f+Rand(j,f+variant)*.53f);
                    Sheet(At(bx,by,insetGlass),dir*bw,V.UnitZ*bh,tint,window);
                    float bar=modern?.164f:residential?.32f:masonry?.23f:.211f;
                    float lip=modern?.23f:residential?.46f:.34f;
                    if(!skin)
                    {
                        FaceBox(bx-bar*.38f,by,bar,bh,insetGlass,lip,frame,Metal);
                        FaceBox(bx+bw-bar*.62f,by,bar,bh,insetGlass,lip,frame,Metal);
                    }
                    if(!modern || storefront)
                    {
                        int n=storefront?Math.Clamp((int)(bw/4.5f),1,4):bw>7.2f?3:bw>5.62f || narrow?2:1;
                        for(int m=1;m<n;m++)
                            FaceBox(bx+bw*m/n-.11f,by,bar*.85f,bh,insetGlass,lip,frame,Metal);
                        if(!ribbon && window!=Industrial)
                            FaceBox(bx,by+bh*(storefront?.77f:residential?.49f:.71f),bw,bar*.81f,insetGlass,lip,frame,Metal);
                        if(!ribbon && !storefront)
                            FaceBox(bx-.32f,by-.29f,bw+.64f,.35f,-.24f,.81f,Shade(trim,.92f),Stone);
                        if(!storefront && (masonry || classical || residential))
                        {
                            int lintel=masonry && variant%2==0?Shade(color,.73f):Shade(trim,.91f);
                            FaceBox(bx-.41f,by+bh,bw+.82f,masonry?.64f:.38f,-.17f,.65f,lintel,Stone);
                            if(type=="Paris" && f is 1 or 2)
                                FaceBox(bx-.71f,by+bh+.49f,bw+1.42f,.34f,0,.8f,trim,Stone);
                        }
                        if(residential && bw<bay*.55f && (variant+j)%4!=1)
                            for(int k=0;k<2;k++)
                                FaceBox(k==0?bx-1.71f:bx+bw+.19f,by,1.49f,bh,0,.31f,Shade(accent,.66f),Timber);
                    }
                    else if(!skin || variant%2!=0)
                        FaceBox(bx+bw*.5f,by,.134f,bh,insetGlass,.22f,frame,Metal);

                    if((masonry || type=="Paris") && f>0 && j!=escapeBay && Rand(variant+j,f+12)>.891f)
                    {
                        FaceBox(bx,by,2.81f,1.67f,-.33f,1.65f,0xb3b1a5,Metal);
                        FaceBox(bx+.18f,by+.16f,2.39f,1.19f,1.32f,.13f,0x585954,Ribbed);
                    }
                    if(storefront && (type=="Store" || type=="Paris" || variant%3==0) && front && bw>3.9f)
                    {
                        float level=by+bh-.23f,depth=2.61f+seedU;
                        var a=At(bx-.22f,level,.21f);
                        var edge=outwards*depth-V.UnitZ*1.51f;
                        int cover=variant%5==0?0xa88966:accent;
                        int strips=variant%3==0?Math.Max(4,(int)bw):1;
                        for(int m=0;m<strips;m++)
                        {
                            V ps=a+dir*((bw+.44f)*m/strips),across=dir*((bw+.44f)/strips);
                            Poly(ps,ps+across,ps+across+edge,ps+edge,(m&1)==0?cover:0xceba97,Canvas);
                        }
                        FaceBox(bx-.22f,level-2.13f,bw+.44f,.76f,depth+.08f,.19f,Shade(cover,.82f),Canvas);
                    }
                }
                if(storefront)
                {
                    float span=width-2*margin;
                    FaceBox(margin,baseZ+head+.21f,span,1.89f,0,.43f,Shade(accent,.64f),CladdingMetal);
                    FaceBox(margin-.3f,baseZ+head+2.11f,span+.6f,.18f,0,.78f,coping,Metal);
                    // Individual spots and transom rails, without simulated textual signage.
                    for(int m=0;m<count;m++)
                        FaceBox(margin+bay*(m+.46f),baseZ+head+1.9f,.65f,.42f,.53f,.75f,Steel,Metal);
                }
            }


            if(modern || deco || type=="Civic" || (masonry && width>33))
            {
                int stride=modern || deco?1:variant%2+2;
                for(int j=0;j<=count;j+=stride)
                {
                    float x1=margin+j*bay;
                    float offset=retail && entrance && z<2 ? pitch:0;
                    if(top-z-offset<.4f)break;
                    float span=skin?.245f:modern?.61f:deco?1.23f:1.06f;
                    float reach=skin?.34f:modern?.83f:deco?1f:.59f;
                    FaceBox(x1-span*.5f,z+offset,span,top-z-offset,-.061f,reach,
                        skin?frame:deco?Shade(trim,.93f):color,surface);
                    if(deco && j%3==0)
                        FaceBox(x1-.4f,z+offset,.8f,top-z-offset+1.1f,0,reach+.41f,trim,surface);
                }
            }
            if(fireEscape)
            {
                float left=Max(.35f,Min(width-12,margin+bay*escapeBay-1.43f)),bw=Min(15.2f,width-left-.7f);
                int iron=0x403d37;
                for(int i=1;i<floors;i++)
                {
                    float level=z+pitch*i+1.36f;
                    FaceBox(left,level,bw,.36f,0,3.53f,iron,Metal);
                    for(int m=0;m<10;m++)
                        FaceBox(left+(bw-.18f)*m/9,level+.34f,.132f,2.7f,3.21f,.16f,iron,Metal);
                    FaceBox(left,level+3.03f,bw,.23f,3.13f,.23f,iron,Metal);
                    for(int f=0;f<2;f++)
                        Beam(At(left+f*bw,level,.03f),At(left+f*bw,level+2.93f,3.32f),.14f,iron);
                    if(i==1)continue;
                    V lo=At(left+.67f,level-pitch+.38f,1.7f),hi=At(left+bw-1.07f,level,1.7f);
                    Beam(lo,hi,.52f,iron);
                    Beam(lo+V.UnitZ*2.42f,hi+V.UnitZ*2.42f,.15f,iron);
                    for(int m=1;m<12;m++)
                    {
                        V p=V.Lerp(lo,hi,m/12f);
                        Beam(p-outwards*.72f,p+outwards*.72f,.24f,Steel);
                    }
                }
            }
            if(width>22 && !modern && !deco)
            {
                float gutter=front?1.26f:width-1.03f;
                int pipe=variant%4==1?0x695847:0x777671;
                Beam(At(gutter,z+.2f,.68f),At(gutter,top,.68f),.245f,pipe);
                for(float y1=z+3.56f;y1<top;y1+=pitch)
                    FaceBox(gutter-.41f,y1,.81f,.37f,.21f,.85f,0x494944,Metal);
            }
        }
        float over=modern?.16f:residential?.78f:classical?1.02f:.48f;
        Box(x-over,y-over,top-.37f,w+2*over,h+2*over,.52f,coping,modern?Metal:Stone);
        Box(x-.14f,y-.14f,top+.12f,w+.28f,h+.28f,.27f,Shade(coping,.69f),Metal);
    }
}
#endif
