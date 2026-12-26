#if NEX_BETA
using System;
using System.Collections.Generic;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

// Scene dressing has its own register. Benches, signposts and flags never inflate
// the list of 252 mapped buildings and 100 additional building designs.
internal sealed partial class CivicMesh
{
    internal static readonly Dictionary<string,CivicPlan> Streetscape=StreetStock();
    static Dictionary<string,CivicPlan> StreetStock()
    {
        var d=new Dictionary<string,CivicPlan>(StringComparer.OrdinalIgnoreCase);
        void Add(string id,string name,int w=1,int h=1)=>d.Add(id,new(id,name,w,h,"Street",1));
        foreach(string id in new[]{"CAPARK01","CAPARK04","CAPARK05","CAPARK06"})Add(id,"Park bench");
        Add("CAPARK02","Swings",2,1);
        Add("CAPARK03","Roundabout",2,2);
        Add("CAMISC01","Barrels");
        Add("CAMISC02","Barrel");
        Add("CAMISC03","Refuse container");
        Add("CAMISC04","Post box");
        Add("CAMISC05","Stacked pipe");
        Add("CAURB02","Hydrant");
        Add("GALITE","Street light");
        Add("CIVILAMP","Quay light");
        AddStreetDetails(d);
        Add("CIVIPIT","Tree grate");
        Add("CIVIBED","Shrub planter");
        Add("CIVIPOST","Bollards");
        for(int i=0;i<8;i++)Add("CIVICAR"+i,"Parked vehicle");
        foreach(string country in new[]{"US","UK","RU","FR","GE","CU","SK","LB","PO"})
            Add("CA"+country+"FGL","Flag");
        return d;
    }

    void TimberSeat(float x,float y,float z,bool swap,bool reversed)
    {
        V P(float a,float b,float h)=>swap?new(x+(reversed?-b:b),y+a,z+h):new(x+a,y+(reversed?-b:b),z+h);
        const int iron=0x343e39;
        for(int i=-1;i<=1;i+=2)
        {
            float p=i*6.2f;
            foreach(int j in new[]{-1,1})
            {
                Beam(P(p,j*2.1f,.29f),P(p,j*1.55f,3.25f),.35f,iron);
                Beam(P(p-.58f,j*2.17f,.19f),P(p+.58f,j*2.17f,.19f),.29f,iron);
            }
            Beam(P(p,-2.35f,3.2f),P(p,2.35f,3.2f),.32f,iron);
            Beam(P(p,-1.87f,3),P(p,-2.63f,7.33f),.29f,iron);
            Beam(P(p,-2.12f,5),P(p,1.9f,5),.27f,iron);
            Beam(P(p,1.89f,3.2f),P(p,1.9f,5),.24f,iron);
        }
        for(int j=0;j<8;j++)
        {
            float b=j<4?j*1.14f-1.71f:-2.05f-.18f*(j-4);
            float h=j<4?3.56f:4.24f+.91f*(j-4);
            int color=Shade(0xa37a50,.88f+.2f*R());
            Beam(P(-8,b,h),P(8,b,h),j<4?.46f:.37f,color);
        }
        Beam(P(-6.4f,-1.45f,2.16f),P(6.4f,-1.45f,2.16f),.24f,iron);
    }

    void StreetLamp(float x,float y)
    {
        const int paint=0x36413f;
        Tube(x,y,0,2.56f,2.36f,.63f,0x888375,12,Stone);
        Tube(x,y,.61f,1.74f,1.31f,4.22f,paint,12);
        Tube(x,y,4.8f,1.34f,.83f,1.65f,paint,12);
        Tube(x,y,6.38f,.71f,.43f,18.28f,paint,10);
        foreach(float z in new[]{1.58f,5.6f,18.34f,23.21f})
            Tube(x,y,z,z<6?1.57f:.91f,z<6?1.42f:.87f,.59f,0x53554b,12);
        for(int i=-1;i<=1;i++)
        {
            float a=x+3.91f*i,b=y-.61f*i,h=i==0?24.45f:21.85f;
            if(i!=0)
            {
                Beam(new(x,y,18.13f),new(a,b,h-1.65f),.35f,paint);
                Beam(new(a,b,h-1.74f),new(a,b,h),.37f,paint);
                Beam(new(a,b,h-.32f),new(x,y,h-.32f),.24f,paint);
            }
            Tube(a,b,h,1.22f,1.07f,.66f,paint,8);
            Tube(a,b,h+.58f,1.06f,1.55f,3.48f,0xdacbaa,6,Light);
            Tube(a,b,h+4,1.93f,.36f,1.39f,paint,8);
            Tube(a,b,h+5.34f,.3f,.1f,.94f,paint,6);
            for(int j=0;j<4;j++){
                float u=Cos(j*PI/2),v=Sin(j*PI/2);
                Beam(new(a+u,b+v,h),new(a+u*1.49f,b+v*1.49f,h+4),.14f,paint);
            }
        }
    }

