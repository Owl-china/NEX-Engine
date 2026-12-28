#if NEX_BETA
using System;
using System.IO;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private static string VPath(string name)=>Path.Combine(AppContext.BaseDirectory,"Volcanic",name);
    private sealed class Channel
    {
        [StructLayout(LayoutKind.Sequential)]
        internal readonly record struct Point(float U,float V,float Y,float Radius,float Distance,float Eta)
        { public Vector3 Pos=>new(U,V,(V*.5f-Y)/.8660254f); }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Pixel { internal int Offset; internal float Arrival,U,V,Edge,Relief,Base,Opacity; }
        internal readonly Point[] Bank;
        private readonly Pixel[] _pixels;
        private readonly int _w,_h,_x,_y;
        private readonly float _scale;
        internal static readonly byte[] Skin=ReadBasalt(VPath("basalt.dat"));
        private readonly int _zone;
        private readonly int[] _index;
        internal int Foot {get;}
        // Furthest material advance shared by pioneers in the same outlet.
        internal float Transport;
        internal Channel(int site,int channel)
        {
            _zone=RangeZone(site);
            using var sr=new BinaryReader(File.OpenRead(VPath($"{12+site%4}-{channel}-0.channel")));
            _w=sr.ReadInt32();_h=sr.ReadInt32();_x=sr.ReadInt32();_y=sr.ReadInt32();
            Bank=new Point[sr.ReadInt32()];_pixels=new Pixel[sr.ReadInt32()];_scale=sr.ReadSingle();sr.ReadSingle();
            sr.BaseStream.ReadExactly(MemoryMarshal.AsBytes(Bank.AsSpan()));
            sr.BaseStream.ReadExactly(MemoryMarshal.AsBytes(_pixels.AsSpan()));
            Foot=Array.FindIndex(Bank,p=>p.Pos.Z<=16);
            if(Foot<=0)Foot=Bank.Length-1;
            // Reuse the art's actual slope coordinates and arrival times. The runtime
            // coverage mask still controls which texels the moving source can heat.
            _index=new int[_w*_h];
            for(int i=0;i<_pixels.Length;i++)
            {
                ref var pixel=ref _pixels[i];
                if((uint)pixel.Offset<_index.Length)
                    _index[pixel.Offset]=i+1;
            }
        }
        internal bool SamplePixel(float x,float y,out Pixel result,bool slope=true)
        {
            result=default;
            int i=(int)Round((x-_x)/_scale),j=(int)Round((y-_y)/_scale);
            if((uint)i>=_w || j<0 || j*_w+i>=_index.Length)return false;
            int index=_index[j*_w+i]-1;
            if(index<0)return false;
            result=_pixels[index];
            return !slope || result.Arrival<=Bank[Foot].Eta+.03f;
        }
        // The frozen V2 shader has a closed form. Store only its slope texels,
        // not another copy of the full live channels for each climate.
        internal static uint Solid(in Pixel q,int zone)
        {
            float rim=SmoothPlume((q.Edge-.32f)*1.46f);
            float fringe=SmoothPlume((q.Edge-.87f)/.36f);
            float snow=zone==2?1:0;
            float relief=(q.Relief-.5f)*34+8*Sin(q.V*.61f+q.Relief*5);
            float rock=(q.Relief-.44f)*(.58f+rim*.54f)*110+23+relief+fringe*(snow*84+18);
            int red=Byte(29+rock+fringe*(zone==0?28:4));
            int green=Byte(26+rock+snow*fringe*9),blue=Byte(27+rock+snow*fringe*15);
            return (uint)(red|green<<8|blue<<16|Byte(255*q.Opacity*(1-.74f*fringe))<<24);
        }
        internal void BakeSlope(Dictionary<(int,int),uint[]> blocks)
        {
            foreach(ref readonly var p in _pixels.AsSpan())
            {
                if(p.Arrival>Bank[Foot].Eta+.03f)continue;
                int x=_x+(int)Round((p.Offset%_w)*_scale),y=_y+(int)Round((p.Offset/_w)*_scale);
                var key=(x>>6,y>>6);
                if(!blocks.TryGetValue(key,out var texels))blocks[key]=texels=new uint[4096];
                int id=(x&63)+(y&63)*64;
                uint bed=Solid(p,_zone);
                if((bed>>24)>(texels[id]>>24))texels[id]=bed;
            }
        }
        private static byte Byte(float f)=>(byte)Math.Clamp((int)f,0,255);
        internal static readonly uint[] Palette=MakePalette();
        private static uint[] MakePalette()
        {
            uint[] table=new uint[256];
            Vector3[] stops=[new(29,26,27),new(58,30,26),new(129,32,17),new(198,42,8),
                new(246,66,4),new(255,102,4),new(255,140,13),new(255,189,41),new(255,227,127)];
            for(int k=0;k<256;k++){
                var q=Vector3.Lerp(stops[k/32],stops[k/32+1],k%32/32f);
                table[k]=(uint)(Byte(q.X)|Byte(q.Y)<<8|Byte(q.Z)<<16);
            }
            return table;
        }
        // Advect coherent folds in travel-time coordinates, a slower crust on the margins,
        // and a coarser raft field. Residual heat escapes along fractures as the skin freezes.
        internal static uint Shade(in Pixel q,float age,float chill,float drifting,int zone,float depth=-1)
        {
                float ledge=SmoothPlume(1-age*5.3f);
                float snow=zone==2?1:0;
                // Two families of rafts. Center moves freely, edges shear and stall.
                float rim=SmoothPlume((q.Edge-.32f)*1.46f);
                float u=q.U-64,dist=q.V+13*q.Edge*q.Edge;
                int k=Texel(104+u*2.64f,dist*2.74f-drifting*179);
                int k2=Texel(128+u*3.42f,dist*3.41f-drifting*85);
                float split=SmoothPlume(rim+.23f*(Skin[k2+3]/255f-.49f));
                float skin=float.Lerp(Skin[k],Skin[k2],split)/255f;
                float relief=float.Lerp(Skin[k+2],Skin[k2+2],split)/255f;
                float shear=Skin[k+3]/255f;
                int fine=Texel(u*6.7f+shift(shear),dist*4.45f-drifting*198+16*relief);
                float fracture=Skin[fine+1]/255f;
                float crust=Skin[fine]/255f;
                float crack=float.Lerp(Skin[k+1],Skin[k2+1],split)/255f;
                float ridge=(Skin[fine+2]/255f-.5f);
                float floor=SmoothPlume((q.Arrival-1.92f)*.84f);
                float folds=SmoothPlume((.51f-crust-ridge*.27f)*4.9f);
                float hot=SmoothPlume((skin*.63f+crust*.29f+shear*.17f-q.Base*.36f-.196f-.086f*floor)*3.64f);
                float inner=.53f+.18f*skin+.112f*crust+.13f*ridge-.25f*rim;
                float heat=float.Lerp(.008f+.085f*crust,inner,hot);
                heat-=folds*(.04f+floor*.22f+rim*.11f);
                heat+=crack*(.84f-.46f*hot)+fracture*(.115f+.21f*shear);
                heat-=SmoothPlume((q.Edge-.4f)*2.1f)*.115f;
                heat-=.23f*SmoothPlume((q.Edge-.67f)*3)+.047f*snow*rim+ledge*.18f;
                heat+=(q.Relief-.5f)*.105f;
                if(depth>=0)
                {
                    // Prefer crust on the shallow margins. Keep the V2 cracks and
                    // moving folds visible through the hotter center.
                    float edge=.52f*q.Edge+.48f*Sqrt(Max(0,1-depth)/.79f)
                        +.31f*(.5f-skin)+.18f*(.5f-crust)-.09f*crack;
                    // The flatter, wider foot needs a slightly larger hot fraction.
                    float exposed=1-SmoothPlume((edge-.54f-.098f*floor)/.22f);
                    float melt=.38f+.21f*skin+.14f*crust+.07f*shear+.12f*ridge+.18f*crack;
                    heat=float.Lerp(heat,Max(heat,melt),exposed);
                    // Overturned lobes at the actual leading tip compress, break open
                    // and expose the interior. Leave the middle of the channel incandescent.
                    float bank=SmoothPlume((edge-.37f)*2.63f);
                    float gritShift=(q.Relief-.5f)*.13f+(skin-.5f)*.11f;
                    float crest=SmoothPlume(1-Abs(edge-.747f+gritShift)*6.9f);
                    float rough=2.7f*ridge+shear-.5f;
                    float atTip=SmoothPlume(1-(drifting-q.Arrival)*3.75f)*floor;
                    float flap=0;
                    if(atTip>0)
                    {
                        float rolls=Cos(23*(drifting-q.Arrival)+3.9f*drifting+rough*1.26f+q.Edge*3.6f);
                        flap=SmoothPlume((rolls-.01f)*1.85f)*atTip;
                    }
                    float plate=Plate(u,q.V,drifting,shear,rough,crack,out float lip);
                    heat+=.073f*lip+.09f*atTip*(1-flap);
                    heat=float.Lerp(heat,Min(heat,.052f+.098f*crust+.044f*shear),
                        Min(1,plate*(.36f+.99f*bank+.53f*floor)+.74f*flap)*(.94f-.43f*crack));
                    // A broken, sunlit upper lip over a dark sidewall and a thin, hot inner seam.
                    float wall=SmoothPlume((edge-.727f+gritShift)*12);
                    heat*=1-.65f*wall;
                    heat+=.21f*SmoothPlume(1-Abs(edge-.625f+gritShift)*18)*(.37f+.63f*skin);
                    heat=Max(heat,.34f*fracture*wall);
                    float light=Min(1,.31f+q.Relief*.75f+rough*.12f);
                    heat+=.09f*crest*light;
                }
                float cooling=SmoothPlume(chill*1.18f+rim*.17f);
                heat=heat*(1-cooling)+crack*cooling*(1-chill)*.65f;
                // Keep the whole contact imprint on the slope. Only the moving glow recedes.
                float opacity=SmoothPlume(age*24)*q.Opacity;
                float fringe=SmoothPlume((q.Edge-.87f)/.36f);
                opacity*=1-.74f*fringe;
                float rock=0;
                if(heat<.5f)
                {
                    float grit=(q.Relief-.44f)*(.4f+rim*.54f+cooling*.18f)+((relief-.58f)*.43f+ridge*.45f)*(1-cooling);
                    float cooledRelief=cooling==0?0:(q.Relief-.5f)*34+8*Sin(q.V*.61f+q.Relief*5);
                    rock=(grit*110+11+fringe*(snow*84+18)+cooling*(12+cooledRelief))*Math.Clamp(1-heat*2,0,1);
                }
                if(depth>=0)
                {
                    float bankLip=SmoothPlume(1-Abs(q.Edge-.86f+.14f*(q.Relief-.5f))*5.7f);
                    rock+=bankLip*(22+47*(q.Relief-.43f)+23*ridge)*(1-cooling);
                }
                var col=Palette[Byte(heat*255)];
                int R=Byte((col&255)+rock+fringe*(zone==0?28:4)),G=Byte(((col>>8)&255)+rock+snow*fringe*9);
                int B=Byte(((col>>16)&255)+rock+snow*fringe*15-heat*4);
                return (uint)(R|G<<8|B<<16|Byte(opacity*255)<<24);
        }
        // Move fragments in the same longitudinal coordinate as the front.
        // Each cell owns a cracked irregular plate with an independent angular velocity.
        private static float Plate(float u,float v,float travel,float shear,float rough,float crack,out float bright)
        {
            float x=u*.086f+.074f*rough+.052f*Sin(v*.32f);
            float y=(v-travel*64)*.057f+.067f*rough+.093f*Sin(.51f*u+travel*2);
            int ix=(int)Floor(x),iy=(int)Floor(y);
            int key=(ix&127)+(iy&511)*128;
            float f=PlateNoise[key],b=PlateNoise[(key+2221)&65535],a=PlateNoise[(key+5345)&65535];
            float dx=x-ix-.5f+.16f*(b-.5f),dy=y-iy-.5f+.17f*(a-.5f);
            float turn=6.28f*f+(a-.5f)*3.17f*travel;
            var (sn,cs)=SinCos(turn);
            float h=dx*cs+dy*sn,k=dy*cs-dx*sn;
            float size=.21f+.235f*b+.032f*rough;
            float cut=Max(Abs(h*.87f+k*.18f),Max(Abs(k)*1.39f,(Abs(h)+Abs(k))*.88f))-size;
            float fissure=Abs(k+h*.26f+.07f*rough+.11f*(a-.5f));
            float breakUp=SmoothPlume((.56f+.39f*Sin(2.57f*travel+key)-.54f)*3);
            cut+=breakUp*.053f;
            float split=breakUp*SmoothPlume((.07f-fissure)*31);
            float alpha=SmoothPlume(-cut*13.5f)*(1-split)*(1-SmoothPlume((crack-.56f)*3));
            bright=SmoothPlume(1-Abs(cut+.01f)*14)+split*.54f;
            return alpha*(.78f+.21f*shear);
        }
        private static float[] PlateNoise=CreatePlateNoise();
        private static float[] CreatePlateNoise(){
            var data=new float[65536];var rng=new Random(1507);
            for(int i=0;i<data.Length;i++)data[i]=rng.NextSingle();
            return data;
        }
        private static int Texel(float x,float y)=>(((int)y&2047)*256+((int)x&255))*4;
        private static float shift(float shear)=>91+13*shear;
    }
}
#endif
