#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        // 在完整的崖壁轮廓上找上下沿。沿投影长轴向两边扩散，拐角取最大覆盖率，
        // 不对屏幕颜色做模糊。X/Y 为上下沿，Z/W 为上、下地表影响崖面的权重。
        Vector4[] CliffMargins(Vector4[] wall)
        {
            var margins=new Vector4[w*h];
            for(int j=10;j<h-10;j++)
            for(int i=10;i<w-10;i++){
                int k=j*w+i;
                float here=wall[k].X;
                if(here<.34f || here>.74f)continue;
                float above=wall[k-5*w].X,below=wall[k+5*w].X;
                float slope=below-above;
                float side=wall[k+5].X-wall[k-5].X;
                if(Abs(slope)<.24f && Abs(side)<.36f)continue;
                bool upper=slope>0;
                int dir=upper?-w:w;
                if(wall[k-6*dir].X<.48f && Abs(side)<.5f)continue;
                if(!SoilAt(k+4*dir) && !SoilAt(k+6*dir) && !SoilAt(k+8*dir))continue;
                float wx=left+i+.5f,wy=top+j+.5f;
                float wear=Noise3(wx*.026f,wy*.034f,2801);
                float width=Clamp(.49f+.37f*wear+.22f*Noise3(.074f*wx,.06f*wy,528));
                float run=upper ? 19+17*width : 24+16*width;
                float span=Min(40,run*1.23f);
                float gain=Smooth(.2f,.82f,Abs(slope)+.47f*Abs(side))*(.89f+.11f*width);
                if(gain<=0)continue;
                int outer=(int)Ceiling(run);
                for(int dy=-14;dy<=outer;dy++){
                    int y=j+(upper?-dy:dy);
                    if(y<Pad-1||y>h-Pad)continue;
                    float sy=dy/(dy>=0?run:upper?11:14);
                    float bend=dy*.15f*Noise3(wx*.034f,wy*.06f,179);
                    float half=Min(span,span*Sqrt(Max(0,1-sy*sy)));
                    int lo=Math.Max(Pad-1-i,(int)Floor(bend-half)),hi=Math.Min(w-Pad-i,(int)Ceiling(bend+half));
                    for(int dx=lo;dx<=hi;dx++){
                        int p=y*w+i+dx;
                        float sx=(dx-bend)/span;
                        float value=gain*Max(0,1-Sqrt(sx*sx+sy*sy));
                        ref var m=ref margins[p];
                        if(upper){
                            m.X=Max(m.X,value);
                            if(dy>=-11)m.Z=Max(m.Z,value*(1-Smooth(1,12,-dy)));
                        }else{
                            m.Y=Max(m.Y,value);
                            if(dy>=-14)m.W=Max(m.W,value*(1-Smooth(2,14,-dy)));
                        }
                    }
                }
            }
            return margins;
        }

        void BlendCliffTerrain(byte[] pixels,int width,int height,Vector4[] wall)
        {
            var weights=CliffMargins(wall);
            bool snow=source.snow,sand=source.desert;
            var earth=snow?new Vector3(137,155,173):sand?new Vector3(173,122,77):new Vector3(110,86,58);
            var stone=snow?new Vector3(104,119,136):sand?new Vector3(155,105,65):new Vector3(102,96,82);
            var cover=snow?new Vector3(179,193,208):sand?new Vector3(195,147,95):new Vector3(91,99,53);
            int f=factor;
            for(int j=0;j<height;j++)
            for(int i=0;i<width;i++){
                int k=(j/f+Pad)*w+i/f+Pad,t=4*(j*width+i);
                if(pixels[t+3]==0 || weights[k]==default)continue;
                bool face=Face(k);
                if(!face && !SoilAt(k))continue;
                if(!face && (detail[k].X!=0 || detail[k].Z> -1.4f))continue;
                float dx=(i%f+.5f)/f-.5f,dy=(j%f+.5f)/f-.5f;
                int m=k;
                if(dx<0){m--;dx++;}if(dy<0){m-=w;dy++;}
                var band=Sample(weights,m,dx,dy);
                bool rim=band.X>band.Y;
                float reach=face?Max(band.Z,band.W):Max(band.X,band.Y);
                if(reach<.018f)continue;
                float x=left+Pad+(i+.5f)/f,y=top+Pad+(j+.5f)/f;
                float lobe=Noise3(x*.033f,y*.055f,166);
                float flake=Noise3(.119f*x,.185f*y,2073);
                float chip=Noise3(.35f*x,.63f*y,565);
                float grit=Noise3(1.68f*x,2.14f*y,2694);
                float drift=.20f*lobe+.15f*flake+.096f*chip+.062f*grit;
                float exposure=reach+drift*Smooth(0,.3f,reach);
                float strength=Smooth(.025f,.74f,exposure)*Smooth(.018f,.19f,reach);
                if(strength==0)continue;
                int uv=4*(((int)Floor(x*2)&1023)+1024*((int)Floor(y*2)&511));
                float patch=.002f*x+.004f*y+.24f*lobe;
                var materials=source.detailSet!;
                Vector3 soil=materials.Read(sand?3:2,uv,patch,true);
                Vector3 pebble=materials.Read(5,uv,patch,true);
                Vector3 slab=materials.Read(8,uv,patch,true);
                Vector3 old=new(pixels[t],pixels[t+1],pixels[t+2]);
                // 岩盘局部从土里露出，断口由相同的世界坐标决定，越过地块边界仍连续。
                float u=x+1.33f*flake+2.65f*lobe+.37f*chip+.11f*grit;
                float v=y+.52f*chip+1.12f*flake+.86f*lobe+.094f*grit;
                float ledge=Fracture(u*.075f,(v-.1f*u)*.148f,98,out float seam,out float tint);
                float plate=Smooth(.58f,.90f,exposure+.19f*(ledge-.58f)+.23f*flake+.13f*chip);
                float bare=Smooth(.17f,.74f,exposure+.12f*chip);
                float gravel=Smooth(.29f,.68f,exposure+.12f*flake-.1f*chip);
                float shadow=1-.17f*(1-Smooth(.01f,.12f,seam))*plate;
                float slope=1+.12f*flake+.13f*chip+.135f*grit+.1f*lobe;
                float light=.69f+.31f*Clamp((old.Y-26)/(snow?110:sand?104:70));
                float gradient=(weights[k+w].X-weights[k-w].X)-(weights[k+w].Y-weights[k-w].Y);
                float roll=Clamp(gradient*9);
                float lip=Smooth(.3f,.74f,reach)*roll;
                var fines=Mix(earth,soil,.37f);
                var apron=Mix(fines,Mix(earth,pebble,.57f),gravel*(rim?.51f:.89f));
                var shelf=Mix(stone,slab,.47f)*(.87f+.27f*ledge+.11f*tint);
                var rc=Mix(apron,shelf,plate)*slope*shadow;
                float plants=Smooth(.06f,.84f,flake+.41f*chip+.37f*lobe+.27f*grit);
                if(snow){
                    // 积雪盖住崖肩，在崖脚背风处聚成雪堆，保留少量出露的冷色岩面。
                    float snowpack=Clamp(.79f+.35f*flake+.27f*chip-(rim?.42f:.25f)*plate);
                    rc=Mix(rc,cover*(1+.064f*grit+.046f*lobe),snowpack);
                }else if(!sand){
                    var moss=Mix(cover,materials.Read(1,uv,patch,true),.34f);
                    rc=Mix(rc,moss*slope,plants*(rim?.85f:.65f));
                }else{
                    rc=Mix(rc,cover*(1+.12f*chip+.06f*grit),(.3f+.26f*lobe)*(1-plate));
                }
                float influence=strength*(.53f+.39f*bare);
                if(!rim)influence*=.91f;
                if(snow)influence*=.76f;
                var ground=Mix(old,rc*light,influence);
                if(!face){
                    float mottling=Smooth(.25f,.74f,reach)*Smooth(-.38f,.54f,flake+.44f*lobe);
                    float high=Smooth(.54f,.94f,ledge+.16f*chip);
                    float outcrop=mottling*(rim?.49f:.33f)*Smooth(-.54f,.38f,chip+.67f*flake+.33f*grit+.16f*lobe);
                    var cap=shelf*(.79f+.44f*high+.09f*grit-.13f*chip)*shadow;
                    if(snow)cap=Mix(cap,cover,high*.49f);
                    ground=Mix(ground,cap,outcrop);
                    ground*=1+(rim?.083f:-.095f)*lip;
                }
                if(face){
                    // 土舌和雪唇跨过最上端，坡积物反向掩住崖底，中心受光面不动。
                    float fill=Smooth(.38f,.95f,exposure+.11f*chip);
                    float blend=Clamp(.19f*strength+fill*(rim?.54f:.46f));
                    if(snow)blend*=.66f;
                    ground=Mix(old,rc*(.49f+.58f*Clamp(old.Y/(snow?132:sand?105:89))),blend);
                    float occlusion=Smooth(.13f,.52f,reach)*(1-Smooth(.48f,.88f,exposure));
                    ground*=1-(rim?.17f:.09f)*occlusion;
                }else if(!rim){
                    ground*=1-.17f*Smooth(.3f,.88f,reach);
                }
                pixels[t]=Byte(ground.X);pixels[t+1]=Byte(ground.Y);pixels[t+2]=Byte(ground.Z);
            }
        }

        void Rockfall(byte[] pixels,int width,int height,Vector4[] wall)
        {
            int f=factor;
            bool snow=source.snow,sand=source.desert;
            var tint=snow?new Vector3(106,120,135):sand?new Vector3(148,104,71):new Vector3(99,94,82);
            var chunks=new System.Collections.Generic.List<(float x,float y,float radius,uint seed)>();
            for(int j=8;j<h-20;j++)
            for(int i=8;i<w-8;i++){
                int k=j*w+i;
                if(!Face(k)||!SoilAt(k+w)||wall[k-4*w].X<.69f||wall[k+5*w].X>.24f)continue;
                // 雪缝也可能被调色板识别为地面。确认下方有连续落地空间。
                if(wall[k+10*w].X>.12f || wall[k+16*w].X>.17f ||
                    !SoilAt(k+5*w) || !SoilAt(k+10*w))continue;
                int wx=left+i,wy=top+j;
                uint seed=CliffSeed(wx+17,wy-33);
                float Rand(){seed=unchecked(seed*1664525u+1013904223u);return (seed>>8)*(1f/16777216f);}
                float run=Noise3(wx*.041f,wy*.055f,419);
                if(Rand()>.047f+.032f*run)continue;
                float radius=2.6f+5.75f*Rand();
                float cx=wx+.5f,cy=wy+3.1f+3.1f*Rand();
                chunks.Add((cx,cy,radius,seed));
                for(int a=0;a<6;a++){
                    float x=cx+(Rand()-.5f)*19;
                    float y=cy+Rand()*7.3f-2;
                    float r=1.45f+Rand()*2.47f;
                    chunks.Add((x,y,r,seed));
                }
                for(int a=0;a<18;a++){
                    float reach=Rand();
                    float x=cx+(Rand()-.5f)*(13+reach*17);
                    float y=cy+reach*11+Rand()*2;
                    float r=.35f+Rand()*(1.62f-.81f*reach);
                    chunks.Add((x,y,r,seed));
                }
            }
            chunks.Sort((a,b)=>a.y==b.y?a.x.CompareTo(b.x):a.y.CompareTo(b.y));
            foreach(var piece in chunks){
                var (cx,cy,r,seed)=piece;
                float Rand(){seed=unchecked(seed*1664525u+1013904223u);return (seed>>8)*(1f/16777216f);}
                float rise=(sand?.51f:.65f)+.47f*Rand();
                float tilt=(Rand()-.5f)*.9f;
                float cap=.24f+Rand()*.47f;
                float angle=Rand()*.88f-.44f;
                float split=Rand()*.71f-.38f;
                var rock=tint*(.78f+.36f*Rand());
                int ox=(left+Pad)*f,oy=(top+Pad)*f;
                int startX=Math.Max(0,(int)Floor((cx-r*1.44f)*f)-ox-1);
                int endX=Math.Min(width,(int)Ceiling((cx+r*1.94f)*f)-ox+1);
                int startY=Math.Max(0,(int)Floor((cy-r*1.34f)*f)-oy-1);
                int endY=Math.Min(height,(int)Ceiling((cy+r*.74f)*f)-oy+1);
                for(int j=startY;j<endY;j++)
                for(int i=startX;i<endX;i++){
                    int k=(j/f+Pad)*w+i/f+Pad;
                    if(!SoilAt(k)&&!Face(k))continue;
                    int p=4*(j*width+i);if(pixels[p+3]==0)continue;
                    float x=(i+ox+.5f)/f,y=(j+oy+.5f)/f;
                    float u=(x-cx)/r,v=(y-cy)/r;
                    float baseShade=Clamp(1.21f-(u-.12f)*(u-.12f)-v*v*8);
                    float cast=Smooth(1.16f,.45f,(u-.71f)*(u-.71f)+7*(v-.09f)*(v-.09f));
                    var old=new Vector3(pixels[p],pixels[p+1],pixels[p+2]);
                    float shadowWeight=_castOpacity*Clamp(.22f+.56f*r);
                    var color=old*(1-shadowWeight*(.46f*baseShade+.25f*cast))+new Vector3(3,4,6)*baseShade;
                    float grain=Noise3(x*1.53f,y*1.8f,108);
                    float chip=Noise3(x*.59f,y*.6f,411);
                    float a=u+(v+.35f)*angle+.067f*chip;
                    float b=(v+.38f*rise)/(.61f*rise)+tilt*u+.04f*grain;
                    float edge=Max(Max(Abs(a)+.16f*Abs(b),Abs(b)+.21f*Abs(a)),.71f*Abs(a)+.66f*Abs(b));
                    float fill=Clamp((.98f-edge+.056f*chip+.046f*grain)*r*f+.49f);
                    if(fill>0){
                        float bevel=Clamp((edge-.72f)*3.5f);
                        float light=1.02f-.22f*a-.13f*b;
                        float upper=Smooth(-.08f,.08f,-b-cap+tilt*a+.085f*chip);
                        float side=Smooth(.02f,.12f,a-split+.33f*b+.12f*chip);
                        light+=.25f*upper-.34f*side*(1-upper)-.16f*bevel+.135f*grain+.096f*chip;
                        var c=rock*light+new Vector3(3,5,7);
                        if(snow)c=Mix(c,new Vector3(186,202,214)*(1+.099f*grain),upper*.9f);
                        color=Mix(color,c,fill);
                    }
                    pixels[p]=Byte(color.X);pixels[p+1]=Byte(color.Y);pixels[p+2]=Byte(color.Z);
                }
            }
        }
    }
}
#endif


