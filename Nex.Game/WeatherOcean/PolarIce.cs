#if NEX_BETA
using System;
using System.Numerics;
namespace Nex.App;

// The same dry ice response for sea stacks and glacier cliffs. Geometry
// supplies the normal, visibility, grain and depth of the compressed layer.
// The caller alone knows whether there is a waterline.
internal static class PolarIce
{
    static float Clamp(float x)=>Math.Clamp(x,0,1);
    static float S(float x){x=Clamp(x);return x*x*(3-2*x);}
    internal static float Sun(float direct,float occ)=>direct*(.88f+.12f*occ);
    internal static Vector3 Surface(float up,float sun,float occ,float layer,float bands,
        float q,float f,float grain)
    {
        float sky=Clamp(.42f+.56f*up+.06f*q);
        float snow=S((up-.53f+.08f*q+.03f*f)*2.55f);
        var ice=new Vector3(50,82,107)+new Vector3(76,69,62)*sky+new Vector3(95,87,78)*sun;
        ice+=new Vector3(bands+q*9+f*6);
        var cap=new Vector3(109,130,157)+new Vector3(98,89,77)*sun+new Vector3(q*8+f*6+bands*.32f);
        // 压实冰层沿倾斜的积雪层理透出色带，背阴处保留蓝灰色。
        float old=S((.35f-layer+.085f*q+.027f*f)*5)*(1-.87f*snow);
        ice=Vector3.Lerp(ice,new Vector3(41,83,111)+new Vector3(68,64,59)*sun+new Vector3(bands+12*q+8*f+14*sky),old*.62f);
        return Vector3.Lerp(ice,cap,snow)*occ+new Vector3(10*grain);
    }
}
#endif
