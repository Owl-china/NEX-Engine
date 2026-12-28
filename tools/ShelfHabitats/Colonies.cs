using System.Numerics;
using static System.MathF;

internal sealed partial class Bake
{
    readonly record struct Garden(float X,float Y,float Ground,float Size,int Kind);
    float plane;
    static Vector2 V(float x,float y)=>new(x,y);
    void Colonise()
    {
        List<Garden> gardens=[];
        var kinds=form switch{
            0=>"0130221300122023", 1=>"2101211202311030", 2=>"2020020303121201", 3=>"3323230220101203",
            4=>"3333333233333330", 5=>"0001002013010302", 6=>"2232323320302332", _=>"1110300111021230"};
        for(int n=0;n<kinds.Length;n++){
            int kind=kinds[n]-'0';
            float s=R(.65f,1.05f)*(n<4?1.18f:n>=10?.57f:.93f);
            for(int trial=0;trial<65;trial++){
                var a=outcrops[I(0,outcrops.Count-1)];
                float x=a.X+R(-1,1)*a.Z,ground=a.Y+R(-.34f,.67f)*a.Z;
                int ix=(int)(x*S),iy=(int)(ground*2*S);
                float h=Height(ix,iy);
                if(h<3.75f && (kind!=3 || trial<25))continue;
                float y=ground-.866f*h;
                if(y<24+48*s||x<36||x>W-36||y>H-25)continue;
                if(depth[(int)(y*S)*X+ix]>ground+4)continue;
                if(gardens.Any(p=>Square((p.X-x)/29)+Square((p.Y-y)/25)<Square((s+p.Size)*.78f)))continue;
                gardens.Add(new(x,y,ground,s,kind));
                break;
            }
        }
        foreach(var g in gardens.OrderBy(g=>g.Ground)) {
            plane=g.Ground+4;
            // Root contact, soft penumbra and dappled shade from the crown.
            for(int i=0;i<8;i++){
                float t=i/7f;
                Ellipse(g.X+t*21*g.Size,g.Y+t*9*g.Size,(12+t*8)*g.Size,(6+t*3)*g.Size,
                    C(0x05101a),(.48f-.31f*t),.08f,true);
            }
            Ellipse(g.X+2*g.Size,g.Y+1*g.Size,13*g.Size,4.2f*g.Size,C(0x080f19),.91f,.08f,true);
            switch(g.Kind){
                case 0: Plates(g.X,g.Y,g.Size);break;
                case 1: Tubes(g.X,g.Y,g.Size);break;
                case 2: Fan(g.X,g.Y,g.Size);break;
                default:Fronds(g.X,g.Y,g.Size);break;
            }
            // Attached rubble hides hard cut-offs at the base of each colony.
            for(int i=0;i<11;i++){
                float t=Hash(i,(int)g.X),dx=t*g.Size*24;
                float r=(1.9f+Hash(i,(int)g.Y)*2.5f)*g.Size;
                Ellipse(g.X+dx,g.Y+g.Size*1.4f,r,r*.68f,C(0x102a2d),.74f);
                Ellipse(g.X+dx-r*.27f,g.Y+g.Size*.8f,r*.79f,r*.48f,C(0x6c8b79),.61f);
            }
        }
    }
    static float Square(float u)=>u*u;
    void Ink(int x,int y,Vector3 c,float a=1){
        if((uint)x>=X||(uint)y>=Y||depth[x+y*X]>plane+4)return;
        Put(x,y,c,a);
    }
    void Ellipse(float x,float y,float rx,float ry,Vector3 col,float a,float slope=0,bool diffuse=false)
    {
        for(int i=(int)((x-rx)*S);i<=(x+rx)*S;i++){
            float dx=i*(1f/S)-x,q=1-Square(dx/rx);
            if(q<=0)continue;
            float h=ry*Sqrt(q),center=y+dx*slope;
            for(int j=(int)Ceiling((center-h)*S);j<=(center+h)*S;j++){
                float w=q-Square((j*(1f/S)-center)/ry);
                Ink(i,j,col,a*(diffuse?Sat(w):1));
            }
        }
    }
    void Stroke(Vector2 p,Vector2 q,float a,float b,Vector3 dark,Vector3 bright)
    {
        Vector2 d=q-p;
        float inv=1/Max(.001f,d.LengthSquared()),len=Sqrt(inv),r=Max(a,b)+.4f;
        int x0=(int)((Min(p.X,q.X)-r)*S),x1=(int)((Max(p.X,q.X)+r)*S);
        int y0=(int)((Min(p.Y,q.Y)-r)*S),y1=(int)((Max(p.Y,q.Y)+r)*S);
        for(int i=x0;i<=x1;i++)for(int j=y0;j<=y1;j++){
            Vector2 v=V(i*(1f/S),j*(1f/S))-p;
            float t=Sat(Vector2.Dot(v,d)*inv),w=float.Lerp(a,b,t);
            float distance=(v-d*t).Length();
            if(distance>w+.25f)continue;
            float angular=(d.X*v.Y-d.Y*v.X)*len/Max(.25f,w);
            Ink(i,j,Vector3.Lerp(dark,bright,Sat(.51f-.48f*angular)),Sat(.5f+(w-distance)*S));
        }
    }
    void Plates(float x,float y,float s)
    {
        float phase=R(0,Tau),slope=R(-.24f,.2f),hue=R(-.6f,1);
        Vector3 blue=C(0x6952ce)+V3(25,-6,13)*hue;
        int layers=I(3,5);
        for(int i=0;i<layers;i++){
            float a=phase+2.5f*i;
            float r=R(14,23)*s*(1-.064f*i);
            float cx=x+Cos(a)*10*s,cy=y-s*(4+6.1f*i)+Sin(a)*s*3;
            float t=R(0,6),skew=slope+R(-.14f,.14f),flatten=R(.39f,.52f);
            Ellipse(cx+2,cy+3*s,r*.92f,r*.44f,C(0x102038),.76f,skew,true);
            var tint=blue*R(.84f,1.07f);
            for(int j=(int)((cy-r-.5f)*S);j<=(cy+r+2)*S;j++)
            for(int k=(int)((cx-1.34f*r)*S);k<=(cx+1.34f*r)*S;k++){
                float u=(k*(1f/S)-cx)/r,v=(j*(1f/S)-cy)/r;
                float theta=Atan2((v-u*skew)/flatten,u);
                float ripples=.061f*Sin(6*theta+t)+.039f*Cos(13*theta-2*t)+.024f*Sin(19*theta+t);
                float rad=1+.095f*Cos(theta*3+t)+ripples;
                float vv=(v-u*skew+.55f*ripples)/flatten;
                float d=Sqrt(u*u+vv*vv)/rad;
                if(d>=1){
                    if(vv>0 && Sqrt(u*u+Square(vv-.25f))/rad<.99f)Ink(k,j,C(0x25164c)*(.9f+.27f*Cos(19*theta)));
                    continue;
                }
                float bumps=.049f*Hash(k,j)+.06f*Sin(theta*47+d*6)+.044f*Sin(d*36+theta);
                float light=.59f+.49f*d-.16f*u-.1f*vv+bumps+1.05f*ripples;
                var col=tint*light;
                col=Vector3.Lerp(col,C(0xa995fa),.83f*Ease((d-.84f)*7));
                col=Vector3.Lerp(C(0x28205e),col,Ease(d*2.7f+.15f));
                Ink(k,j,col);
            }
            for(int p=0;p<22;p++){
                float ang=R(0,Tau),rr=R(.51f,.84f)*r;
                float dx=Cos(ang)*rr,dy=Sin(ang)*rr*flatten+dx*skew;
                Ellipse(cx+dx,cy+dy,.44f,.38f,C(0xc1b7f2),R(.17f,.42f));
            }
        }
    }
    static Vector3 V3(float a,float b,float c)=>new(a,b,c);
    void Tubes(float x,float y,float s)
    {
        int count=I(4,7);float phase=R(0,Tau);
        for(int i=0;i<count;i++){
            float theta=i*2.4f+phase,side=Cos(theta);
            float r=R(4.2f,7.1f)*s,h=R(27,51)*s*(1-.51f*i/count);
            float cx=x+side*6*s,cy=y+(i-1)*s*.8f;
            float bend=side*R(6,16)*s,ax=cx+bend,ay=cy-h;
            float slope=R(-.25f,.17f);
            var ochre=U()<.45f?C(0xe38b29):C(0xf3b537);
            var shade=C(0x3b2316);
            for(int row=(int)(ay*S);row<=(cy+1)*S;row++){
                float t=Sat((cy-row*(1f/S))/h);
                float off=cx+bend*(.73f*t+.27f*t*t);
                float w=r*(.58f+.34f*t+.08f*Pow(t,9)+.034f*Sin(t*12+theta));
                for(int k=(int)Ceiling((off-w)*S);k<=(off+w)*S;k++){
                    float u=(k*(1f/S)-off)/w;
                    float shine=Sat(.56f+.37f*Sqrt(Sat(1-u*u))-.45f*u);
                    float pits=Hash((int)(k*.45f),(int)(row*.44f));
                    float light=(.04f+.96f*Pow(t,.80f))*shine+.19f*Hash(k,row)+.055f*Sin(12*u);
                    if(pits<-.4f)light-=.23f;
                    Ink(k,row+(int)((k-ax*S)*slope),Vector3.Lerp(shade,ochre,light));
                }
            }
            Ellipse(ax,ay,r,r*.52f,C(0xffcf46),1,slope);
            Ellipse(ax+.14f*r,ay-.04f*r,r*.72f,r*.36f,C(0x985620),1,slope);
            Ellipse(ax+.19f*r,ay+.04f*r,r*.59f,r*.25f,C(0x3e2715),1,slope);
            Ellipse(ax-.42f*r,ay-.39f*r,r*.39f,.62f,C(0xffee93),.97f,slope-.16f);
        }
    }
    void Fan(float x,float y,float s)
    {
        float flow=R(-.32f,.43f);
        var baseCol=U()<.58f?C(0xf04030):C(0xf86530);
        var root=V(x,y);var fork=root+V(flow*7,-8)*s;
        Stroke(root,fork,s*2.65f,s*1.72f,C(0x441f23),baseCol*.78f);
        void Branch(Vector2 start,float yaw,float step,float radius,int level)
        {
            Vector2 vec=V(Sin(yaw)+flow*.28f,-Cos(yaw));
            var end=start+step*vec;
            var mid=(start+end)*.5f+V(R(-1.5f,1.5f),R(-.7f,.7f))*s;
            var tint=baseCol*R(.8f,1.17f);
            var dark=tint*.55f;
            Stroke(start,mid,radius,radius*.94f,dark,tint);
            Stroke(mid,end,radius*.94f,radius*.77f,dark,tint);
            if(level<=0){
                Ellipse(end.X,end.Y,s*.86f,s*.7f,C(0xffab6e),.85f);
                return;
            }
            float turn=R(.19f,.61f);
            float w=Max(.31f,radius*.71f);
            Branch(end,yaw*.76f-turn,step*R(.68f,.96f),w,level-1);
            Branch(end,yaw*.77f+turn,step*R(.75f,.98f),w,level-1);
            if(U()<.19f)Branch(mid,yaw+R(-1,1),step*.74f,w*.75f,level-1);
        }
        int n=I(4,6);
        for(int i=0;i<n;i++)Branch(fork,-1.24f+2.48f*i/(n-1)+R(-.12f,.12f),s*R(10,14),s*R(1.12f,1.8f),I(2,3));
    }
    void Fronds(float x,float y,float s)
    {
        var root=V(x,y);float bend=R(-14,18);
        int count=I(10,17);
        for(int i=0;i<count;i++){
            float h=R(27,59)*s*(1-.39f*i/count),amp=R(-.77f,.79f),w=R(1.8f,4.28f)*s,phase=R(0,Tau);
            float wide=R(.5f,1.3f);var start=root+V(R(-6,6),R(-2,2))*s;
            Vector2 old=start;
            float prev=.74f*s;
            var green=U()<.48f?C(0x549638):C(0x219552);
            for(int j=1;j<=31;j++){
                float t=j/31f;
                float wave=Sin(t*7+phase);
                var next=start+V(h*t*amp+wave*s*t*6+bend*s*t*t,-h*t*(1-.46f*Abs(amp))+Sin(4*t)*s*3);
                float rad=Max(.15f,w*Pow(Sat(Sin(t*PI)),.73f)*(.64f+.36f*Sin(8*t+phase)));
                var bright=green*(.64f+.41f*t+.33f*wave)*wide+V3(18,19,4)*t;
                Stroke(old,next,prev,rad,C(0x08382f),bright);
                if(rad>1.15f)Stroke(old,next,.37f,.32f,green*.58f,bright*1.23f);
                prev=rad;old=next;
            }
        }
    }
}
