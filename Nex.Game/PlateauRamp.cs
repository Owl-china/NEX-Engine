#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using static System.Math;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        // 坡口坐标取自生成时实际留出的四条通道。沿坡每格向下投影 30 像素，横向为 15。
        // 只在入口附近把原有地表、碎石和崖端阴影混合，不替换地面或改动行走高度。
        void RampShoulders(byte[] rgba,int width,int height,CliffPlateau site)
        {
            if (site.Opening==CliffPlateau.Gate.Closed) return;
            int ox=(site.RampX-site.RampY)*30-(left+Pad);
            int oy=(site.RampX+site.RampY-1-TerrainHeight.CliffRise)*15-(top+Pad);
            int x0=Max(0,(ox-205)*factor),x1=Min(width,(ox+205)*factor);
            int y0=Max(0,(oy-80)*factor),y1=Min(height,(oy+260)*factor);
            if(x0>=x1 || y0>=y1) return;
            int direction=site.Opening==CliffPlateau.Gate.X ? 1 : -1;
            for(int j=y0;j<y1;j++)
            for(int i=x0;i<x1;i++)
            {
                float u=direction*((i+.5f)/factor-ox)/30f, v=((j+.5f)/factor-oy)/15f;
                float run=(u+v)/3, cross=run-u-CliffPlateau.LaneCount*.5f;
                if(run < -1.6f || run>5.6f || Abs(cross)>3.1f) continue;
                int k=(j/factor+Pad)*w+i/factor+Pad,p=4*(j*width+i);
                if(rgba[p+3]==0 || Face(k)) continue;
                int x=left+Pad+i/factor,y=top+Pad+j/factor;
                var n=variation[k];
                float grit=((CliffSeed(i+(left+Pad)*factor,j+(top+Pad)*factor)&255)-128f)*.0008f;
                float chips=BlockHeight((x+.3f*y)*.24f,y*.32f);
                float side=Abs(cross+.12f*n.X+.14f*n.Z)+.16f*chips+grit;
                float extent=1-Smooth(1.6f,3.4f,Abs(run-2)+.3f*n.Y+.14f*chips);
                float bank=Smooth(1.1f,1.95f,side)*(1-Smooth(1.95f,2.65f,side));
                float slope=extent*(1-Smooth(1.4f,2.25f,side));
                var soil=new Vector3(rgba[p],rgba[p+1],rgba[p+2]);
                // 迎光坡肩、背光崖脚与坡道中央的浅色冲刷带。
                float shade=1+slope*(.105f+.06f*n.X+.22f*grit-.10f*cross*direction)
                    -extent*bank*(.24f-.13f*chips);
                var c=soil*shade;
                float stone=Smooth(.02f,.52f, chips+.20f*n.Z+grit);
                c=Mix(c,soil*(.55f+.68f*chips+grit),extent*bank*stone);
                rgba[p]=Byte(c.X);rgba[p+1]=Byte(c.Y);rgba[p+2]=Byte(c.Z);
            }
        }
    }
}
#endif
