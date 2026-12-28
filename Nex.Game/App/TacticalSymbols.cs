#if NEX_BETA
using System;
using Ink = (byte R, byte G, byte B);

namespace Nex.App;

// 所有标识在同一 9×9 坐标系下绘制，2× 的选弹框直接取样为 18×18。
internal static class TacticalSymbols
{
    internal static Ink Tint(UnitBadge badge) => badge switch
    {
        UnitBadge.Crew => (158,209,206),
        UnitBadge.Ore => (218,181,108),
        UnitBadge.Gem => (187,157,215),
        UnitBadge.Bomb or UnitBadge.Down => (233,186,109),
        UnitBadge.Missile or UnitBadge.Up => (137,194,222),
        UnitBadge.Torpedo => (132,212,179),
        UnitBadge.Empty => (255,88,67),
        UnitBadge.Slash => (141,159,160),
        _ => (232,235,224)
    };

    internal static byte[] Atlas(int scale)
    {
        int stride = UnitBadgeArt.Width*scale, size = UnitBadgeArt.Size*scale;
        var result = new byte[stride*UnitBadgeArt.Height*scale*4];
        var g = new HudStencil(size,size,9,9);
        for (int i=0; i<UnitBadgeArt.Count; i++)
        {
            g.Clear();
            Draw(g,(UnitBadge)i,scale);
            g.Write(result,stride,i%UnitBadgeArt.Columns*size,i/UnitBadgeArt.Columns*size);
        }
        return result;
    }

