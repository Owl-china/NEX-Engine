#if NEX_BETA
using System;
using Nex.Core;
using Ink = (byte R, byte G, byte B);
using Point = (float X, float Y);

namespace Nex.App;

// 折面共用一组金属明暗，亮边朝左上。设计坐标保持 17×15，头像按其实际输出尺寸取样。
internal static class TacticalRank
{
    internal static byte[] Rasterize(int rank, RankDesign design, RankTone tone, int width, int height, int chevronWidthPercent)
    {
        var result = new byte[width*height*4];
        if (rank < 1 || rank > RankInsignia.BadgeCount) return result;
        var g = new HudStencil(width, height, RankInsignia.Width, RankInsignia.Height);
        Ink rim = (11, 15, 16);
        // 外沿是屏幕像素宽的压暗线，放大徽章时不跟随主体等比加粗。
        float scale=width/(float)RankInsignia.Width;
        float key=Math.Min(1,1.55f/scale), bevel=Math.Min(1,2.2f/scale);
        (Ink edge, Ink lit, Ink face, Ink dark) palette = tone switch
        {
            RankTone.Gold => ((255,239,178), (245,209,127), (213,160,74), (140,95,44)),
            RankTone.Ice => ((231,251,255), (161,224,243), (91,175,211), (44,101,138)),
            _ => ((253,253,248), (211,222,227), (157,177,192), (82,108,124))
        };
        var (edge,lit,face,dark)=palette;
        const float cx = 8.5f;
        void Chevron(float y, float thick)
        {
            const float rise=3.25f;
            float half=7.15f*chevronWidthPercent/100f;
            float x=cx-half, r=cx+half;
            float mid = y+thick, end = y+rise;
            g.Outline(rim, 2.12f*key, (x,end),(cx,y),(r,end),(r,end+thick),(cx,mid),(x,end+thick));
            g.Face(dark,(x,end),(cx,y),(r,end),(r,end+thick),(cx,mid),(x,end+thick));
            g.Face(lit, (x,end),(cx,y),(cx,mid-.32f),(x,end+thick-.32f));
            g.Face(face,(cx,y),(r,end),(r,end+thick-.32f),(cx,mid-.32f));
            g.Face(edge,(x,end),(cx,y),(r,end),(r,end+.3f*bevel),(cx,y+.54f*bevel),(x,end+.45f*bevel));
            if (scale>=2)
            {
                g.Line(edge,.23f*bevel,(x+.1f,end+.2f),(x+.1f,end+thick-.4f));
                g.Line(dark,.3f*bevel,(r-.1f,end+.2f),(r-.1f,end+thick-.12f));
                g.Line(edge,.18f*bevel,(cx,y+.17f),(cx,mid-.32f));
                g.Line(lit,.15f*bevel,(x+.07f,end+thick-.05f),(cx,mid-.05f),(r-.07f,end+thick-.05f));
            }
        }
        void Diamond(float x, float y, float r)
        {
            Point a=(x,y-r), b=(x+r,y), c=(x,y+r), d=(x-r,y);
            g.Outline(rim, 1.95f*key, a,b,c,d);
            g.Face(face, a,b,c,d);
            g.Face(edge, a,(x,y),d);
            g.Face(lit, a,b,(x,y));
            g.Face(dark,(x,y),b,c);
        }
        void Star(float y, float radius)
        {
            Span<Point> vertices = stackalloc Point[10];
            for (int i=0; i<10; i++)
            {
                float theta = i*MathF.PI/5;
                float r = i%2==0 ? radius : radius*.48f;
                vertices[i] = (cx + MathF.Sin(theta)*r, y - MathF.Cos(theta)*r);
            }
            g.Outline(rim, 2.1f*key, vertices);
            for (int i=0; i<10; i++)
            {
                Ink tint = i switch { 2 or 9 => edge, 1 or 6 or 8 => lit, 3 or 5 => dark, _ => face };
                g.Face(tint, (cx,y), vertices[i], vertices[(i+1)%10]);
            }
            // 一道窄亮边保住星尖，在浅色地表也能保持完整外轮廓。
            g.Outline(lit, .34f*bevel, vertices);
        }
        switch (design)
        {
            case RankDesign.Chevron when rank == 4:
                Star(6.5f,5.6f);
                g.Outline(rim,1.85f*key,(1.4f,11.85f),(15.6f,11.85f),(14.35f,13.8f),(2.65f,13.8f));
                g.Face(face,(1.4f,11.85f),(15.6f,11.85f),(14.35f,13.8f),(2.65f,13.8f));
                float rail=.8f*bevel;
                g.Face(edge,(1.4f,11.85f),(15.6f,11.85f),(15.6f-.63f*rail,11.85f+rail),(1.4f+.63f*rail,11.85f+rail));
                if (scale>=2)
                {
                    g.Face(dark,(2.48f,13.5f),(14.52f,13.5f),(14.35f,13.8f),(2.65f,13.8f));
                    g.Line(lit,.14f,(1.94f,12.2f),(14.96f,12.2f));
                }
                break;
            case RankDesign.Chevron:
                float thick = rank == 3 ? 2.03f : 2.55f;
                float pitch = rank == 3 ? 3.75f : 4.6f;
                float first = (15 - 3.25f - thick - (rank-1)*pitch)*.5f;
                for (int i=0; i<rank; i++) Chevron(first+i*pitch,thick);
                break;
            case RankDesign.Diamond:
                if (rank == 1) Diamond(cx,7.5f,4.1f);
                if (rank == 2) { Diamond(4.5f,7.5f,3.2f); Diamond(12.5f,7.5f,3.2f); }
                if (rank == 3) { Diamond(cx,4.1f,3); Diamond(4.6f,10.35f,3); Diamond(12.4f,10.35f,3); }
                if (rank == 4)
                {
                    Diamond(cx,3.6f,2.55f); Diamond(3.8f,7.5f,2.55f);
                    Diamond(13.2f,7.5f,2.55f); Diamond(cx,11.4f,2.55f);
                }
                break;
            case RankDesign.Wing:
                for (int side=-1; side<=1; side+=2)
                for (int i=0; i<rank-1; i++)
                {
                    float x=cx+side*7.4f, inner=cx+side*3.08f, y=5.8f+(i-(rank-2)*.5f)*3.6f;
                    g.Outline(rim,1.72f*key,(x,y),(inner,y+1),(inner,y+3.16f),(x+0.68f*-side,y+2));
                    g.Face(face,(x,y),(inner,y+1),(inner,y+3.16f),(x+0.68f*-side,y+2));
                    g.Line(lit,.74f,(x,y+.3f),(inner,y+1.35f));
                }
                if (rank==4) Star(7.5f,4.5f); else Diamond(cx,7.5f,rank==1 ? 3.8f : 3);
                break;
            case RankDesign.Slash:
                for (int i=0; i<rank; i++)
                {
                    float x=cx+(i-(rank-1)*.5f)*3.65f;
                    g.Outline(rim,1.9f*key,(x+.12f,3),(x+2.25f,3),(x-.12f,12),(x-2.25f,12));
                    g.Face(face,(x+.12f,3),(x+2.25f,3),(x-.12f,12),(x-2.25f,12));
                    g.Face(lit,(x+.12f,3),(x+1.24f,3),(x-1.13f,12),(x-2.25f,12));
                }
                break;
        }
        g.Write(result, width);
        FinishMetal(result,width,height,scale);
        return result;
    }

    // 柔和的斜向反光和固定的水平拉丝。只改亮度，不使用模拟随机数，不随时间或缩放闪动。
    private static void FinishMetal(byte[] rgba,int width,int height,float scale)
    {
        float depth=Math.Clamp((scale-.75f)*.65f,0,1);
        for (int y=0; y<height; y++)
        for (int x=0; x<width; x++)
        {
            int i=(y*width+x)*4;
            if (rgba[i+3]==0 || rgba[i]<38) continue;
            float u=(x+.5f)/width, v=(y+.5f)/height, s=u+v*.27f;
            float sat=.84f+.092f*MathF.Cos(s*13-4.2f)+.044f*MathF.Cos(s*31-7);
            float glint=Math.Max(0,MathF.Cos(s*14-4.32f));
            glint*=glint;
            float brushing=scale>=3 ? .019f*MathF.Sin(43*y+x*.074f)+.013f*MathF.Sin(73*y-x*.017f) : 0;
            float value=1+depth*(sat-1+brushing);
            float light=depth*glint*glint*glint;
            for(int channel=0; channel<3; channel++)
                rgba[i+channel]=(byte)Math.Clamp(rgba[i+channel]*value+(channel==2 ? 51 : 33)*light,0,255);
        }
    }
}
#endif
