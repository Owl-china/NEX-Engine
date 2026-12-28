using System.Numerics;
using static System.MathF;

internal sealed partial class Bake
{
    // Height and projected depth are separate. Vertical edges hide the far side of a ledge.
    const int D=Y*2;
    readonly float[] z=new float[X*D], shade=new float[X*D], occlusion=new float[X*D];
    readonly List<Vector4> outcrops=[];
    bool Shelf=>form>=8;
    float Height(int i,int j)=>z[Math.Clamp(i,0,X-1)+X*Math.Clamp(j,0,D-1)];
    void FormRidge()
    {
        // Control points (ground x, projected sand y, half-width, relief).
        switch(form){
            case 0: Ridge((67,179,20,12),(150,164,49,31),(229,143,63,59),(323,135,49,35),(424,108,28,16));
                    Ridge((250,156,35,31),(318,193,34,23),(415,211,12,7));break;
            case 1: Ridge((122,100,25,11),(171,153,54,45),(232,178,55,36),(280,190,28,12));
                    Ridge((265,120,27,22),(345,120,39,24),(405,151,21,8));break;
            case 2: Ridge((61,161,16,9),(118,137,41,25),(226,119,34,19),(278,142,60,55),(358,176,56,42),(430,206,19,15));break;
            case 3: Ridge((80,195,24,15),(144,190,42,34),(225,157,45,46),(268,107,38,27),(327,83,16,8));
                    Ridge((300,164,26,22),(369,169,43,26),(423,158,14,8));break;
            case 4: Ridge((73,117,22,7),(137,158,33,19),(181,191,30,11));
                    Ridge((239,110,18,12),(298,126,24,15),(339,156,44,19),(395,186,23,10));break;
            case 5: Ridge((104,146,18,10),(184,123,44,35),(277,127,57,57),(375,94,22,11));
                    Ridge((225,177,29,16),(294,189,40,23),(406,182,20,9));break;
            case 6: Ridge((85,114,26,14),(171,130,38,24),(252,159,32,33),(325,183,29,22),(414,179,15,11));break;
            case 7: Ridge((80,174,14,11),(137,134,36,27),(200,155,43,34));
                    Ridge((283,187,34,18),(346,155,51,44),(408,94,19,10));break;
            case 8: Ridge((55,191,17,17),(139,173,51,43),(250,136,55,68),(362,135,46,51),(454,98,18,13));
                    Ridge((234,197,27,17),(335,176,34,27),(432,159,19,18));break;
            case 9: Ridge((94,107,22,27),(179,129,60,68),(226,166,37,48),(306,210,24,21));
                    Ridge((241,93,21,12),(301,122,47,43),(359,155,42,59),(437,186,27,17));break;
            case 10:Ridge((86,163,28,19),(152,123,36,43),(223,151,62,77),(314,129,53,64),(409,161,34,29));
                    Ridge((145,222,20,12),(202,200,36,37),(260,202,24,26));break;
            case 11:Ridge((64,130,15,9),(177,152,75,62),(238,171,60,42),(278,212,24,15));
                    Ridge((251,90,22,11),(328,106,41,26),(411,146,45,32));break;
            case 12:Ridge((74,208,19,12),(140,173,47,31),(196,121,55,51),(295,94,30,27));
                    Ridge((245,207,36,24),(329,174,62,76),(398,123,39,34),(434,95,19,12));break;
            case 13:Ridge((73,93,16,9),(137,112,34,36),(214,164,52,61),(312,199,39,25),(411,197,19,11));
                    Ridge((240,113,28,17),(318,144,32,39),(429,164,19,13));break;
            case 14:Ridge((53,157,15,9),(143,170,42,32),(207,131,43,53),(287,138,60,83),(386,176,42,34),(455,148,14,7));break;
            default:Ridge((101,195,35,19),(155,135,52,51),(244,106,47,42),(316,126,39,49),(412,109,14,15));
                    Ridge((258,193,29,16),(335,182,52,32),(382,150,28,22));break;
        }
        foreach(var p in outcrops){
            for(int j=0;j<37;j++){
                float t=R(0,Tau),r=R(.55f,1.95f)*p.Z;
                float x=p.X+Cos(t)*r,y=p.Y+Sin(t)*r*.52f;
                float a=1+Pow(U(),4)*9;
                if(j>15){a*=.43f;x+=R(-30,30);y+=R(-14,14);}
                Block(x,y,a,a*R(.57f,1.5f),a*R(.38f,1.34f),t,R(.56f,1.18f));
            }
        }
    }
    void Ridge(params (float x,float y,float w,float h)[] nodes)
    {
        bool slab=form is 8 or 11 or 13 or 15;
        bool column=form is 10 or 14;
        for(int k=1;k<nodes.Length;k++){
            var a=nodes[k-1];var b=nodes[k];
            float dx=b.x-a.x,dy=2*(b.y-a.y),len=Sqrt(dx*dx+dy*dy);
            float theta=Atan2(dy,dx);
            float step=24/len;
            for(float f=0;f<(k==nodes.Length-1?1:1-step*.35f);f+=step*R(.75f,1.25f)){
                float x=a.x+dx*f+R(-6,6),y=a.y+.5f*dy*f+R(-5,5);
                float w=float.Lerp(a.w,b.w,f)*R(.8f,1.12f)*(Shelf?1.02f:1.14f);
                float h=float.Lerp(a.h,b.h,f)*R(.75f,1.23f)*(Shelf?1.16f:1.29f);
                outcrops.Add(new(x,y,w,h));
                Block(x,y,w*.88f,w*.91f,h*.48f,theta,.69f);
                int count=(int)(w*(column?.37f:.21f))+4;
                for(int j=0;j<count;j++){
                    float u=R(0,Tau),v=Sqrt(U());
                    float bx=x+w*v*Cos(u),by=y+w*v*Sin(u)*.5f;
                    float radius=(2+w*R(.18f,.45f))*(1-.45f*v)*(column?.65f:1);
                    float peak=h*R(.68f,1.26f)*(1-.76f*v*v);
                    if(j==0){bx=x;by=y;radius=w*(column?.24f:.53f);peak=h;}
                    Block(bx,by,radius*(slab?1.61f:1),radius*R(.67f,1.37f),peak,
                        theta+R(-.32f,.32f),R(.72f,1.15f));
                }
            }
        }
    }
    void Block(float cx,float cy,float rx,float ry,float h,float angle,float col)
    {
        float span=Max(rx,ry)*1.36f+h*.24f+2;
        int x0=Math.Max(0,(int)((cx-span)*S)),x1=Math.Min(X,(int)((cx+span)*S));
        int y0=Math.Max(0,(int)((2*cy-span)*S)),y1=Math.Min(D,(int)((2*cy+span)*S));
        float co=Cos(angle),sn=Sin(angle),sx=R(-.48f,.48f),sy=R(-.3f,.3f);
        float ch=R(.71f,.98f),taper=R(.75f,1.54f),ty=R(-.16f,.24f),phase=R(0,20);
        bool layered=Shelf&&form%2!=0;
        for(int j=y0;j<y1;j++)for(int i=x0;i<x1;i++){
            float dx=i*(1f/S)-cx,dy=j*(1f/S)-2*cy;
            float u=(dx*co+dy*sn)/rx,v=(dy*co-dx*sn)/ry;
            float dist=Max(Max(Abs(u+v*sx),Abs(v+u*sy)),Max(Abs(u+v)*.72f,Abs(u-v)*ch));
            if(dist>1.19f)continue;
            int p=i+j*X;
            if(z[p]>h*1.4f)continue;
            float kink=.17f*N(i*.027f+phase,j*.026f)+.095f*N(i*.078f,j*.067f)+.034f*N(i*.201f,j*.208f);
            float height=Min(1+ty*u-.12f*v-Abs(u)*.18f, (1-dist+kink)*(2.8f*taper));
            if(height<=.01f)continue;
            float relief=height*h+Min(2,h*.17f)*N(i*.11f,j*.11f);
            relief+=h*(.22f*kink+.055f*N(i*.052f,j*.071f));
            if(layered&&h>12)relief+=.86f*Sin(relief*1.17f+.04f*i-.081f*j);
            if(relief<=z[p])continue;
            z[p]=relief;
            shade[p]=col;
        }
    }
    void Project()
    {
        var shadow=C(Shelf?0x030a13:0x031723);
        var stone=C(Shelf?0x9cb2b8:0x9eb7ad);
        var sun=C(Shelf?0xc5cebd:0xe2d9b5);
        for(int j=0;j<D;j++)for(int i=0;i<X;i++){
            int k=j*X+i;
            float h=z[k];
            if(h<=.08f)continue;
            int reach=(int)(3+Min(83,h*1.32f)*S);
            float a=Sat(h/14);
            for(int r=0;r<reach;r+=2){
                int x=i+(r*3>>2),y=j+r;
                if(x>=X||y>=D)break;
                int p=x+X*y;
                occlusion[p]=Max(occlusion[p],(.29f+.51f*a)*(1-Ease((r/(float)reach-.63f)*2.7f)));
            }
        }
        for(int y=0;y<Y;y++)for(int x=0;x<X;x++){
            int k=x+y*2*X;
            if(occlusion[k]<=0)continue;
            float a=0;
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++)a+=occlusion[Math.Clamp(k+i*5+X*7*j,0,occlusion.Length-1)];
            Put(x,y,shadow,a*.099f);
        }
        for(int i=0;i<X;i++){

            for(int j=1;j<D-1;j++){
                int p=i+j*X;float h=z[p];
                int y=(int)(.5f*j-h*.866f*S);
                if(h<=.07f)continue;
                float dx=(Height(i+2,j)-Height(i-2,j))*.5f,dy=(Height(i,j+2)-Height(i,j-2))*.5f;
                float norm=1/Sqrt(1+dx*dx+dy*dy);
                float light=Sat((dx*.68f+dy*.16f+.79f)*norm);
                float ambient=0;
                for(int r=4;r<=64;r*=2){
                    float block=Max(Max(Height(i-r,j),Height(i+r,j)),Max(Height(i,j-r),Height(i,j+r)));
                    ambient+=Sat((block-h)*1.3f/r);
                }
                float ao=1-.136f*ambient;
                float oc=0;
                for(int r=5;r<=135;r*=3)oc=Max(oc,Sat((Height(i-(int)(.8f*r),j-r)-h)/r*2-.68f));
                float fleck=.115f*Hash(i,j)+.135f*N(i*.22f,j*.23f)+.125f*N(i*.081f,j*.093f);
                float strata=Shelf?.078f*Sin(.93f*h+.12f*i-.04f*j+N(i*.065f,j*.071f)*4):0;
                float lift=Sat(h*.048f);
                float value=(.255f+1.08f*light+fleck+strata+.12f*lift)*shade[p]*ao*(1-.58f*oc);
                value*=.95f+.13f*lift;
                // Tilted bands of limestone and a pale chipped lip catch light above the darker foot.
                float lip=Sat((h-Height(i+3,j+7))*.14f);
                value+=lip*(.16f+.16f*light)*lift*ao;
                value*=.89f+.14f*Sat(h*.09f);
                var rgb=Vector3.Lerp(shadow,stone,Min(1,value))+sun*Min(.33f,Max(0,value-.95f))*.84f;
                float warm=N(i*.036f,j*.043f)+N(i*.012f,j*.017f);
                rgb+=new Vector3(14,6,-4)*warm*value;
                int end=j+1>=D?y:(int)(.5f*(j+1)-z[p+X]*S*.866f);
                // Fill steep rock faces as a continuous wall down to the sand.
                for(int b=Math.Max(0,y);b<=Math.Min(Y-1,Max(y,end));b++){
                    float t=Sat((b-y)*1f/Max(1,end-y));
                    float face=1-.45f*t-.17f*(1-norm);
                    var paint=Vector3.Lerp(shadow,rgb,face);
                    Put(i,b,paint,Sat(h*1.85f));
                    depth[i+X*b]=.5f*j/S;
                }
            }
        }
    }
}
