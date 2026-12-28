#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

internal sealed partial class TemperateHd
{
    public sealed partial class Chunk
    {
        // d is the original signed shoreline distance in cells. Irregular stripes
        // merge back into the neighbouring soil before the last registered cell.
        Vector3 Sediment(Vector3 c,Vector3 n,Vector4 z,Vector4 field,float d,float x,float y)
        {
            float grains=.42f*n.X+.38f*n.Y+.20f*n.Z;
            float lake=field.Z;
            float ripple=.053f*n.Y+.081f*z.Z+.07f*z.X+.028f*n.Z;
            float wet=Smooth(-.65f,-.12f,d+ripple);
            float fringe=Smooth(-1.19f,-.48f,d+ripple)*Smooth(.37f,-.08f,d);
            float fine=Smooth(.47f,-.33f,.56f*z.Y+.32f*z.X+.18f*grains);
            float noise=10*n.Y+17*grains+8*z.Z;
            if(source.snow)
            {
                float frost=Smooth(-.23f,.49f,.47f*z.X-.32f*z.Y+.29f*z.Z+.32f*n.X+.13f*lake);
                float dirty=Smooth(-.74f,-.24f,d+ripple)*(1-.54f*frost)*fringe;
                var moraine=new Vector3(77,86,92)+new Vector3(noise);
                c=Mix(c,moraine,dirty*.49f);
                float band=Smooth(-.45f,-.22f,d+ripple+.13f*frost)*Smooth(.24f,-.02f,d+ripple*.41f);
                float cracks=Smooth(.06f,.006f,MathF.Abs(z.Z+.46f*z.X+.093f*n.X));
                float crust=Smooth(-.32f,.29f,.25f*n.X+.23f*n.Z+.38f*z.Z+.37f*z.X);
                var sheet=new Vector3(143,165,181)+new Vector3(.55f*noise+31*crust-13*cracks);
                c=Mix(c,sheet,band*frost*.71f);
                float shelf=Smooth(.53f,.22f,MathF.Abs(d+.47f+ripple))*(1-.72f*wet);
                c=Mix(c,new Vector3(185,198,211)+new Vector3(.62f*noise),shelf*crust*.54f);
                return c;
            }
            float silt=Smooth(-.82f,-.16f,d+ripple+.15f*fine)*fringe;
            if(source.desert)
            {
                var clay=new Vector3(113,90,60)+new Vector3(noise);
                c=Mix(c,clay,silt*(.22f+.64f*lake));
                float pond=fringe*lake;
                if(pond>.01f)
                {
                    float growing=Smooth(-.31f,.39f,.69f*z.X+.29f*z.Z-.32f*z.Y+.16f*grains);
                    float grass=Smooth(-.18f,.46f,.51f*n.X+.32f*n.Y+.34f*z.Z+.13f*z.Y);
                    var straw=Mix(new Vector3(86,86,44),new(105,96,57),.5f-.35f*n.X);
                    c=Mix(c,straw+new Vector3(.82f*noise),pond*growing*(.52f+.46f*grass));
                    float old=Smooth(.15f,.03f,MathF.Abs(d+.61f+.14f*z.X+.115f*z.Z+.057f*grains));
                    float flakes=Smooth(-.34f,.49f,grains+.36f*z.Y);
                    c=Mix(c,new Vector3(204,187,150)+new Vector3(noise*.62f),pond*old*(1-growing)*(.25f+.64f*flakes));
                }
            }
            else
            {
                float plants=Smooth(-.06f,.65f,.37f*z.X-.43f*z.Y+.28f*z.Z+.21f*n.Y+.23f*lake);
                var alluvial=new Vector3(86,78,58)+new Vector3(.83f*noise);
                c=Mix(c,alluvial,silt*(.36f+.35f*fine+.14f*lake));
                float verge=Smooth(-1.22f,-.86f,d+ripple)*Smooth(-.01f,-.45f,d+ripple);
                float live=Smooth(-.31f,.39f,.4f*z.Z+.31f*n.Y+.24f*n.X);
                c=Mix(c,new Vector3(64,74,41)+new Vector3(noise*.75f),plants*verge*(.41f+.56f*live));
            }
            float gravel=fringe*Smooth(.06f,.71f,z.Y+.34f*n.X)*(.18f+.20f*wet);
            if(gravel>.04f)c=ShingleStones(c,x,y,gravel,grains,wet);
            return c;
        }
    }
}
#endif
