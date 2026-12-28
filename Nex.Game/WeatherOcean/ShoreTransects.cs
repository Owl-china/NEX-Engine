#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
namespace Nex.App;
internal sealed partial class OceanMesh
{
    internal sealed partial class LabFloor
    {
        private readonly byte[][] _coast=new byte[21][];
        // Index by biome so that an adjacent snow or desert tile cannot inherit living coral or grass.
        private static readonly int[][] LocalKinds=[
            [1,4,7,8,9,10,13,14,16,18,20],
            [1,2,3,4,7,8,9,10,12,13,14,15,16,18,19,20],
            [1,4,5,6,8,11,12,13,14,17,20],
            [1,4,7,8,12,13,18,20]];
        private readonly byte[] _coastChoice=new byte[4*256];
        private readonly bool[] _oriented=new bool[21];
        private static readonly int[] ReefKinds=[3,2,15,19,3,15,2,19,15,2,3,19,2,3,19,15];
        private readonly float[] _coastOpacity=new float[Stride*Stride];
        private void InitCoast(WaterDepthMap sea)
        {
            foreach(var r in OceanRegion.All){
                var bytes=Bc7Dds.Panel(Path.ChangeExtension(PathFor(r.Anchor,false),".coast.dds"),256,512).Rgba;
                _gardens.Coast(bytes,r.Profile);
                _oriented[r.Profile]=_gardens.Living(r.Profile)||_gardens.Rocky(r.Profile);
                _coast[r.Profile]=bytes;
            }
            // The lake row is also used for the bare sand between patches.
            for(int zone=0;zone<LocalKinds.Length;zone++)for(int i=0;i<256;i++){
                var ids=LocalKinds[zone];
                int profile=ids[i%ids.Length];
                if(zone==1 && _gardens.Living(3) && (i*73%256)<114*_gardens.Reefs)
                    profile=ReefKinds[(i/16+i*3)%ReefKinds.Length];
                _coastChoice[zone*256+i]=(byte)profile;
            }
            for(int y=0;y<Size;y++)
            for(int x=0;x<Size;x++){
                var t=sea[x,y];
                if(t.Kind is WaterKind.Beach or WaterKind.None || t.Bed is
                    Seabed.Coral or Seabed.Grass or Seabed.Trench or Seabed.Reef or Seabed.SeaCave or Seabed.Sinkhole)continue;
                int k=y*Stride+x;
                _coastOpacity[k]+=.25f;_coastOpacity[k+1]+=.25f;
                _coastOpacity[k+Stride]+=.25f;_coastOpacity[k+Stride+1]+=.25f;
            }
        }
        internal const int Plain=37;
        internal readonly Vector4[] Ground=new Vector4[MaxPoints];
        private Texture? _materials;
        internal Texture GroundAtlas()
        {
            if(_materials!=null)return _materials;
            // Four rows of five paired 256px transects plus one row of biome lookup indices.
            const int width=1280;
            byte[] bytes=new byte[width*(2049+WaterLens.StripHeight)*4];
            for(int i=0;i<20;i++)for(int j=0;j<512;j++)
                Buffer.BlockCopy(_coast[i+1],j*1024,bytes,((i/5*512+j)*width+i%5*256)*4,1024);
            for(int zone=0;zone<LocalKinds.Length;zone++)for(int i=0;i<256;i++){
                int p=(2048*width+256*zone+i)*4;
                int profile=_coastChoice[zone*256+i];
                // Supply the two indices directly. Per-fragment addressing then only
                // needs a scale, no division/modulo or extra lookup for orientation.
                bytes[p]=(byte)((profile-1)%5);
                bytes[p+1]=(byte)((profile-1)/5);
                bytes[p+2]=(byte)(_oriented[profile]?255:0);
            }
            if (Style.Caustics > 0) WaterLens.Copy(bytes,width,0,2049,true);
            return _materials=Texture.FromLinearGround(width,2049+WaterLens.StripHeight,bytes);
        }
        private Vector3 Material(int zone,int i,int j,float a,float b,float mid)
        {
            uint n=unchecked((uint)(i*43933+j*103231));
            n^=n>>15;n=unchecked(n*0x86d15a35u);n^=n>>13;
            int profile=zone==1 ? _coastChoice[256+(int)(n&255)]
                : LocalKinds[zone][n%LocalKinds[zone].Length];
            var data=_coast[profile];
            float u=128+a*((n&32)==0?194:-194),v=128+b*((n&64)==0||_oriented[profile]?194:-194);
            int k=((int)u+256*(int)v)*4;
            Vector3 Read(int pos){
                var sample=new Vector3(data[pos],data[pos+1],data[pos+2]);
                return sample*(.71f+data[pos+3]*.0022f);
            }
            return Vector3.Lerp(Read(k),Read(k+262144),mid);
        }
        internal float CoastVisibility(int tx,int ty,float a,float b,float depth)
        {
            int k=ty*Stride+tx;
            float open=float.Lerp(float.Lerp(_coastOpacity[k],_coastOpacity[k+1],a),
                float.Lerp(_coastOpacity[k+Stride],_coastOpacity[k+Stride+1],a),b);
            float visibility=Smooth((open-.51f)*2.04f)*Smooth((depth-.24f)*1.25f)*(1-Smooth((depth-7.2f)*.172f));
            if(visibility<.002f)return 0;
            float u=tx-ty+a-b,v=tx+ty+a+b-2*WeatherLabMap.Center;
            float limit=MathF.Min(MathF.Abs(u-WeatherLabMap.East),MathF.Abs(u-WeatherLabMap.West));
            return visibility*Smooth((limit-.9f)*.38f);
        }

        internal uint CoastColor(int tx,int ty,float a,float b,float depth,float d,float wind,float crest,uint color,float visibility)
        {
            if (visibility <= 0 || crest*1.35f >= 1) return color;
            float u=tx-ty+a-b,v=tx+ty+a+b-2*WeatherLabMap.Center;
            int zone=WeatherLabMap.Zone(tx,ty);
            float mid=Smooth((depth-2.55f)*.191f);
            float x=(u+.14f*wind+.77f*d)/13f,y=(v+.2f*d)/18f;
            int i=(int)MathF.Floor(x+.5f),j=(int)MathF.Floor(y+.5f);
            float p=x-i,q=y-j;
            int sx=Math.Sign(p),sy=Math.Sign(q);
            float wx=.5f*Smooth((MathF.Abs(p)-.36f)/.14f),wy=.5f*Smooth((MathF.Abs(q)-.36f)/.14f);
            Vector3 Row(int r,float t){
                var m=Material(zone,i,r,p,t,mid);
                return wx>0?Vector3.Lerp(m,Material(zone,i+sx,r,p-sx,t,mid),wx):m;
            }
            var tint=Row(j,q);
            if(wy>0)tint=Vector3.Lerp(tint,Row(j+sy,q-sy),wy);
            var albedo=Vector3.Lerp(new Vector3(.39f,.72f,.71f),new Vector3(.14f,.4f,.5f),mid);
            var light=new Vector3(color&255,(color>>8)&255,(color>>16)&255);
            var bed=albedo*tint+new Vector3(1,20,37);
            float f=visibility*(.48f-.13f*mid)*(1-Saturate(crest*1.35f));
            var answer=Vector3.Lerp(light,bed,f);
            return Pack(answer.X,answer.Y,answer.Z);
        }
    }
}
#endif