    static int FlagColor(string nation,float u,float v)
    {
        const int red=0xb52e32,blue=0x244579,white=0xe3dfcf;
        float a=Abs(2*u-1),b=Abs(2*v-1);
        switch(nation)
        {
            case "GE":return v<.333f?0x28282a:v<.667f?red:0xd6a533;
            case "FR":return u<.333f?blue:u<.667f?white:red;
            case "RU":return v<.333f?white:v<.667f?blue:red;
            case "PO":return v<.5f?white:red;
            case "UK":return a<.102f||b<.19f?red:a<.167f||b<.32f?white:Abs(a-b)<.065f?red:Abs(a-b)<.203f?white:blue;
            case "US":
                if(u<.41f && v<.54f)return F(u*17)<.38f && F(v*9)<.53f?white:blue;
                return (int)(v*13)%2==0?red:white;
            case "CU":return u*2.24f+b<1?Abs(u-.16f)<.051f && b<.17f?white:red:(int)(v*5)%2==0?blue:white;
            case "LB":return 0x34704d; // Historical flag used by this theatre.
            default:
                if(Abs(a-.6f)<.13f && Abs(b-.64f)<.22f)return 0x323533;
                if(a*a*2.25f+b*b>.25f)return white;
                return v<.5f+.093f*Sin(u*18.85f)?red:blue;
        }
    }
    void CivicFlag()
    {
        Box(9,9,0,12,12,.81f,0xa59d8c,Stone);
        Box(10.3f,10.3f,.8f,9.4f,9.4f,.77f,0xb6af9e,Stone);
        Tube(15,15,1.5f,2.48f,1.41f,2.68f,0x71716b);
        Tube(15,15,4,.62f,.37f,43,0xb3afa1);
        Tube(15,15,47,.85f,.28f,1.34f,0xc5a360);
        string country=plan.Id.Substring(2,2);
        V P(float u,float v)=>new(15-u*17.7f,15+u*6.4f+1.15f*Sin(u*Tau*1.17f+.63f*v)*u,
            45.63f-v*10.57f-2.36f*u+u*Sin(u*Tau*1.91f+.8f*v));
        const int cols=48,rows=26;
        for(int i=0;i<cols;i++)for(int j=0;j<rows;j++)
        {
            float a=(float)i/cols,b=(float)j/rows,c=(i+1f)/cols,d=(j+1f)/rows;
            Poly(P(a,b),P(c,b),P(c,d),P(a,d),FlagColor(country,(a+c)*.5f,(b+d)*.5f),Canvas);
        }
    }