    private static void Draw(HudStencil g, UnitBadge mark, int scale)
    {
        Ink c=Tint(mark), edge=(244,240,212), cut=(17,24,27);
        Ink shade=((byte)(c.R*.64f),(byte)(c.G*.68f),(byte)(c.B*.76f));
        switch (mark)
        {
            case UnitBadge.Crew:
                // 头盔、护目镜和肩线，护目镜处留一道负形。
                g.Face(c,(2.05f,3.33f),(2.4f,1.6f),(3.5f,.83f),(5.5f,.83f),
                    (6.64f,1.65f),(6.94f,3.33f),(7.25f,3.74f),(1.75f,3.74f));
                g.Face(edge,(2.28f,2.35f),(3.42f,.82f),(5.42f,.82f),(3.57f,1.58f));
                g.Face(c,(2.62f,4.24f),(6.38f,4.24f),(5.48f,5.83f),(3.52f,5.83f));
                g.Face(c,(.49f,8.25f),(.98f,6.67f),(3.01f,5.75f),(4.5f,7.06f),
                    (5.99f,5.75f),(8.02f,6.67f),(8.51f,8.25f));
                if (scale>=2)
                {
                    g.Face(shade,(5.57f,.91f),(6.61f,1.65f),(6.94f,3.33f),(5.58f,3.33f));
                    g.Line(cut,.28f,(2.27f,3.18f),(6.75f,3.18f));
                    g.Line(c,.55f,(2.48f,3.71f),(2.48f,4.98f));
                    g.Line(c,.55f,(6.52f,3.71f),(6.52f,4.98f));
                    g.Face(shade,(4.5f,4.25f),(6.33f,4.25f),(5.48f,5.83f),(4.5f,5.83f));
                    g.Face(shade,(5.95f,5.81f),(8,6.68f),(8.5f,8.25f),(6.27f,8.25f));
                    g.Line(cut,.3f,(3.07f,6.41f),(3.07f,8.22f));
                    g.Line(cut,.3f,(5.93f,6.41f),(5.93f,8.22f));
                    g.Line(edge,.17f,(1.2f,6.83f),(2.7f,6.15f));
                }
                break;
            case UnitBadge.Ore:
                g.Face(c,(.45f,6.59f),(1.1f,3.31f),(3.81f,1.18f),(6.6f,1.85f),
                    (8.61f,5.73f),(7.15f,7.71f),(2.38f,7.71f));
                g.Face(edge,(1.1f,3.31f),(3.81f,1.18f),(6.6f,1.85f),(4.4f,3.72f));
                g.Face(shade,(4.4f,3.72f),(6.6f,1.85f),(8.61f,5.73f),(7.15f,7.71f),(6.6f,5.95f));
                g.Face(shade,(.45f,6.59f),(4.4f,3.72f),(2.38f,7.71f));
                break;
            case UnitBadge.Gem:
                g.Face(c,(.27f,3.3f),(2.41f,.98f),(6.59f,.98f),(8.73f,3.3f),(4.5f,8.28f));
                g.Face(edge,(.27f,3.3f),(2.41f,.98f),(6.59f,.98f),(5.98f,3.3f));
                g.Face(shade,(5.98f,3.3f),(8.73f,3.3f),(4.5f,8.28f));
                g.Face(shade,(.27f,3.3f),(3.05f,3.3f),(4.5f,8.28f));
                break;
            case UnitBadge.Bomb:
                // 弹尾分叉，弹身保持垂直，与右上指向的导弹轮廓区分。
                g.Face(c,(1.72f,.45f),(3.32f,.45f),(4.5f,1.56f),(5.68f,.45f),(7.28f,.45f),
                    (6.66f,2.65f),(5.4f,2.38f),(5.4f,2.97f),(6.44f,3.86f),
                    (6.44f,6.16f),(5.81f,7.48f),(4.5f,8.74f),(3.19f,7.48f),(2.56f,6.16f),
                    (2.56f,3.86f),(3.6f,2.97f),(3.6f,2.38f),(2.34f,2.65f));
                g.Face(shade,(5.0f,3.03f),(6.44f,3.86f),(6.44f,6.16f),
                    (5.81f,7.48f),(4.5f,8.74f),(5.39f,6.16f));
                if (scale>=2)
                {
                    g.Face(shade,(5.68f,.45f),(7.28f,.45f),(6.66f,2.65f),(5.4f,2.38f));
                    g.Line(cut,.28f,(3.64f,2.64f),(5.36f,2.64f));
                    g.Line(cut,.26f,(2.87f,6.26f),(6.12f,6.26f));
                    g.Line(shade,.34f,(3.14f,7.1f),(5.89f,7.1f));
                }
                g.Line(edge,scale>=2 ? .35f : .7f,(3.53f,3.96f),(3.53f,6.07f));
                g.Line(edge,scale>=2 ? .27f : .63f,(3.12f,6.6f),(5.88f,6.6f));
                break;
            case UnitBadge.Missile:
                // 尖锥、三角翼和尾舵。沿右上方向与垂直落弹区分。
                g.Face(c,(.33f,4.48f),(3.95f,3.79f),(6.02f,1.44f),(8.68f,.32f),
                    (7.56f,2.98f),(5.21f,5.05f),(4.52f,8.67f),(3.72f,8.05f),
                    (3.51f,6.06f),(2.32f,7.14f),(2.13f,8.56f),(.44f,6.87f),
                    (1.86f,6.68f),(2.94f,5.49f),(.95f,5.28f));
                g.Face(shade,(3.71f,5.8f),(8.68f,.32f),(7.56f,2.98f),(5.21f,5.05f),
                    (4.52f,8.67f),(3.72f,8.05f),(3.51f,6.06f));
                g.Line(edge,scale>=2 ? .34f : .73f,(3.46f,4.93f),(6.85f,1.54f));
                if (scale>=2)
                {
                    g.Line(cut,.29f,(5.68f,1.96f),(7.04f,3.32f));
                    g.Line(cut,.3f,(2.05f,6.72f),(2.47f,7.14f));
                }
                break;
            case UnitBadge.Torpedo:
                g.Face(c,(.48f,1.39f),(2.32f,2.46f),(3.2f,1.8f),(6.4f,1.8f),(8.8f,3.38f),
                    (6.4f,4.95f),(3.2f,4.95f),(2.32f,4.29f),(.48f,5.36f));
                g.Line(edge,.75f,(3.4f,2.58f),(6.4f,2.58f));
                g.Line(c,1.25f,(.85f,7.25f),(2.61f,6.44f),(4.49f,7.29f),(6.43f,6.44f),(8.15f,7.25f));
                break;
            case UnitBadge.Down:
                g.Line(c,1.65f,(1.42f,1.95f),(4.5f,5.29f),(7.58f,1.95f));
                g.Line(c,1.28f,(1.22f,7.3f),(7.78f,7.3f));
                break;
            case UnitBadge.Up:
                g.Line(c,1.6f,(1.19f,4.34f),(4.5f,1.1f),(7.81f,4.34f));
                g.Line(c,1.6f,(1.19f,7.84f),(4.5f,4.6f),(7.81f,7.84f));
                break;
            case UnitBadge.Infinite:
                g.Line(c,1.28f,(4.5f,4.5f),(3.03f,2.83f),(1.69f,2.71f),(.84f,3.65f),
                    (.84f,5.35f),(1.69f,6.29f),(3.03f,6.17f),(5.97f,2.83f),(7.31f,2.71f),
                    (8.16f,3.65f),(8.16f,5.35f),(7.31f,6.29f),(5.97f,6.17f),(4.5f,4.5f));
                break;
            case UnitBadge.Percent:
                g.Line(c,1.18f,(2.21f,7.62f),(6.79f,1.38f));
                g.Line(c,2.49f,(2.02f,2.37f),(2.02f,2.37f));
                g.Line(c,2.49f,(6.98f,6.63f),(6.98f,6.63f));
                break;
            case UnitBadge.Slash:
                g.Line(c,1.18f,(2.94f,7.81f),(6.06f,1.19f));
                break;
            case UnitBadge.Empty:
                g.Face(edge,(2.55f,7.11f),(2.55f,3.55f),(3.19f,2.98f),(3.19f,1.89f),
                    (4.5f,.21f),(5.81f,1.89f),(5.81f,2.98f),(6.45f,3.55f),(6.45f,7.11f));
                g.Face(edge,(2.27f,7.6f),(6.73f,7.6f),(6.73f,8.68f),(2.27f,8.68f));
                if (scale>=2)
                {
                    g.Face((175,167,144),(5.24f,2.42f),(5.81f,2.42f),(5.81f,2.98f),
                        (6.45f,3.55f),(6.45f,7.11f),(5.24f,7.11f));
                    g.Line(cut,.28f,(3.25f,2.55f),(5.75f,2.55f));
                }
                g.Line(cut,2.54f,(1.04f,7.96f),(7.96f,1.04f));
                g.Face(c,(.32f,7.39f),(7.39f,.32f),(8.68f,1.61f),(1.61f,8.68f));
                break;
            default:
                Digit(g,(int)mark-(int)UnitBadge.Zero,c);
                break;
        }
    }

