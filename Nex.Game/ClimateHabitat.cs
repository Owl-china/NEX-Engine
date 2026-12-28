#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Small deposits are attached once to decoded art. Alpha, the silhouette
    // used for picking, the anchor and the number of registered props stay fixed.
    static float PatchAt(float x,float y,int id)
    {
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        x-=i;y-=j;
        x*=x*(3-2*x);y*=y*(3-2*y);
        return float.Lerp(float.Lerp(ContactNoise(i,j,id),ContactNoise(i+1,j,id),x),
            float.Lerp(ContactNoise(i,j+1,id),ContactNoise(i+1,j+1,id),x),y);
    }

    static void DressTree(DecorationSprite sprite,int w,int h,int root,int id,bool snow,bool dry)
    {
        var body=sprite.Body;
        int scale=body.Length==w*h*16?2:1;
        if(body.Length!=w*h*scale*scale*4 || root<1)return;
        int width=w*scale,height=h*scale;
        float vigor=ContactNoise(53,id,37);
        float load=.26f+.56f*ContactNoise(147,id,386);
        static byte B(float c)=>(byte)Math.Clamp((int)(c+.5f),0,255);
        static float Gate(float t)=>Math.Clamp(t,0,1);
        for(int y=0;y<height;y++)
        {
            float crown=Gate(1-y/(float)(root*scale));
            for(int x=0;x<width;x++)
            {
                int k=4*(y*width+x);
                if(body[k+3]<21)continue;
                var c=new Vector3(body[k],body[k+1],body[k+2]);
                float l=.26f*c.X+.59f*c.Y+.15f*c.Z;
                float light=Gate((l-19)/88);
                float patch=PatchAt(x/(scale*13f),y/(scale*6f),id+612);
                float haze=patch-.5f;
                if(snow)
                {
                    // Snow catches on branch tops at different heights. Use the
                    // untouched coverage above and the original light below.
                    int up=4*(Math.Max(0,y-3*scale)*width+x);
                    int below=4*(Math.Min(height-1,y+2*scale)*width+x);
                    float edge=1-body[up+3]/255f;
                    float crest=Gate((l-body[below+1]+3)/53);
                    float clump=Gate(.24f+1.44f*haze+.9f*crown+.53f*edge);
                    float cap=light*clump*Gate(.24f+.58f*crest+.7f*edge)*load;
                    var cold=new Vector3(169,184,200)+new Vector3(34*haze+13*crown);
                    c=Vector3.Lerp(c,new Vector3(l-3,l+2,l+6),.19f+.09f*(1-crown));
                    c=Vector3.Lerp(c,cold,cap*Gate((199-l)/64));
                    c*=.92f+.085f*crown+.036f*patch;
                }
                else
                {
                    float green=Gate((c.Y-c.Z-3)*.074f)*Gate((c.Y-c.X+17)*.046f);
                    float faded=Gate(.39f+.68f*haze+.71f*(.49f-vigor)-.21f*crown);
                    var straw=dry ? new Vector3(26,2,-7) : new Vector3(19,1,-6);
                    c+=straw*(green*light*faded);
                    c+=new Vector3(-3,2,3)*(green*vigor);
                    c*=.958f+.056f*crown+.055f*haze;
                }
                body[k]=B(c.X); body[k+1]=B(c.Y); body[k+2]=B(c.Z);
            }
        }
    }

    // Scatter a sparse, broken wedge on the walkway just outside the wall.
    // Leave the interior, the cast shadows and any lit facade to CivicMesh.
    static void FootingSediment(CivicMesh.Sprite sprite,CivicPlan plan,string ext)
    {
        var rgba=sprite.Shadow;
        if(rgba.Length==0 || ext is not (".tem" or ".sno" or ".des"))return;
        bool cold=ext==".sno",dry=ext==".des";
        int seed=129;
        foreach(char ch in plan.Id) seed=unchecked(seed*31+ch);
        int sw=sprite.ShadowW,sh=sprite.ShadowH;
        float uEnd=30*plan.W-.7f,vEnd=30*plan.H-.7f;
        for(int j=0;j<sh;j++)
        for(int i=0;i<sw;i++)
        {
            float x=i+sprite.X-5.5f,y=j+sprite.Y-5.5f;
            float u=y+x*.5f,v=y-x*.5f;
            float a=Math.Max(.7f-u,u-uEnd),b=Math.Max(.7f-v,v-vEnd);
            float d=Math.Max(a,b);
            if(d<.85f || d>11)continue;
            float corner=Math.Clamp(1-MathF.Abs(a-b)/18,0,1);
            float sweep=PatchAt(i*.068f,j*.11f,seed);
            float fleck=ContactNoise(i,j,seed+51);
            float side=a>b?.72f:1;
            float wedge=(2.4f+4.9f*sweep+4.8f*corner)*side;
            float coat=Math.Clamp((wedge-d+2.1f*fleck-1)/3.4f,0,1);
            coat*=Math.Clamp((sweep-.38f)*1.9f+.36f*corner,0,1);
            coat*=Math.Clamp(Math.Min(Math.Min(i,sw-1-i),Math.Min(j,sh-1-j))*.32f,0,1);
            if(coat<.01f)continue;
            int p=(j*sw+i)*4;
            var baseColour=cold?new Vector3(172,188,205):dry?new(187,149,102):new(78,74,44);
            if(!cold && fleck>.81f)baseColour=dry?new(121,94,64):new(115,91,48);
            var pigment=baseColour*(.89f+.24f*fleck)*(1-.35f*rgba[p+3]/255f);
            ContactOver(rgba,p,pigment,coat*(cold?.63f:dry?.52f:.37f));
        }
    }
}
#endif
