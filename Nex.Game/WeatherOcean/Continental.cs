#if NEX_BETA
using System;
using static System.MathF;
namespace Nex.App;

// Layout, coordinate system and shelf geometry shared between the live water and offline renderer.
public readonly record struct ShelfPart(int Art,float X,float Y,float Scale);
public sealed record OceanRegion(int Anchor,int Profile,string Shallow,string Middle,float Tilt,float Offset,float Phase,ShelfPart[] Parts)
{
    public static readonly OceanRegion[] All=[
        new(20,1,"新月沙汀","曲流峡谷",-0.59f,10.5f,1.9f,[]),
        new(21,2,"带状海草床","阶梯岩峡",-0.39f,10.5f,4.8f,[]),
        new(22,3,"斑块珊瑚礁","溶蚀蓝洞",-0.5f,10.3f,1.2f,[]),
        new(23,4,"树枝潮沟","冲积扇谷",-0.35f,9.8f,3.2f,[]),
        new(24,5,"冰碛砾滩","漂砾脊群",-0.64f,10f,3.1f,[]),
        new(25,6,"冰蚀浅洼","冰山犁沟",-0.3f,10.6f,4.9f,[]),
        new(26,7,"风成沙浪","单面岩岭",-0.47f,11f,2.3f,[]),
        new(27,8,"圆砾浅坪","柱状玄武岩",-0.64f,9.8f,4.2f,[]),
        new(12,9,"倾斜页岩滩","错断地垒",-0.36f,10.4f,2.1f,[]),
        new(13,10,"蜂窝石滩","海蚀石柱",-0.7f,10.7f,1.7f,[]),
        new(14,11,"拖尾碎石洲","放射山脊",-0.58f,11.3f,3.8f,[]),
        new(31,12,"梳状沙垄","冰川槽谷",-0.55f,11f,0.25f,[new(26,-6.8f,13.7f,0.451f),new(20,-4.5f,-7.9f,0.328f),new(24,1.6f,17.0f,0.344f),new(31,0.0f,3.4f,0.484f)]),
        new(10,13,"贝屑沙洲","串珠洼地",-0.26f,11f,2.35f,[new(15,-6.0f,-17.0f,0.295f),new(25,5.4f,-13.7f,0.385f),new(10,0.0f,2.5f,0.435f)]),
        new(8,14,"火山黑沙滩","枕状熔岩",-0.69f,11.2f,4.61f,[new(17,-6.8f,17.0f,0.312f),new(18,-5.3f,-7.9f,0.435f),new(8,2.3f,1.8f,0.484f)]),
        new(11,15,"指状礁脊","裂隙岩台",-0.58f,11f,5.6f,[new(23,-6.0f,5.7f,0.369f),new(21,-4.5f,-17.0f,0.312f),new(11,5.4f,-2.9f,0.500f)]),
        new(9,16,"潮池群","沉积烟囱丘",-0.4f,10f,1.24f,[new(22,-6.0f,12.6f,0.361f),new(9,0.0f,-3.6f,0.459f),new(29,2.3f,11.6f,0.402f)]),
        new(19,17,"冰刻岩床","锯齿冰碛岭",-0.59f,10.6f,3.37f,[new(14,-5.3f,7.9f,0.344f),new(16,5.4f,-4.0f,0.451f),new(19,-4.5f,-15.9f,0.443f)]),
        new(32,18,"断续沙坝","滑塌阶地",-0.36f,10.3f,1.76f,[new(12,-3.8f,-5.7f,0.476f),new(32,-1.5f,8.3f,0.476f)]),
        new(30,19,"环礁潟湖","撞击环峰",-0.48f,10.3f,4.5f,[new(27,6.1f,-9.4f,0.517f),new(30,-2.2f,2.5f,0.443f)]),
        new(28,20,"石灰岩浅台","淹没河谷",-0.34f,11.4f,2.66f,[new(13,-2.2f,-3.6f,0.508f),new(28,3.1f,11.6f,0.476f)])
    ];
    public static readonly OceanRegion[] Extra=[
        new(15,8,"玄岩崖脊","古沉船山脉",-.52f,13,3.1f,[new(3,-3,1,.62f)]),
        new(16,5,"海底火山","黑烟囱与发光浮游生物",-.43f,12,4.7f,[new(5,-3,1,.59f)]),
        new(17,9,"深海火山弧","海山群",-.59f,13,2.3f,[new(6,-3,1,.61f)]),
        new(18,18,"熔岩裂谷","喷发带",-.38f,12,1.67f,[new(7,-3,1,.62f)])];
    public static readonly OceanRegion[] Installed=[..All,..Extra];
    public string Name=>Shallow+" · "+Middle;
    public static OceanRegion Of(int anchor)=>Array.Find(Installed,r=>r.Anchor==anchor)!;
    public float Break(float y)=>-8.45f-.224f*y+1.85f*Sin(.186f*y+Phase)+1.16f*Cos(.37f*y-Phase);
    public float Boundary(float v)
    {
        // A few major spurs cut the shelf, with different offsets and orientations at each observation area.
        float channel=Anchor switch {
            31=>-4.1f*Exp(-Pow(Abs((v-6.7f)/3.4f),2))+1.6f*Sin(v*.12f),
            10=>-5.5f*Exp(-Pow(Abs((v+1)/5.2f),2))+2.5f*Cos(.21f*v),
            11=>-4.6f*Exp(-Pow(Abs((v-2)/6),2)),
            32=>-6.7f*Exp(-Pow(Abs((v-2.2f)/6.4f),2))+2.6f,
            8=>3.6f*Cos(.2f*v+1.7f)+1.2f*Sin(.42f*v),
            19=>6.4f*Sin(.152f*v+Phase)+1.4f*Cos(.33f*v),
            28=>2.2f*Sin(.168f*v)+4.8f*Cos(.22f*v-1.35f),
            _=>3.4f*Sin(.21f*v+Phase)+1.6f*Cos(.35f*v-.3f*Phase)
        };
        return Offset+Tilt*v+channel+.51f*Sin(.53f*v+Phase)+.29f*Cos(.91f*v-Phase);
    }
    public static float Ease(float a){a=Math.Clamp(a,0,1);return a*a*(3-2*a);}
}
#endif