    // Static preview scenery only. The game unit catalogue is never queried.
    void ParkedCar(int index)
    {
        bool swapped=index>=4,van=index%4==2,reverse=index%3==1;
        int body=(index%4) switch{0=>0x455358,1=>0x7c3a2f,2=>0xd0cdc2,_=>0x687577};
        float length=van?21.47f:18.12f,width=van?8.64f:7.66f;
        V along=(swapped?V.UnitY:V.UnitX)*(reverse?-1:1),across=swapped?V.UnitX:V.UnitY;
        V mid=new(15,15,0);
        V P(float a,float b,float z)=>mid+along*a+across*b+V.UnitZ*z;
        void Part(float a,float b,float z,float l,float w,float h,int c,byte mat=Metal)
        {
            var p=P(a,b,z);Box(p.X-(swapped?w:l)/2,p.Y-(swapped?l:w)/2,z,swapped?w:l,swapped?l:w,h,c,mat);
        }
        Part(0,0,.91f,length-.54f,width,1.63f,body);
        Part(0,0,2.54f,length,width-.34f,.74f,body);
        Part(0,0,1.08f,length+.24f,width+.12f,.41f,0x343638);
        float roof=van?8.28f:5.93f,rear=van?-length*.47f:-4.86f,front=van?4.33f:2.87f;
        float p0=van?rear:-6.91f,p1=van?6.96f:5.96f;
        float low=width*.43f,high=width*.355f;
        Part((rear+front)*.5f,0,roof,front-rear,2*high,.41f,body);
        for(int i=-1;i<=1;i+=2)
        {
            float a=i>0?p1:p0,b=i>0?front:rear;
            Poly(P(a,-low,3.25f),P(a,low,3.25f),P(b,high,roof),P(b,-high,roof),0x354d57,van && i<0?Metal:Glass);
            Poly(P(p0,low*i,3.25f),P(p1,low*i,3.25f),P(front,high*i,roof),P(rear,high*i,roof),0x304451,Glass);
            if(van)Part(-3.98f,0,3.21f,11.98f,width-.61f,roof-3.12f,body);
            Beam(P(a,low,3.25f),P(b,high,roof),.19f,body);
            Beam(P(a,-low,3.25f),P(b,-high,roof),.19f,body);
            Beam(P(.1f,i*low,3.25f),P(.1f,i*high,roof),.21f,body);
            for(int k=-1;k<=1;k+=2)
            {
                float longitudinal=length*.328f*k;
                Part(longitudinal,i*width*.48f,0,2.78f,.94f,2.37f,0x272726);
                Part(longitudinal,i*width*.547f,.61f,1.36f,.14f,1.19f,0x949389);
                Part(k*length*.5f,i*width*.31f,2.28f,.19f,1.63f,.7f,k==1?0xd7d1b7:0x9b3022);
            }
        }
        Part(length*.51f,0,1.74f,.17f,2.21f,.66f,0xbeae84);
    }

