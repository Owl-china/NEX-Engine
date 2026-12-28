using System.Numerics;
using static System.MathF;

// Run independently of the game. One straight RGBA sheet, four by four cells.
// Reef coordinates are in pixels at the native 2:1 game projection.
// No world state or global RNG is consumed by either the baker or the renderer.
internal sealed partial class Bake(int form)
{
    const int W=512, H=288, S=2, X=W*S, Y=H*S;
    readonly Vector4[] canvas=new Vector4[X*Y];
    readonly float[] depth=new float[X*Y];
    readonly Random rnd=new(7919*form+53279);
    float U()=>rnd.NextSingle();
    float R(float a,float b)=>a+(b-a)*U();
    int I(int a,int b)=>rnd.Next(a,b+1);
    static float Sat(float v)=>Math.Clamp(v,0,1);
    static float Ease(float v){v=Sat(v);return v*v*(3-2*v);}
    static float Hash(int x,int y)
    {
        uint h=unchecked((uint)(x*642461+y*1726177));
        h^=h>>16;h*=0x7feb352d;h^=h>>15;h*=0x846ca68b;h^=h>>16;
        return (h>>8)*(1f/16777216)-.5f;
    }
    static float N(float x,float y)
    {
        int i=(int)Floor(x),j=(int)Floor(y);
        float a=Ease(x-i),b=Ease(y-j);
        return float.Lerp(float.Lerp(Hash(i,j),Hash(i+1,j),a),float.Lerp(Hash(i,j+1),Hash(i+1,j+1),a),b);
    }
    static Vector3 C(int hex)=>new(hex>>16,(hex>>8)&255,hex&255);
    static byte Byte(float x)=>(byte)Math.Clamp(Round(x),0,255);
    void Put(int x,int y,Vector3 rgb,float a=1)
    {
        if((uint)x>=X||(uint)y>=Y||a<=0)return;
        ref var p=ref canvas[x+y*X];
        p=new Vector4(rgb,1)*a+p*(1-a);
    }
    static int Main(string[] args)
    {
        if(args.Length!=1){Console.Error.WriteLine("Expected offline input path ending in WeatherOcean/StoneGardens.rgba. Pack with tools/NativeGround/surfaces.py before publishing.");return 2;}
        byte[] image=new byte[W*H*16*4];
        Parallel.For(0,16,new ParallelOptions{MaxDegreeOfParallelism=3},i=>new Bake(i).Render(image));
        File.WriteAllBytes(args[0],image);
        return 0;
    }
    void Render(byte[] sheet)
    {
        FormRidge();
        Project();
        if(form<8) Colonise();
        for(int y=0;y<H;y++)for(int x=0;x<W;x++){
            var p=Vector4.Zero;
            for(int j=0;j<S;j++)for(int i=0;i<S;i++)p+=canvas[x*S+i+X*(y*S+j)];
            if(p.W<=.001f)continue;
            int k=4*((form%4*W+x)+4*W*(form/4*H+y));
            sheet[k]=Byte(p.X/p.W);sheet[k+1]=Byte(p.Y/p.W);sheet[k+2]=Byte(p.Z/p.W);
            float edge=Ease(Min(Min(x,W-1-x),Min(y,H-1-y))/16f);
            sheet[k+3]=Byte(255*edge*p.W/(S*S));
        }
    }
}
