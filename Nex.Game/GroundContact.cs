#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Blend unpremultiplied RGBA into an existing shadow before its first upload.
    // These functions have no game-time state, draw calls, instances or new textures.
    static void ContactOver(byte[] mask,int k,Vector3 rgb,float alpha)
    {
        if(alpha<.002f)return;
        alpha=Math.Min(1,alpha);
        float under=(mask[k+3]/255f)*(1-alpha),sum=under+alpha;
        static byte Pack(float x)=>(byte)Math.Clamp((int)(x+.5f),0,255);
        mask[k]=Pack((mask[k]*under+rgb.X*alpha)/sum);
        mask[k+1]=Pack((mask[k+1]*under+rgb.Y*alpha)/sum);
        mask[k+2]=Pack((mask[k+2]*under+rgb.Z*alpha)/sum);
        mask[k+3]=Pack(sum*255);
    }

    static float ContactNoise(int x,int y,int id)
    {
        uint s=unchecked((uint)(x*73856093^y*19349663^id*83492791));
        s=unchecked((s^(s>>16))*0x7feb352du); s=unchecked((s^(s>>15))*0x846ca68bu);
        return ((s^(s>>16))&65535)/65535f;
    }

    // Edge falloff widens with projected distance from the trunk. Only alpha is
    // softened, using a temporary row rather than a second shadow texture.
    static void SoftCanopy(byte[] shadow,int w,int h,float x0,float y0,bool snow)
    {
        Span<byte> row=stackalloc byte[Math.Max(w,h)];
        for(int pass=0;pass<2;pass++)
        {
            int stride=pass==0?4:4*w,len=pass==0?w:h,count=pass==0?h:w;
            for(int j=0;j<count;j++)
            {
                int start=pass==0?j*w*4:j*4;
                for(int i=0;i<len;i++)row[i]=shadow[start+i*stride+3];
                for(int i=2;i<len-2;i++)
                {
                    int x=pass==0?i:j,y=pass==0?j:i;
                    int k=start+i*stride;
                    float distance=Math.Clamp((Math.Abs(x-x0)+.57f*Math.Abs(y-y0)-9)/81f,0,1);
                    float a=(row[i-2]+2*row[i-1]+3*row[i]+2*row[i+1]+row[i+2])/9f;
                    float alpha=float.Lerp(row[i],a,.18f+.74f*distance);
                    shadow[k+3]=(byte)(alpha*(1-.082f*distance)+.5f);
                    if(pass==1 && alpha>0)
                    {
                        shadow[k]=(byte)(snow?20:9);
                        shadow[k+1]=(byte)(snow?32:16);
                        shadow[k+2]=(byte)(snow?54:23);
                    }
                }
            }
        }
    }

    static void RootContact(DecorationSprite sprite,string climate,int id,bool tree)
    {
        bool snow=climate=="sno",dry=climate=="des";
        int w=sprite.Width*2,h=sprite.Height*2,root=(sprite.BaseRow-6)*2;
        var mask=sprite.Shadow;
        if(mask.Length!=w*h*4 || w<6 || h<6)return;
        float cx=w*.5f,cy=root-1;
        if(tree)
        {
            SoftCanopy(mask,w,h,cx,cy,snow);
            DressTree(sprite,w,h,root,id,snow,dry);
        }
        float radius=tree?24+13*ContactNoise(id,361,9):18+8*ContactNoise(id,463,8);
        float lean=.69f*(ContactNoise(id,573,17)-.5f);
        var loam=snow?new Vector3(94,109,125):dry?new(133,94,57):new(74,63,37);
        var fleck=snow?new Vector3(197,205,215):dry?new(202,163,107):new(137,110,57);
        for(int y=Math.Max(0,root-22);y<Math.Min(h,root+15);y++)
        for(int x=Math.Max(0,(int)cx-50);x<Math.Min(w,(int)cx+51);x++)
        {
            float u=(x-cx+lean*(y-cy))/radius,v=(y-cy)/(.4f*radius);
            float q=u*u+v*v, t=ContactNoise(x,y,id);
            if(q>1.54f)continue;
            float patch=ContactNoise(x/5,y/3,id+41);
            float a=Math.Clamp(1-q+(patch-.5f)*.43f+(t-.5f)*.28f,0,1);
            a*=Math.Clamp(Math.Min(h-1-y,Math.Min(x,w-1-x))*.23f,0,1);
            int k=4*(y*w+x);
            float mote=ContactNoise(x/2,y,id+17);
            var soil=loam*(.85f+.31f*t);
            if(mote>.914f)soil=Vector3.Lerp(soil,fleck,.77f);
            ContactOver(mask,k,soil,a*(mote>.914f?.68f:.25f));
            float contact=Math.Clamp(1-3.4f*q,0,1);
            ContactOver(mask,k,new(17,20,21),contact*contact*(tree?.29f:.19f));
        }
    }
}
#endif
