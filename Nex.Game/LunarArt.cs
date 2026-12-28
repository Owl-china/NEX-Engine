#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector3;

namespace Nex.App;

// 月面物件只生成一次。网格在物体坐标内建模，使用正交深度和三档光源投影。
internal sealed class LunarArt
{
    internal enum Form { Mouth, Lander, Rover, Dish, Base, Solar, Drill, Satellite, Hatch, Ice, Iron, Boulder, Bridge, Beacon, Machine }
    internal sealed record Image(Texture Tex,float Left,float Top,float Width,float Height):IDisposable
    {
        public void Dispose()=>Tex.Dispose();
    }
    private readonly record struct Tri(V A,V B,V C,int Mat);
    private readonly List<Tri> mesh=new();
    private readonly Random rand=new(81294);
    private float yaw;
    private static readonly V X=V.UnitX,Y=V.UnitY,Z=V.UnitZ;
    // 铁钛、火山玻璃、风化陶瓷、铜及设备灯
    private static readonly V[] colors=[new(54,62,76),new(23,28,42),new(167,171,171),new(186,119,56),new(184,190,200),
        new(225,229,228),new(240,137,34),new(31,58,105),new(94,100,112),new(113,185,221),new(225,81,46),
        new(109,82,77),new(98,106,131),new(255,210,111),new(104,129,150),new(195,174,133),new(12,14,21)];
    static V Rad(float t)=>X*Cos(t)+Y*Sin(t);
    private void Q(V a,V b,V c,V d,int mat){ mesh.Add(new(a,b,c,mat)); mesh.Add(new(a,c,d,mat)); }
    private void Block(V p,V x,V y,V z,int m)
    {
        V a=p-x-y-z,b=p+x-y-z,c=p+x+y-z,d=p-x+y-z,t=2*z;
        Q(a,b,c,d,m);Q(a+t,b+t,c+t,d+t,m);
        Q(a,b,b+t,a+t,m);Q(b,c,c+t,b+t,m);Q(c,d,d+t,c+t,m);Q(d,a,a+t,d+t,m);
    }
    private void Box(float a,float b,float c,float x,float y,float z,int m)=>Block(new(a,b,c),X*x/2,Y*y/2,Z*z/2,m);
    private void Rod(V a,V b,float r,int m)
    {
        if(V.DistanceSquared(a,b)<.0001f)return;
        var e=V.Normalize(b-a);var u=V.Normalize(V.Cross(e,Abs(e.Z)>.9f?X:Z));
        Block((a+b)*.5f,u*r,V.Cross(u,e)*r,(b-a)*.5f,m);
    }
    private void Cone(V p,float r,float top,float height,int m,int n=12,float turn=0)
    {
        for(int i=0;i<n;i++)
        {
            V a=Rad(turn+i*Tau/n),b=Rad(turn+(i+1)*Tau/n),t=p+Z*height;
            Q(p+a*r,p+b*r,t+b*top,t+a*top,m);
            mesh.Add(new(t,t+a*top,t+b*top,m));
        }
    }
    private void Band(V p,float r,float breadth,float depth,int mat,int n=48,float fraction=1,float start=0)
    {
        for(int i=0;i<n;i++)
        {
            float t=start+fraction*Tau*(i+.5f)/n;
            var e=Rad(t);
            Block(p+e*r,e*breadth*.5f,Rad(t+PI/2)*((r+breadth*.5f)*Tan(fraction*PI/n)),Z*depth*.5f,mat);
        }
    }
    private void Rock(V p,float r,float h,int mat,int n=7)
    {
        var a=new V[n];var b=new V[n];
        var tip=p+new V(.19f*r,-.12f*r,h);
        for(int i=0;i<n;i++){
            var d=Rad((i+rand.NextSingle()*.25f)*Tau/n);
            a[i]=p+d*r*(.7f+rand.NextSingle()*.48f);
            b[i]=p+d*r*(.38f+rand.NextSingle()*.33f)+Z*h*(.28f+.53f*rand.NextSingle());
        }
        for(int i=0;i<n;i++){int j=(i+1)%n;Q(a[i],a[j],b[j],b[i],mat);mesh.Add(new(b[i],b[j],tip,mat));}
    }
    private void Panels(V p,int count,int rows)
    {
        for(int i=0;i<count;i++)for(int j=0;j<rows;j++){
            var a=p+X*((i-(count-1)*.5f)*23)+Y*(j*19);
            Rod(a-Z*a.Z,a,1.15f,0);
            var d=new V(0,.91f,-.41f);
            Block(a,11*X,10*d,V.Cross(X,d)*1,2);
            for(int k=-2;k<=2;k++)Block(a+X*k*4.25f+Z*1.4f,X*1.94f,d*9.48f,Z*.42f,7);
        }
    }
    private void Human(Form f)
    {
        yaw=f==Form.Dish?-.65f:.49f;
        if(f==Form.Solar){Panels(Z*16,5,3);return;}
        if(f==Form.Satellite){
            yaw=-.47f;Panels(new(-39,0,8),2,1);Panels(new(39,7,4),2,1);
            Rod(-X*47+Z*6,X*48+Z*6,1,8);Cone(V.Zero,14,11,18,3,8);Cone(Z*18,8,9,4,5);return;
        }
        if(f==Form.Rover||f==Form.Machine)
        {
            bool big=f==Form.Machine;
            Box(0,0,10,44,23,10,big?6:2);
            Box(-5,0,18,20,19,11,0);Box(-5,0,24,23,20,3,big?6:5);
            for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j+=2){
                Rock(new V(i*17,13*j,0),8,15,1,10);
                Box(i*17,18*j,7,6,2,6,3);}
            Rod(new(-14,0,14),new(-14,0,39),.85f,0);Box(-14,0,38,8,5,5,5);
            if(big){Rod(new(7,0,18),new(39,0,46),4,6);Rod(new(39,0,46),new(60,0,4),3,8);Box(61,0,4,16,20,9,6);}
            return;
        }
        if(f==Form.Hatch){Cone(V.Zero,36,32,5,0,8);Cone(Z*5,27,26,2,1,8);Band(Z*8,30,2,3,6,8);
            for(int i=-3;i<=3;i++)Box(i*6,0,7,4,36,1,8);return;}
        if(f==Form.Base)
        {
            Box(0,0,6,124,96,11,0);
            for(int i=-1;i<=1;i++){
                Box(i*38,0,23,33,83,28,2);Box(i*38,0,39,28,78,6,5);
                for(int j=-2;j<=2;j++)Box(i*38,15*j,40,33,2,6,8);
                Box(i*38,42,26,30,2,9,1);
                Box(i*38,43.5f,26,24,1,3,13);
                Box(i*38,0,44,6,70,2,6);
            }
            for(int i=0;i<5;i++){
                Box(-37,29-i*15,43,22,11,2,0);
                for(int j=0;j<5;j++)Box(-37,25-i*15+2*j,44,19,.7f,1,8);
            }
            Box(0,54,12,34,22,23,0);Box(0,66,10,20,2,18,1);
            for(int j=-1;j<=1;j+=2){Rod(new(j*57,51,0),new(j*57,51,59),1,5);Box(j*57,51,58,8,6,4,13);}
            return;
        }
        if(f==Form.Dish)
        {
            Cone(V.Zero,25,19,10,2);Cone(Z*10,9,6,34,8);
            V o=Z*40,d=new(0,.78f,.625f),aim=V.Cross(X,d);
            for(int i=0;i<24;i++){
                V Pt(float a)=>o+(X*Cos(a)+d*Sin(a))*36+aim*14;
                var a=Pt(i*Tau/24);var b=Pt((i+1)*Tau/24);
                mesh.Add(new(o,a,b,i%3==0?2:5));Rod(a,b,.8f,0);
                if(i%6==0)Rod(a,o+aim*32,1,8);
            }
            Rod(o+aim*27,o+aim*35,2,6);return;
        }
        if(f==Form.Drill)
        {
            Cone(V.Zero,29,25,8,8);
            for(int i=0;i<4;i++){
                V e=Rad(i*PI/2),d=Rad((i+1)*PI/2);
                Rod(e*21+Z*6,e*7+Z*79,2,6);
                for(int j=0;j<4;j++)Rod(e*(20-j*3)+Z*(j*17+9),d*(17-j*3)+Z*(26+j*17),1,2);
            }
            Cone(Z*5,4,4,74,0);Box(0,0,82,22,22,8,6);return;
        }
        Cone(Z*11,23,17,21,3,8);Cone(Z*32,18,11,17,5,8);Cone(Z*49,10,9,3,8);
        Box(0,16,37,16,4,7,1);Rod(new(9,0,40),new(9,0,68),.7f,8);
        for(int i=0;i<4;i++){
            var d=Rad(i*PI/2);Rod(13*d+25*Z,36*d+Z*3,1.5f,3);Rod(14*d+10*Z,29*d+Z*12,1,8);Cone(36*d,6,4,3,2);
        }
    }
    private void Build(Form f)
    {
        switch(f)
        {
            case Form.Beacon:
                yaw=.49f;
                Box(0,0,3,54,43,6,0);
                Box(0,0,14,42,34,18,4);Box(0,0,24,45,36,3,5);
                Box(0,17,13,22,2,13,1);Box(0,18,17,16,1,2,13);
                for(int i=-1;i<=1;i+=2)Box(15*i,0,26,5,36,2,6);
                Rod(new(-19,-10,25),new(-19,-10,55),1,0);
                Box(-19,-10,55,5,4,4,13);
                break;
            case Form.Bridge:
                Box(0,0,2,58,18,4,8);
                for(int j=-1;j<=1;j+=2)Box(27*j,0,5,3,18,6,6);
                for(int i=-4;i<=4;i++)Box(5*i,0,4,4,17,1,0);
                for(int j=-1;j<=1;j+=2){
                    Box(22*j,0,5,2,13,1,15);
                    Box(27*j,-5,8,3,3,1,13);
                }
                Box(0,7,5,46,1,1,8);
                break;
            case Form.Mouth:
                for(int i=0;i<11;i++){
                    var d=Rad(PI+i*PI/10);
                    Rock(d*47,19,20+rand.NextSingle()*22,8);}
                Cone(Z*.1f,43,40,1,16,18);Band(Z*3,42,2,1,6,28,.47f);
                for(int i=-1;i<=1;i+=2){Box(i*29,21,8,4,4,18,6);Box(i*29,21,18,5,5,2,13);}
                break;
            case Form.Boulder:
                Rock(V.Zero,26,30,8);Rock(X*18-Y*7,15,19,0);Rock(-X*22+Y*6,13,14,8);
                for(int i=0;i<33;i++){var p=Rad(i*2.4f)*(17+rand.NextSingle()*31);
                    Rock(p,1+rand.NextSingle()*6,1+rand.NextSingle()*6,i%4==0?0:8,5);}
                break;
            case Form.Ice: case Form.Iron:
                for(int i=0;i<44;i++){
                    float r=rand.NextSingle()*48;
                    Rock(Rad(i*2.4f)*r,4+rand.NextSingle()*11,(1-r/58)*(9+rand.NextSingle()*33),f==Form.Ice?(i%3==0?5:9):(i%3==0?3:11),5);
                }break;
            default:Human(f);break;
        }
    }
    private V Oriented(V p)=>new(p.X*Cos(yaw)-p.Y*Sin(yaw),p.X*Sin(yaw)+p.Y*Cos(yaw),p.Z);
    private static V Project(V p)=>new(p.X,p.Y*.5f-p.Z*.866f,p.Y*.866f+p.Z*.5f);
    internal void PrepareShadow(Form form)
    {
        Build(form);
        for(int i=0;i<mesh.Count;i++){
            var tri=mesh[i];
            mesh[i]=new Tri(Oriented(tri.A),Oriented(tri.B),Oriented(tri.C),tri.Mat);
        }
    }
    internal void ProjectShadow(LunarShade shade,Vector2 at,float scale,Vector2 ray)
    {
        foreach(var tri in mesh)shade.Cast(tri.A,tri.B,tri.C,at,scale,ray);
    }
    public Image Make(Form f,int mode)
    {
        Build(f);
        var sun=V.Normalize(new V(mode==1?2:-2,-1,mode==1?.79f:mode>=2?3.45f:1.22f));
        V Shadow(V p)=>mode==3?V.Zero:Project(p-sun*(p.Z/sun.Z));
        V min=V.Zero,max=V.Zero;
        foreach(var t in mesh)foreach(var v in new[]{t.A,t.B,t.C})
        {
            var a=Oriented(v);var s=Shadow(a);
            min=V.Min(min,V.Min(Project(a),s));max=V.Max(max,V.Max(Project(a),s));
        }
        int sc=(max.X-min.X)>460?2:3;
        min.X=Floor(min.X)-3;min.Y=Floor(min.Y)-3;
        int w=(int)(Ceiling(max.X)-min.X+3)*sc,h=(int)(Ceiling(max.Y)-min.Y+3)*sc;
        var data=new byte[w*h*4];var depth=new float[w*h];Array.Fill(depth,float.NegativeInfinity);
        void Raster(V a,V b,V c,V color,int mat,bool cast)
        {
            a=(a-min)*sc;b=(b-min)*sc;c=(c-min)*sc;
            int x0=Math.Max(0,(int)Min(a.X,Min(b.X,c.X))),x1=Math.Min(w-1,(int)Max(a.X,Max(b.X,c.X)));
            int y0=Math.Max(0,(int)Min(a.Y,Min(b.Y,c.Y))),y1=Math.Min(h-1,(int)Max(a.Y,Max(b.Y,c.Y)));
            V e=b-a,g=c-a;float det=e.X*g.Y-e.Y*g.X;
            if(Abs(det)<.0001f)return;
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++){
                float dx=x+.5f-a.X,dy=y+.5f-a.Y;
                float u=(dx*g.Y-dy*g.X)/det,v=(dy*e.X-dx*e.Y)/det;
                if(u<-.0001f||v<-.0001f||u+v>1.0001f)continue;
                int k=y*w+x,o=k*4;
                if(cast){if(data[o+3]==0){data[o]=5;data[o+1]=9;data[o+2]=18;data[o+3]=mode==2?(byte)130:(byte)185;}continue;}
                float z=a.Z+u*e.Z+v*g.Z;
                if(z<depth[k])continue;
                depth[k]=z;
                uint hash=unchecked((uint)((x*73856093)^(y*19349663)));
                hash=unchecked((hash^(hash>>15))*0x7feb352du);
                float grain=(hash&255)/255f-.5f;
                float wear=mat==13?0:grain*(mat==8?38:21)+5*Sin(.23f*x+.03f*y)*Sin(.11f*y);
                if(mat!=13 && Min(u*Abs(det)/Max(1,g.Length()),v*Abs(det)/Max(1,e.Length()))<.9f)wear+=23;
                data[o]=(byte)Math.Clamp(color.X+wear,0,255);data[o+1]=(byte)Math.Clamp(color.Y+wear,0,255);
                data[o+2]=(byte)Math.Clamp(color.Z+wear,0,255);data[o+3]=255;
            }
        }
        foreach(var t in mesh)
        {
            var a=Oriented(t.A);var b=Oriented(t.B);var c=Oriented(t.C);
            var n=V.Normalize(V.Cross(b-a,c-a));
            if(Project(n).Z<0)n=-n;
            var diffuse=Max(0,V.Dot(n,sun));
            var col=colors[t.Mat];
            float shine=Pow(Max(0,V.Dot(n,V.Normalize(sun+new V(0,.866f,.5f)))),12);
            if(t.Mat!=13)col=col*(.31f+diffuse*1.06f)+new V(2,5,10)+new V(shine*52);
            if(mode!=3)Raster(Shadow(a),Shadow(b),Shadow(c),V.Zero,t.Mat,true);
            Raster(Project(a),Project(b),Project(c),col,t.Mat,false);
        }
        return new(Texture.FromGround(w,h,data),min.X,min.Y,w/(float)sc,h/(float)sc);
    }
}
#endif
