#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        static void Shape(float x,float y,float baseZ,float grain,float chip,float p,float q,out float z,out float tone)
        {
            float lump=Noise3(.023f*x,.029f*y,195), warp=Noise3(.014f*x,.016f*y,421);
            float cut=Noise3(.078f*x,.048f*y,111);
            float scuff=.118f*chip+.042f*grain+.35f*p;
            {
                // Palisades. Long prisms separated by vertical joints, fractured at differing heights.
                float u=x+.041f*y+2.7f*warp+.57f*q+.245f*p+.073f*chip;
                float v=y-.09f*x+2.25f*lump+.63f*p+.21f*chip;
                float column=Fracture(u/13.2f,v/94f,57,out float joint,out float kind);
                float slab=Fracture(u/18f,v/23.5f,171,out float cutLine,out float tint);
                float ridge=Noise3(.071f*u,.0093f*v,356);
                float r=v/15+.033f*cut+.018f*p+.42f*kind;
                float band=r-Floor(r);
                float split=Smooth(.0f,.17f,band)*(1-Smooth(.84f,1,band));
                float cracks=1-Smooth(.009f,.104f,joint);
                float erosion=Smooth(-.43f,.34f,q+.24f*p);
                z=4.0f+2.05f*baseZ+6.8f*column+2.5f*ridge+1.48f*slab+1.32f*split*erosion
                     +1.2f*lump+scuff*.61f+.24f*cut;
                tone=.86f+.26f*kind+.13f*tint+.11f*q+.044f*chip+.08f*grain-.29f*cracks
                    -.072f*(1-Smooth(.0f,.064f,cutLine))-.093f*(1-split)*erosion;
            }
        }
        internal static float Noise3(float x,float y,int salt)
        {
            int i=(int)Floor(x),j=(int)Floor(y);
            float a=x-i,b=y-j;
            a*=a*(3-2*a);b*=b*(3-2*b);
            return float.Lerp(float.Lerp(RegionHash(i,j,salt),RegionHash(i+1,j,salt),a),
                              float.Lerp(RegionHash(i,j+1,salt),RegionHash(i+1,j+1,salt),a),b);
        }

        // Concave fractures between irregular pieces. Each stone has its own front and bevel planes.
        internal static float Fracture(float x,float y,int salt,out float joint,out float tint)
        {
            int a=(int)Floor(x),b=(int)Floor(y);
            float d0=10,d1=10,front=0;
            tint=0;
            for(int j=b-1;j<=b+1;j++)
            for(int i=a-1;i<=a+1;i++){
                uint hash=CliffSeed(i+salt,j-salt);
                float u=x-i-.134f-(hash&255)*.00289f,v=y-j-.134f-((hash>>8)&255)*.00289f;
                float d=u*u+v*v;
                if(d<d0){
                    d1=d0;d0=d;
                    tint=((hash>>16)&255)/255f;
                    float lean=(hash>>24)/255f-.5f;
                    front=.48f+tint*.55f+lean*u+.20f*v-.14f*Abs(u+.3f*v);
                }else d1=Min(d1,d);
            }
            joint=d1-d0;
            return Min(front,.26f+joint*1.93f+.31f*front)-.43f*(1-Smooth(.005f,.072f,joint));
        }

        // Orthographic relief in world coordinates. Heights are in projected terrain pixels.
        void CarveColumns(byte[] dst,int width,int height)
        {
            bool snow=source.snow, sand=source.desert;
            int f=factor,border=28*f,stride=width+2*border,rows=height+2*border;
            var relief=new float[stride*rows];
            var albedo=new float[stride*rows];
            var opacity=new float[stride*rows];
            var face=new Vector4[w*h];
            for(int k=0;k<w*h;k++)if(Face(k))face[k]=new Vector4(1,src.Pixels[k*4+1],0,0);
            var broad=new Vector4[w*h];
            Blur(face,broad,3,3);
            var edge=new Vector4[w*h];
            Blur(face,edge,1,1);
            for(int j=0;j<rows;j++)
            for(int i=0;i<stride;i++){
                int k=(j/f+Pad-28)*w+i/f+Pad-28;
                if(broad[k].X<.014f)continue;
                float x=left+Pad-28+(i+.5f)/f, y=top+Pad-28+(j+.5f)/f;
                float du=(i%f+.5f)/f-.5f,dv=(j%f+.5f)/f-.5f;
                int m=k;
                if(du<0){du++;m--;}if(dv<0){dv++;m-=w;}
                var localCliff=Sample(broad,m,du,dv);
                float mass=localCliff.X;
                float baseZ=Clamp((localCliff.Y/Max(.05f,mass)-35)/137f);
                float cover=Sample(edge,m,du,dv).X;
                float grain=Noise3(x*1.42f,y*1.5f,22);
                float chip=Noise3(x*.66f,y*.79f,821);
                float p=Noise3(x*.19f,y*.22f,65);
                float q=Noise3(x*.068f,y*.061f,714);
                float warp=.081f*grain+.21f*chip+.91f*p+2.86f*q;
                float mask=.55f*mass+.45f*cover+.107f*p+.045f*chip+.036f*grain+.07f*q;
                int t=j*stride+i;
                opacity[t]=Smooth(.19f,.39f,mask);
                if(opacity[t]==0)continue;
                float shoulder=Smooth(.08f,.91f,mass*.74f+mask*.26f);
                Shape(x,y,baseZ,grain,chip,p,q,out float heightAtPoint,out float tone);
                relief[t]=Max(.03f,heightAtPoint*(.08f+.92f*shoulder));
                albedo[t]=tone;
            }
            var stone=new Vector3(137,94,56);
            var sky=snow?new Vector3(26,34,46):sand?new Vector3(27,21,20):new Vector3(20,24,28);
            for(int j=0;j<height;j++)
            for(int i=0;i<width;i++){
                int t=(j+border)*stride+i+border;
                int k=(j/f+Pad)*w+i/f+Pad,p=(j*width+i)*4;
                if(dst[p+3]==0 || (!Face(k) && !SoilAt(k)))continue;
                var old=new Vector3(dst[p],dst[p+1],dst[p+2]);
                int originalT=t;
                // Cast into the relief along the viewing direction. Near lips occlude the recessed face.
                {
                    int step=f==1?1:2;
                    for(int q=14*f;q>0;q-=step){
                        int sample=originalT-q*stride-(int)(q*.24f);
                        if(relief[sample]*.62f*f<q || opacity[sample]<.21f) continue;
                        t=sample;break;
                    }
                }
                float z=relief[t],alpha=opacity[t];
                float shadow=0;
                // Trace towards the light; shadow softness grows with the caster distance.
                for(int a=1;a<=22;a+=a<6?1:2){
                    float incline=.56f;
                    float dz=relief[t-a*f-(int)(a*incline*f)*stride]-z;
                    shadow=Max(shadow,Clamp((dz-.67f*a)/(.7f+.155f*a)));
                }
                shadow*=_castOpacity;
                float surround=0;
                for(int a=1;a<=9;a*=3){
                    int d=a*f,s=d*stride;
                    surround+=Clamp((relief[t+d]+relief[t-d]+relief[t+s]+relief[t-s]-4*z)/(.5f+5*a))*.27f;
                }
                float ao=1-Min(.45f,surround*.82f);
                Vector3 soil=old*(1-.38f*shadow)*ao+sky*(.31f*shadow);
                var color=soil;
                if(alpha>0){
                    int d=f==4?2:1;
                    float dx=(relief[t+d]-relief[t-d])*f/(2*d);
                    float dy=(relief[t+d*stride]-relief[t-d*stride])*f/(2*d);
                    float inv=1/Sqrt(1+dx*dx+dy*dy);
                    float lit=Clamp((.73f*dx+.56f*dy+.43f)*inv);
                    float up=Clamp((.96f*dy+.22f)*inv);
                    float bounce=Clamp(.53f+.25f*(dy-dx)*inv);
                    float light=.27f+.18f*bounce+.92f*lit*(1-.93f*shadow);
                    var baseStone=stone;
                    float x=left+Pad+(i+.5f)/f,y=top+Pad+(j+.5f)/f;
                    float stain=Noise3(x*.084f,y*.051f,520)+.56f*Noise3(x*.41f,y*.38f,223);
                    float edgeWeight=1-Smooth(.22f,.96f,broad[k].X);
                    if(snow){
                        float snowCover=Smooth(.53f,.93f,up+.14f*stain+.11f*edgeWeight);
                        snowCover*=.55f+.24f*edgeWeight;
                        baseStone=Mix(stone,new Vector3(175,190,205),snowCover);
                        light=float.Lerp(light,.84f+.28f*lit-.24f*shadow,snowCover);
                    }else if(!sand){
                        baseStone=Mix(stone,new Vector3(73,86,43),Smooth(.25f,1.22f,stain+.32f*edgeWeight)*(.34f+.55f*up));
                    }else baseStone+=new Vector3(13,4,-5)*stain;
                    var wall=(baseStone*albedo[t]*light+sky*(.79f-.46f*lit))*ao;
                    if(Face(k))wall=Mix(wall*(.79f+.0021f*old.Y),old*ao*(1-.33f*shadow),snow?.16f:.055f);
                    {
                        float crest=Smooth(.28f,.9f,up)*(.49f+.15f*stain);
                        var tint=new Vector3(210,156,93);
                        wall=Mix(wall,tint*light*albedo[t],crest);
                    }
                    {
                        if(t!=originalT && opacity[originalT]<.32f)wall*=.83f;
                        if(snow)wall*=new Vector3(.95f,.95f,.93f);
                        if(!snow && !sand){
                            float moss=Smooth(.02f,.89f,stain+.28f*dy)*Smooth(.21f,.91f,up+edgeWeight*.65f);
                            wall=Mix(wall,wall*new Vector3(.79f,.91f,.53f),moss*.49f);
                        }
                    }
                    color=Mix(soil,wall,alpha);
                }
                dst[p]=Byte(color.X);dst[p+1]=Byte(color.Y);dst[p+2]=Byte(color.Z);
            }
            BlendCliffTerrain(dst,width,height,broad);
            Rockfall(dst,width,height,broad);
        }
    }
}
#endif


