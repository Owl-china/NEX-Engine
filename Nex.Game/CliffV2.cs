#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        static readonly bool CliffV2 = Environment.GetEnvironmentVariable("NEX_CLIFF_V2") != "0";
        bool hasCliffs;
        float[]? cliffHeight;
        internal SkirmishMountains? Mountains { get; set; }

        // 临水和可破坏崖使用 V4 调色板，保留水色、草皮和积雪。
        bool CliffSidePixel(int index)
        {
            int p=index*4;
            var c=pal.RgbaTable;
            int r=c[p], g=c[p+1], b=c[p+2];
            if(b>r+27 || g>r+6 && g>b+14) return false;
            return source.snow ? g<181 : source.desert ? g<143 : g<139;
        }

        bool Face(int k)=>rock[k]!=0 && depth[k]==src.ZBuffer[k] && src.Pixels[4*k+3]!=0;
        bool SoilAt(int k)=>detail[k].W>0 && detail[k].Z < -1 && detail[k].X==0 &&
            depth[k]==src.ZBuffer[k] && (features==null || features[k]==Feature.None);

        // 世界坐标下的两组节理。原生分辨率只算一次高度，高清层插值采样法线。
        void BuildCliffFaces()
        {
            var field=cliffHeight??=new float[w*h];
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                int k=j*w+i;
                if(!Face(k)){field[k]=0;continue;}
                float x=left+i+.5f,y=top+j+.5f;
                float warp=Region(left+i,top+j,13,741);
                float u=x+.14f*y+warp*2.1f+variation[k].Z*3;
                float v=y-.12f*x+variation[k].X*3.2f+warp;
                float b=BlockHeight(u*.066f,v*(source.desert?.088f:.043f));
                float chips=BlockHeight((u-.31f*v)*.142f,(v+.19f*u)*.163f);
                float bed=v*(source.desert?.105f:.063f);
                bed-=MathF.Floor(bed);
                float strata=Smooth(0,.17f,bed)*(1-Smooth(.55f,1,bed));
                field[k]=.48f+.74f*b+.24f*chips+(source.desert?.46f:.19f)*strata;
                if(Mountains is {} mountains && (features==null || features[k]==Feature.None))
                {
                    float crest=mountains.Sample(x,y).W;
                    field[k]+=mountains.Strength*crest*(crest-.5f);
                }
            }
        }

        Vector3 LightCliff(Vector3 color,int k,int p,float fx,float fy,Vector3 grain)
        {
            var f=cliffHeight!;
            float H(int i)=>float.Lerp(float.Lerp(f[i],f[i+1],fx),float.Lerp(f[i+w],f[i+w+1],fx),fy);
            float height=H(p);
            float dx=H(p+1)-H(p-1),dy=H(p+w)-H(p-w);
            float light=Math.Clamp(.32f*dx+.46f*dy,-.45f,.45f);
            float cavity=Clamp(.73f-height);
            float undercut=Clamp(H(p-2*w-1)-height);
            float shadow=!Face(k+w) && SoilAt(k+w) ? .22f*_castOpacity : 0;
            float tone=1.04f+light-.32f*cavity-.17f*undercut-shadow+.092f*grain.X;
            // Restrict projected ranges to unoccluded cliff pixels. Preserve the shoreline,
            // bridges, roads, ridge lips and every tile's original silhouette and Z buffer.
            if(Mountains is {} mountains && Face(k) && (features==null || features[k]==Feature.None))
            {
                var ridge=mountains.Sample(left+p%w+.5f+fx,top+p/w+.5f+fy);
                float amount=mountains.Strength*ridge.W;
                color=Mix(color,new Vector3(ridge.X,ridge.Y,ridge.Z),amount);
                // The mountain already has baked directional shading.
                tone-=light*.58f*amount;
            }
            var face=color*tone+new Vector3(5,8,12)*cavity;
            if(source.snow)
                face=Mix(face,new Vector3(195,210,222)+grain*14,Smooth(.18f,.92f,dy)*.49f);
            else if(source.desert)
                face+=new Vector3(12,4,-3)*(height-.15f);
            else
                face=Mix(face,new Vector3(66,76,45)*tone,Clamp(variation[k].Y*1.7f-.24f)*cavity*.62f);
            return face;
        }

        static uint CliffSeed(int x,int y)
        {
            uint s=unchecked((uint)(x*73856093 ^ y*19349663 ^ 1832731));
            s=unchecked((s^(s>>16))*0x7feb352du);
            s=unchecked((s^(s>>15))*0x846ca68bu);
            return s^(s>>16);
        }

        // 锚点在区块外也要绘制。所有笔触限于锚点 8 像素内，另留 4 像素确认上下沿。
        void DressCliffs(byte[] pixels,int width,int height)
        {
            Vector3 stone=source.snow ? new(104,118,134) : source.desert ? new(157,111,75) : new(104,96,81);
            Vector3 leaf=source.snow ? new(73,91,90) : source.desert ? new(151,128,69) : new(82,101,44);
            int ax=0,ay=0;
            uint seed=0;
            float Rand(){seed=unchecked(seed*1664525u+1013904223u);return (seed>>8)*(1f/16777216f);}
            void Paint(int x,int y,Vector3 ink,float alpha,bool shade=false)
            {
                x+=ax*factor;y+=ay*factor;
                if((uint)x>=width || (uint)y>=height || alpha<=0 ||
                   Math.Abs(x/factor-ax)>8 || Math.Abs(y/factor-ay)>8)return;
                int k=(y/factor+Pad)*w+x/factor+Pad;
                if(!Face(k) && !SoilAt(k))return;
                int p=(y*width+x)*4;
                if(pixels[p+3]==0)return;
                var old=new Vector3(pixels[p],pixels[p+1],pixels[p+2]);
                var c=Mix(old,shade ? old*.44f+new Vector3(1,4,8) : ink,shade?alpha*_castOpacity:alpha);
                pixels[p]=Byte(c.X);pixels[p+1]=Byte(c.Y);pixels[p+2]=Byte(c.Z);
            }

            // 斜切面、背光面和贴地投影。碎石使用相同形体按不同尺度堆叠。
            void Boulder(float x,float y,float radius,float aspect)
            {
                float rx=radius*factor,ry=rx*aspect,cx=x*factor,cy=y*factor;
                float skew=Rand()*.76f-.38f,cap=Rand()*.44f-.53f;
                float slope=Rand()*.68f-.46f, bevel=.59f+.25f*Rand();
                float split=Rand()*.78f-.26f;
                var baseColor=stone*(.71f+Rand()*.44f);
                for(int j=(int)MathF.Floor(cy-ry-1);j<=cy+1.45f*ry+1;j++)
                for(int i=(int)MathF.Floor(cx-rx-1);i<=cx+1.56f*rx+1;i++)
                {
                    float v=(j+.5f-cy)/ry,u=(i+.5f-cx)/rx+v*skew;
                    v-=slope*u*.52f;
                    float grit=((CliffSeed(i+(ax+left)*factor,j+(ay+top)*factor)&255)-127f)*.0009f;
                    float a=Math.Abs(u),b=Math.Abs(v);
                    float edge=Math.Max(Math.Max(a+.17f*b,b+.09f*a),bevel*a+.77f*b)+grit*.44f;
                    float coverage=Clamp((.96f-edge)*Math.Min(rx,ry)+.5f);
                    float ao=1.3f-(u-.28f)*(u-.28f)-3*(v-.67f)*(v-.67f);
                    if(ao>0)Paint(i,j,default,ao*.71f,true);
                    if(coverage==0)continue;
                    bool lit=v<cap+slope*u+.63f*grit;
                    float l=lit?1.23f:u>split+.24f*v+grit?.68f:1.01f;
                    var c=baseColor*(l-.18f*v-.10f*u+grit);
                    if(lit && source.snow)c=Mix(c,new Vector3(208,220,233),.75f);
                    Paint(i,j,c,coverage);
                }
            }

            void Tuft(float x,float y)
            {
                float size=2.6f+Rand()*3.7f;
                var tint=leaf*(.78f+Rand()*.42f);
                bool vine=!source.snow && !source.desert && Rand()<.32f;
                bool bush=!source.desert && Rand()<.44f;
                for(int b=0;b<13;b++)
                {
                    float length=size*(.35f+.65f*Rand());
                    float lean=(Rand()-.5f)*1.56f;
                    bool trail=vine && b<4;
                    float spread=(Rand()-.5f)*2;
                    int steps=(int)(length*factor*1.55f)+1;
                    var tip=tint*(.84f+.59f*Rand());
                    if(source.snow && b%3==0)tip=new Vector3(195,210,219);
                    for(int s=0;s<=steps;s++)
                    {
                        float t=(float)s/steps;
                        int px=(int)MathF.Floor((x+spread+lean*length*t*(.4f+.6f*t))*factor);
                        int py=(int)MathF.Floor((y+length*t*(trail?1:-1+.36f*Math.Abs(lean)))*factor);
                        var c=Mix(tint*.39f,tip,t);
                        Paint(px+factor,py+factor,default,.37f,true);
                        Paint(px,py,c,.93f);
                        if(factor>=2 && t<.88f)Paint(px+1,py,c,.81f);
                        if(!source.desert && s%3==1 && t>.24f)
                            Paint(px+(s%2==0?-1:1),py+1,tip*.93f,.85f);
                        if(bush && !trail && t>.56f)
                        {
                            int spreadPx=(int)(factor*(1.25f-.86f*t));
                            for(int m=-spreadPx;m<=spreadPx;m++)
                            {
                                uint q=CliffSeed(px+m+ax+left,py+ay+top);
                                float light=.72f+.53f*((q>>8)&255)/255f;
                                if((q&255)>42)Paint(px+m,py,c*light,.84f);
                            }
                        }
                    }
                }
            }

            for(int j=4;j<h-4;j++)
            for(int i=4;i<w-4;i++)
            {
                int k=j*w+i;
                if(!Face(k))continue;
                bool rim=!Face(k-w) && Face(k+2*w) && Face(k+3*w);
                bool foot=!Face(k+w) && Face(k-2*w) && Face(k-3*w);
                if(!rim && !foot)continue;
                int dir=rim?-w:w;
                if(!SoilAt(k+dir) || !SoilAt(k+2*dir) || !SoilAt(k+3*dir))continue;
                if(!Face(k-2*dir-1) && !Face(k-2*dir+1))continue;
                seed=CliffSeed(left+i,top+j);
                ax=i-Pad;ay=j-Pad;
                // Keep subpixel calculations local, even if the same anchor is in two chunks.
                const float x=.5f,y=.5f;
                if(rim)
                {
                    if(Rand()<.11f)Boulder(x,y+.6f,1.5f+Rand()*2.1f,.64f);
                    float density=source.snow?.048f:source.desert?.042f:.184f;
                    if(Rand()<density*Clamp(.83f+variation[k].X*.94f))Tuft(x,y);
                }
                else if(Rand() < (source.snow?.13f:.17f))
                {
                    float radius=1.24f+3.1f*Rand();
                    Boulder(x,y,radius,.62f+Rand()*.27f);
                    for(int n=0;n<6;n++)
                        Boulder(x+Rand()*9-4.5f,y+Rand()*4.3f+.45f,.56f+Rand()*1.22f,.72f);
                }
            }
        }
    }
}
#endif
