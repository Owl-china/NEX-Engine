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
        internal static readonly byte[] Skin=File.ReadAllBytes(VPath("basalt.dat"));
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
                }
                float cooling=SmoothPlume(chill*1.18f+rim*.17f);
                heat=heat*(1-cooling)+crack*cooling*(1-chill)*.65f;
                // Keep the whole contact imprint on the slope. Only the moving glow recedes.
                float opacity=SmoothPlume(age*24)*q.Opacity;
                float fringe=SmoothPlume((q.Edge-.87f)/.36f);
                opacity*=1-.74f*fringe;
                float grit=(q.Relief-.44f)*(.4f+rim*.54f+cooling*.18f)+((relief-.58f)*.43f+ridge*.45f)*(1-cooling);
                float cooledRelief=(q.Relief-.5f)*34+8*Sin(q.V*.61f+q.Relief*5);
                float rock=(grit*110+11+fringe*(snow*84+18)+cooling*(12+cooledRelief))*Math.Clamp(1-heat*2,0,1);
                var col=Palette[Byte(heat*255)];
                int R=Byte((col&255)+rock+fringe*(zone==0?28:4)),G=Byte(((col>>8)&255)+rock+snow*fringe*9);
                int B=Byte(((col>>16)&255)+rock+snow*fringe*15-heat*4);
                return (uint)(R|G<<8|B<<16|Byte(opacity*255)<<24);
        }
        private static int Texel(float x,float y)=>(((int)y&2047)*256+((int)x&255))*4;
        private static float shift(float shear)=>91+13*shear;
    }
}
#endif
