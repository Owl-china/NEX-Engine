#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
using static Nex.App.TemperateHd.Chunk;
using V=System.Numerics.Vector2;
using P=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CalderaLandscape
{
    // All solids use the same ray depth as the height profiles. Free spans,
    // overhangs, ledges and crystalline facets cannot be stored in a heightmap.
    sealed class RockMesh(CalderaLandscape site,Hit[] hits,int scale)
    {
        readonly int w=Width*scale,h=Height*scale;
        static readonly P Sun=P.Normalize(new P(-.72f,-.26f,.92f));

        internal readonly byte[] Contact=new byte[Width*Height];

        // Short contact and a softer lee shadow. Project to the actual foot
        // of the rock, including the translucent apron over the desert.
        void Foot(float x,float y,float floor,float height,float radius,float scaleY)
        {
            if(floor>41 || radius<1.6f)return;
            float s=radius*1.77f+4;
            float east=site.quality.SceneryShadows?Min(33,height*.55f):0;
            float south=east*.27f;
            float rx=s+.45f*east,ry=s*scaleY*.51f+.56f*south;
            float cx=x-Left+.45f*east,cy=y-Top-floor+.53f*south;
            int left=Math.Max(0,(int)(cx-rx)),right=Math.Min(Width,(int)Ceiling(cx+rx));
            int top=Math.Max(0,(int)(cy-ry)),bottom=Math.Min(Height,(int)Ceiling(cy+ry));
            for(int j=top;j<bottom;j++)
            for(int i=left;i<right;i++)
            {
                int p=j*Width+i;
                float along=(i+.5f-cx)/rx;
                float d=Sq(along)+Sq((j+.5f-cy-.16f*along*east)/ry);
                float weight=Ease(1-d);
                Contact[p]=Math.Max(Contact[p],Byte(215*weight));
            }
        }

        void Face(P a,P b,P c,Rock material,float tint,float shade=1)
        {
            static V Project(P p)=>new(p.X-Left,p.Y-p.Z-Top);
            var p=Project(a)*scale;
            var q=Project(b)*scale;
            var r=Project(c)*scale;
            var u=q-p;var v=r-p;
            float det=u.X*v.Y-u.Y*v.X;
            if(det<.0001f)return;
            var lo=V.Min(p,V.Min(q,r));
            var hi=V.Max(p,V.Max(q,r));
            int l=Math.Max(0,(int)Floor(lo.X)),t=Math.Max(0,(int)Floor(lo.Y));
            int right=Math.Min(w,(int)Ceiling(hi.X)),bottom=Math.Min(h,(int)Ceiling(hi.Y));
            if(l>=right||t>=bottom)return;
            var normal=P.Normalize(P.Cross((b-a)*new P(1,2,1),(c-a)*new P(1,2,1)));
            float light=.44f+.69f*Max(0,P.Dot(normal,Sun))+.22f*normal.Z-.12f*normal.X;
            if(material==Rock.Glass)
            {
                float glint=Pow(Max(0,P.Dot(normal,P.Normalize(new P(-.4f,.8f,.44f)))),19);
                light=.45f*light+.16f+glint*1.32f+.21f*Abs(normal.X);
            }
            byte lit=Byte(145*Max(.20f,light*shade)),color=Byte(255*tint);
            float inv=1/det;
            for(int j=t;j<bottom;j++)
            for(int i=l;i<right;i++)
            {
                float x=i+.5f-p.X,y=j+.5f-p.Y;
                float s=(x*v.Y-y*v.X)*inv,k=(y*u.X-x*u.Y)*inv;
                if(s<-.0001f||k<-.0001f||s+k>1.0001f)continue;
                float z=a.Z+(b.Z-a.Z)*s+(c.Z-a.Z)*k;
                int index=j*w+i;
                if(z>=hits[index].Z)hits[index]=new(z,material,color,lit,255);
            }
        }
        void Band(ReadOnlySpan<P> low,ReadOnlySpan<P> high,Rock kind,float hue,float light)
        {
            for(int i=0;i<low.Length;i++)
            {
                int j=(i+1)%low.Length;
                Face(low[i],low[j],high[i],kind,hue,light);
                Face(high[i],low[j],high[j],kind,hue,light);
            }
        }

        void Prism(float x,float y,float floor,float height,float radius,int key,Rock kind,
                   float lean=0,float scaleY=1,float flare=1)
        {
            float R(int n)=>Rand(unchecked(key*829+n*11369));
            bool column=kind==Rock.Column,gem=kind is Rock.Glass or Rock.Crystal;
            Foot(x,y,floor,height,radius,scaleY);
            int n=column?6:gem?5+(int)(2*R(24)):5+(int)(4*R(43));
            float rotation=column?PI/6+.045f*(R(6)-.5f):Tau*R(1);
            float tilt=(R(2)-.5f)*(column?.25f:.69f);
            float top=column?.925f:kind==Rock.Glass?.23f+.55f*R(3):gem?.38f+.25f*R(8):.48f+.40f*R(3);
            float hue=R(0),offset=kind==Rock.Glass?.18f:gem?.28f:.045f;
            float tiltY=radius*(R(12)-.5f)*.34f;
            Span<P> a=stackalloc P[n],b=stackalloc P[n],c=stackalloc P[n],d=stackalloc P[n];
            for(int i=0;i<n;i++)
            {
                float angle=rotation+Tau*(i+(column?0:.32f*(R(10+i)-.5f)))/n;
                var (sn,cs)=SinCos(angle);
                float rough=column?1:.78f+.42f*R(80+i);
                var ray=new P(cs,sn*.5f*scaleY,0)*radius*rough;
                float bevel=height*(column?.05f:gem?.12f+.31f*R(32+i):.11f+.12f*R(32+i));
                float crown=floor+height+radius*(tilt*cs+(R(70+i)-.5f)*(column?.13f:kind==Rock.Glass?.78f:.30f));
                a[i]=new P(x,y,floor)+ray*(column?1.03f:1.11f);
                b[i]=new P(x+.39f*lean,y+tiltY*.4f,floor+height*(.32f+R(17+i)*.15f))
                    +ray*(column?1.01f:1.03f-.14f*R(51+i));
                c[i]=new P(x+lean*.88f,y+tiltY,crown-bevel)+ray*(column?.99f:gem?.78f:.9f)*flare;
                d[i]=new P(x+lean,y+tiltY,crown)+ray*top*flare;
            }
            var cap=new P(x+lean+radius*(R(91)-.5f)*.36f,y+tiltY,floor+height+offset*height*R(96)+radius*.081f);
            Band(a,b,kind,hue,.77f);Band(b,c,kind,hue,.94f);Band(c,d,kind,hue,1.11f);
            for(int i=0;i<n;i++)Face(d[i],d[(i+1)%n],cap,kind,hue,1.02f);
        }

        void Arch()
        {
            // A broken vault made from contiguous irregular voussoirs. The
            // projecting inner edge leaves the channel open all the way through.
            const int count=25;
            Span<P> a=stackalloc P[8],b=stackalloc P[8];
            for(int i=0;i<=count;i++)
            {
                int key=site.seed+i*217;
                float t=2*(i+.18f*(Rand(key)-.5f))/count-1;
                float x=Bridge.X+t*141;
                float y=Bridge.Y+t*26+4*Cos(4.3f*t);
                float edge=Sat(1-t*t),crown=24+86*Pow(edge,.83f)+11*Rand(key+1);
                float underside=Max(0,91*Pow(Sat(1-1.64f*t*t),.62f)-8+6*Rand(key+7));
                float r=12+11*t*t+6*Rand(key+2);
                b[0]=new(x,y-r,underside+3);b[1]=new(x,y-r*1.15f,crown-13);
                b[2]=new(x,y-r*.71f,crown+4);b[3]=new(x,y+r*.31f,crown);
                b[4]=new(x,y+r*.91f,crown-7);b[5]=new(x,y+r*1.08f,underside+11);
                b[6]=new(x,y+r*.74f,underside+2);b[7]=new(x,y+r*.34f,underside);
                if(i>0)
                {
                    float hue=Rand(key+9);
                    for(int j=0;j<8;j++)
                    {
                        int k=(j+1)%8;
                        float shade=j>=5?.52f:j>=4?.81f:1;
                        Face(a[j],b[j],a[k],Rock.Basalt,hue,shade);
                        Face(a[k],b[j],b[k],Rock.Basalt,hue,shade);
                    }
                }
                b.CopyTo(a);
                if(i>0 && i<count && Rand(key+11)<.79f)
                    Prism(x,y+6,crown-10,10+12*Rand(key+13),7+10*Rand(key+16),key,Rock.Basalt,3);
            }
            for(int i=0;i<32;i++)
            {
                int s=site.seed+i*931;
                float side=i%2==0?1:-1;
                float x=Bridge.X+side*(112+42*Rand(s)),y=Bridge.Y+side*26+(Rand(s+1)-.5f)*47;
                Prism(x,y,0,30+Rand(s+3)*50,10+16*Rand(s+2),s,Rock.Basalt,-7*side);
            }
        }

        void Colonnade()
        {
            const float r=15.6f;
            for(int j=-3;j<=4;j++)
            for(int i=-7;i<=8;i++)
            {
                int key=site.seed+149411*i+j*17827;
                float x=400+(i+(j&1)*.5f)*r*1.73205f;
                float y=81+j*r*.75f+13*Sin(x*.023f);
                float edge=Sq((x-400)/181)+Sq((y-82)/53);
                if(edge>1.11f || edge>.81f && Rand(key)<.27f)continue;
                float cluster=1-Ease(edge*.86f);
                float h=32+cluster*(90+31*Cos(.047f*x))+30*Rand(key+17)-8*j;
                Prism(x,y,0,Max(24,h),r*(.96f+.074f*Rand(key+6)),key,Rock.Column,
                    5*Sin(.023f*x)-3*Rand(key+15));
                if(j>=1 && Rand(key+49)<.61f)
                {
                    float sx=x+Rand(key+17)*12,sy=y+16;
                    Prism(sx,sy,0,14+Rand(key+41)*31,r*.81f,key+23,Rock.Column,-3);
                }
            }
        }

        void Shelf()
        {
            // A narrow foot and a flared upper tier project a dark soffit.
            for(int i=0;i<18;i++)
            {
                int s=site.seed+17009*i;
                float x=-78+i*9.9f,y=116+9*Sin(.031f*x);
                float h=51+Rand(s+13)*36+21*Cos(.036f*x);
                Prism(x,y,0,h,12+8*Rand(s),s,Rock.Basalt,4);
            }
            for(int i=0;i<81;i++)
            {
                int k=site.seed+3103*i;
                float x=188*(Rand(k)-.5f),y=136+Rand(k+2)*14+7*Sin(.031f*x);
                float r=2+12*Sq(Rand(k+5));
                var bed=site.SampleBed(x,y);
                if(Liquid(bed.Kind))continue;
                float ht=5+r*(1.14f+Rand(k+6));
                Prism(x,y,Max(0,bed.Z-r*.68f),ht,r,k,Rock.Basalt,2);
            }
            for(int i=0;i<13;i++)
            {
                int s=site.seed+5707*i;
                float x=-72+i*13.5f,y=128+12*Cos(x*.02f);
                float z=46+21*Cos(.023f*x)+5*Rand(s);
                float thickness=32+15*Rand(s+14);
                Prism(x,y,z,thickness,17+8*Rand(s+16),s+2,Rock.Basalt,-8,1.42f,1.84f);
                // Small irregular caps, loose sharp corners and a broken lip.
                for(int j=0;j<8;j++)
                {
                    int k=s+29*j;
                    float r=4+8*Rand(k+6);
                    float u=x+(Rand(k)-.5f)*27;
                    float v=y+(Rand(k+3)-.5f)*27;
                    Prism(u,v,z+thickness-8,8+r*Rand(k+35)*1.5f,r,k+771,Rock.Basalt,3,1.24f);
                }
            }
        }

        void Deposit(V v,Rock kind,int key)
        {
            bool glass=kind==Rock.Glass;
            // Bedrock, angular scree, then the exposed mineral seams.
            // They overlap in depth so the fragments sink into the ground.
            for(int i=0;i<101;i++)
            {
                int s=key+i*2923+7;
                float angle=Tau*Rand(s+1),dist=Sqrt(Rand(s+2));
                var (sn,cs)=SinCos(angle);
                float x=v.X+cs*dist*(glass?67:55),y=v.Y+sn*dist*(glass?33:26);
                var bed=site.SampleBed(x,y);
                if(Liquid(bed.Kind))continue;
                float size=1+(1-dist)*(glass?26:15)*(.5f+Rand(s+6))+(Rand(s+4)*4);
                float height=1+size*(.51f+.81f*Rand(s+5));
                Prism(x,y,Max(0,bed.Z-.33f*height),height,size,s,
                    i%7==0?kind:Rock.Basalt,(Rand(s)-.5f)*6);
            }
            int count=glass?21:48;
            for(int i=0;i<count;i++)
            {
                int s=key+i*137;
                float a=Tau*Rand(s+9),d=Sqrt(Rand(s));
                var (sn,cs)=SinCos(a);
                float x=v.X+cs*d*(glass?43:32),y=v.Y+sn*d*(glass?22:14);
                float bottom=Max(0,site.SampleBed(x,y).Z-4);
                float size=glass?8+14*Rand(s+1):3+7*Rand(s+1);
                float height=glass?13+49*(1-d)*(.48f+1.12f*Rand(s+5))+19*Rand(s+10):
                    7+24*(1-d)*(.62f+Rand(s+5))+6*Rand(s+9);
                Prism(x,y,bottom,height,size,s,kind,glass?cs*height*.29f-4:cs*8,.73f+Rand(s+12)*.51f,
                    glass?.71f+.32f*Rand(s+17):.86f);
            }
        }

        internal void Sculpt()
        {
            var config=site.Settings;
            if(config.Columns)Colonnade();
            if(config.Shelf)Shelf();
            if(config.Arch)Arch();
            if(config.Cascades)
            {
                // Flank the molten steps with clusters of broken basalt.
                for(int i=0;i<116;i++)
                {
                    int k=site.seed+i*9901;
                    float y=23+Rand(k+9)*115;
                    float x=Chute(y)+(i%2==0?1:-1)*(29+23*Rand(k)+.11f*y);
                    var bed=site.SampleBed(x,y);
                    if(Liquid(bed.Kind))continue;
                    float r=3+12*Pow(Rand(k+2),2);
                    Prism(x,y,Max(0,bed.Z-r*.94f),r*(1.62f+Rand(k+6)),r,k,Rock.Basalt,4);
                }
            }
            if(config.Caldera)
            {
                // The black core breaks the surface. A ring of liquid remains.
                for(int i=0;i<53;i++)
                {
                    int k=site.seed+i*8531;
                    var (sn,cs)=SinCos(Tau*Rand(k));
                    float r=Sqrt(Rand(k+5));
                    float x=Cone.X+12+cs*r*33,y=Cone.Y+8+sn*r*14;
                    float size=4+10*Rand(k+19);
                    Prism(x,y,73,10+(1-r)*27+10*Rand(k+21),size,k,Rock.Basalt,5*(cs-.5f));
                }
                for(int i=0;i<128;i++)
                {
                    int k=site.seed+i*2063;
                    float a=Tau*(i+Rand(k)*.69f)/128;
                    var (sn,cs)=SinCos(a);
                    float radius=.56f+Rand(k+3)*.17f;
                    float x=Cone.X+233*cs*radius,y=Cone.Y+99*sn*radius;
                    Bed bed=site.SampleBed(x,y);
                    if(bed.Kind!=Rock.Rim)continue;
                    float z=Max(0,bed.Z-23);
                    Prism(x,y,z,22+Rand(k+1)*(sn>0?19:45),10+16*Rand(k+2),k,Rock.Basalt,7*cs);
                    for(int j=0;j<3;j++)
                    {
                        int gl=k+j*117;
                        float radial=.76f+.23f*Rand(gl+15);
                        float u=Cone.X+233*cs*radial,v=Cone.Y+99*sn*radial;
                        var toe=site.SampleBed(u,v);
                        float r=3+Rand(gl+42)*9;
                        if(toe.Kind==Rock.Rim)Prism(u,v,Max(0,toe.Z-1.12f*r),r*(1.4f+Rand(gl+13)),r,gl,Rock.Basalt,5*cs);
                        for(int n=0;n<3 && sn>-.33f;n++)
                        {
                            int s=gl+37*n;
                            float ex=u+cs*(24+31*Rand(s+3)),ey=v+sn*(9+18*Rand(s+4));
                            var soil=site.SampleBed(ex,ey);
                            if(soil.Fade<.05f || Liquid(soil.Kind) || Rand(s+49)<.29f)continue;
                            float grit=1.52f+6.11f*Sq(Rand(s+5));
                            Prism(ex,ey,Max(0,soil.Z-.6f*grit),grit*(.85f+Rand(s+6)),grit,s,Rock.Basalt,2);
                        }
                    }
                }
            }
            int budget=(int)(config.Detail*(620+8*site.quality.CoverPercent));
            for(int i=0;i<budget;i++)
            {
                int k=site.seed+147173*i;
                float x=1230*(Rand(k)-.48f),y=37+365*Rand(k+3);
                float d=Lake(x,y);
                if(d< -45 || d>83)continue;
                if(config.Cascades && y is >122 and <182 && Abs(x-Impact[2].X)<39)continue;
                Bed bed=site.SampleBed(x,y);
                if(bed.Kind is Rock.Sheet or Rock.Pool or Rock.Rim || bed.Fade<.48f)continue;
                if(d< -18 && Rand(k+49)>.19f)continue;
                if(Abs(x-118)<95 && y>295)continue;
                float size=i<620?4+16*Pow(Rand(k+12),2.6f):1.4f+5*Rand(k+8);
                float ht=size*(.52f+1.3f*Rand(k+4))+2;
                if(x>316 && x<528 && y<163)ht*=1.74f;
                Prism(x,y,Max(0,bed.Z-.32f*ht),ht,size,k,Rock.Basalt,(Rand(k+37)-.5f)*size);
            }
            if(config.Obsidian)for(int i=0;i<GlassSites.Length;i++)Deposit(GlassSites[i],Rock.Glass,site.seed+i*67631);
            if(config.Sulphur)for(int i=0;i<YellowSites.Length;i++)Deposit(YellowSites[i],Rock.Crystal,site.seed+6191+i*319);
        }
    }
}
#endif