    // 等宽窄体，读数沿用 5 像素字面、6 像素字距。数字 1 没有多余的横底座。
    private static void Digit(HudStencil g,int digit,Ink c)
    {
        const float a=2.64f,b=6.36f,t=1.48f,m=4.5f,d=7.52f,w=1.28f;
        switch (digit)
        {
            case 0:
                g.Line(c,w,(a,2.7f),(3,1.88f),(3.72f,t),(5.28f,t),(6,1.88f),(b,2.7f),
                    (b,6.3f),(6,7.12f),(5.28f,d),(3.72f,d),(3,7.12f),(a,6.3f),(a,2.7f)); break;
            case 1:
                g.Line(c,1.4f,(3,2.78f),(4.76f,t),(4.76f,d)); break;
            case 2:
                g.Line(c,w,(a,2.62f),(3.05f,1.85f),(3.87f,t),(5.3f,t),(6.08f,1.97f),(b,2.97f),
                    (6.08f,3.82f),(a,6.87f),(a,d),(b,d)); break;
            case 3:
                g.Line(c,w,(a,1.6f),(b,1.6f),(4.1f,4.04f),(5.58f,4.04f),(b,4.92f),
                    (b,6.5f),(5.45f,d),(3.58f,d),(a,6.63f)); break;
            case 4:
                g.Line(c,w,(4.94f,t),(2.26f,5.63f),(6.74f,5.63f));
                g.Line(c,w,(5.66f,3.56f),(5.66f,d)); break;
            case 5:
                g.Line(c,w,(6.24f,t),(2.93f,t),(2.75f,4.29f),(3.84f,3.89f),(5.41f,3.89f),
                    (b,4.74f),(b,6.53f),(5.42f,d),(3.58f,d),(a,6.79f)); break;
            case 6:
                g.Line(c,w,(5.99f,1.98f),(5.12f,t),(3.69f,t),(a,2.72f),(a,6.36f),(3.54f,d),
                    (5.36f,d),(b,6.41f),(b,5.05f),(5.38f,4.07f),(3.8f,4.07f),(a,4.84f)); break;
            case 7:
                g.Line(c,w,(a,2.37f),(a,t),(b,t),(3.6f,d)); break;
            case 8:
                g.Line(c,1.16f,(3.58f,m),(2.87f,3.6f),(2.87f,2.32f),(3.64f,t),(5.36f,t),(6.13f,2.32f),
                    (6.13f,3.6f),(5.42f,m),(3.58f,m),(a,5.39f),(a,6.58f),(3.58f,d),
                    (5.42f,d),(b,6.58f),(b,5.39f),(5.42f,m)); break;
            case 9:
                g.Line(c,w,(3.01f,7.02f),(3.88f,d),(5.31f,d),(b,6.28f),(b,2.64f),(5.46f,t),
                    (3.64f,t),(a,2.59f),(a,3.95f),(3.62f,4.93f),(5.2f,4.93f),(b,4.16f)); break;
        }
    }
}
#endif