    void StreetObject()
    {
        float x=W*.5f,y=H*.5f;
        if(plan.Id.StartsWith("CIVICAR",StringComparison.Ordinal)){ParkedCar(plan.Id[^1]-'0');return;}
        switch(plan.Id)
        {
            case "CAPARK01":case "CAPARK04":case "CAPARK05":case "CAPARK06":
                TimberSeat(x,y,0,plan.Id[^1] is '5' or '6',plan.Id[^1] is '4' or '5');break;
            case "CAPARK02":
                foreach(int i in new[]{-1,1})
                {
                    float u=x+i*17;
                    Beam(new(u,y-8,0),new(u,y,22),.54f,0x4a6567);
                    Beam(new(u,y+8,0),new(u,y,22),.54f,0x4a6567);
                    Beam(new(u,y-4,11),new(u,y+4,11),.47f,0x81534c);
                    float s=x+i*7.9f;
                    for(int j=-1;j<=1;j+=2)Beam(new(s+j*2.91f,y,22),new(s+j*2.73f,y-.71f,3),.14f,Steel);
                    Box(s-3.12f,y-2.13f,2.74f,6.24f,2.85f,.53f,0x785244,Timber);
                }
                Beam(new(x-18,y,22),new(x+18,y,22),.73f,0x805e48);break;
            case "CAPARK03":
                Tube(x,y,0,2.62f,2.46f,11.17f,0x706455);
                Tube(x,y,1.3f,15,15,1.6f,0x6c6a5e,24,Timber);
                for(int j=0;j<6;j++){
                    float a=j*Tau/6;
                    var p=new V(Cos(a),Sin(a),0);
                    V at=new(x,y,0);
                    Beam(at+p*4+V.UnitZ*9,at+p*13+V.UnitZ*9,.4f,0x99603c);
                    Beam(at+p*13+V.UnitZ*3,at+p*13+V.UnitZ*9,.46f,0x936043);
                    Beam(at+p*4+V.UnitZ*3,at+p*4+V.UnitZ*9,.41f,0x936043);
                }
                break;
            case "CAURB02":
                Tube(x,y,0,1.6f,1.6f,6.36f,0x9b382a);
                Tube(x,y,6.36f,1.97f,.49f,1.21f,0xb64430);
                Beam(new(x-2.59f,y,4),new(x+2.59f,y,4),.84f,0xa33929);
                Tube(x,y,5.53f,1.87f,1.92f,.44f,0x665343);break;
            case "GALITE":case "CIVILAMP":StreetLamp(x,y);break;
            case "CIVIPIT":
                x+=8.92f;y+=8.92f;
                Box(x-6,y-6,0,12,12,.32f,0x7a7667,Stone);
                Box(x-5.37f,y-5.37f,.31f,10.74f,10.74f,.13f,0x463a2d,Asphalt);
                for(int j=0;j<16;j++){
                    float a=j*Tau/16;
                    V r=new(Cos(a),Sin(a),0);
                    float extent=5.22f/Max(Abs(r.X),Abs(r.Y));
                    V b=new(x,y,.58f);
                    Beam(b+r*2.58f,b+r*extent,.18f,0x464944);
                }
                break;
            case "CIVIBED":Planter(x-10,y-3,0,20,6,2.15f);break;
            case "CIVIPOST":
                for(int i=-1;i<=1;i++){
                    float a=x+i*9;
                    Tube(a,y,0,1.06f,.7f,5.42f,0x353d3e,12);
                    Tube(a,y,4.41f,.83f,.89f,.43f,0xb7ab8c,12);
                }
                break;
            case "CAMISC01":case "CAMISC02":
                for(int j=0;j<(plan.Id[^1]=='1'?5:1);j++)
                {
                    float a=j==0?x:x+(j%2==0?-4.41f:4.41f),b=j==0?y:y+(j<=2?4.41f:-4.41f);
                    Tube(a,b,0,2.86f,2.86f,7.21f,j%2==0?0x904e39:0x4f615e,14,Rusted);
                    for(int i=0;i<3;i++)Tube(a,b,.53f+i*3.19f,3,3,.29f,0x54554b,14);
                    Tube(a+1.27f,b,7.24f,.4f,.4f,.2f,0x302f2b,8);
                }
                break;
            case "CAMISC03":
                foreach(int i in new[]{-1,1})foreach(int j in new[]{-1,1})
                    Box(x+i*6,y+j*3,.06f,.68f,.91f,1.47f,Dark,Metal);
                Box(x-8,y-4.34f,1.33f,16,8.68f,8.14f,0x49655c,Ribbed);
                Box(x-8.42f,y-4.7f,9.46f,16.84f,9.4f,.66f,0x343d39,Metal);
                for(int i=0;i<10;i++)Box(x-7.7f+i*1.68f,y-4,10.12f,.41f,8,.21f,Dark,Metal);
                Box(x-2,y+4.38f,5,4,.12f,2.21f,0xb8b19a,Metal);break;
            case "CAMISC04":
                Box(x-2.61f,y-2.2f,.02f,5.22f,4.41f,.92f,Steel,Metal);
                Box(x-2.36f,y-2,.94f,4.73f,4,7.7f,0x3a505b,Metal);
                Box(x-2.41f,y-2.21f,8.51f,4.82f,4.42f,.88f,0x4c626d,Metal);
                Box(x-1.81f,y+2,6.48f,3.62f,.14f,.81f,Dark,Metal);
                Box(x-1.21f,y+2.07f,4.29f,2.42f,.17f,1.17f,0xc5c4a9,Metal);break;
            case "CAMISC05":
                for(int j=0;j<3;j++)for(int i=0;i<3-j;i++)
                {
                    V c=new(x,y+(i-1)*4.21f+j*2.11f,2+j*3.48f);
                    for(int k=0;k<16;k++){
                        V R(int a)=>new(0,Cos(Tau*a/16),Sin(Tau*a/16));
                        var m=V.UnitX*12;
                        Poly(c-m+R(k)*2,c+m+R(k)*2,c+m+R(k+1)*2,c-m+R(k+1)*2,0x977460,Rusted);
                        Poly(c+m+R(k)*2,c+m+R(k+1)*2,c+m+R(k+1)*1.49f,c+m+R(k)*1.49f,0xb39a82,Metal);
                        faces.Add(new(c+m,c+m+R(k)*1.49f,c+m+R(k+1)*1.49f,0x24272a,Metal));
                    }
                }
                break;
            default:if(!StreetDetail(x,y))CivicFlag();break;
        }
    }
}
#endif
