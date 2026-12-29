#if NEX_BETA
using System;
using System.Threading.Tasks;
using Nex.App;
using Nex.Engine.Native;

namespace Nex.Tests;

internal static class VolcanicRenderTests
{
    public static void Run(TestRunner t)
    {
        // 扇形的最后一点仍是 2π 的浮点结果，不能替换为第一个点。
        for (int n = 1; n <= 32; n++)
        {
            var ring = DxRenderer.CachedFan(n);
            bool same = ring.Length == n;
            for (int i = 1; same && i <= n; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / n);
                same = EqualBits(sin, ring[i-1].Sin) && EqualBits(cos, ring[i-1].Cos);
            }
            t.Check(same, $"粒子扇形保持各顶点的原角度和舍入 {n}");
        }
        t.Check(DxRenderer.CachedFan(-1).IsEmpty && DxRenderer.CachedFan(0).IsEmpty &&
            DxRenderer.CachedFan(33).IsEmpty, "非常用分段数回退到原公式");

        foreach (var level in new[]{QualityLevel.VeryLow, QualityLevel.Low, QualityLevel.Medium,
            QualityLevel.High, QualityLevel.Ultra})
            CheckBubble(t, level);
        foreach (bool depth in new[]{false,true})
        foreach (bool texture in new[]{false,true})
        foreach (int first in new[]{0,13})
        foreach (int parts in new[]{1,7})
            CheckMesh(t, depth, texture, first, parts);
    }

    private static bool EqualBits(float a,float b) =>
        BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private static void CheckBubble(TestRunner t, QualityLevel level)
    {
        static float Ease(float v) { v=Math.Clamp(v,0,1); return v*v*(3-2*v); }
        var mesh=new VolcanicTerrain.BubbleShape(level);
        int sides=8+4*(int)level;
        ReadOnlySpan<float> radii=[0,.28f,.51f,.72f,.87f,.96f,1.02f,1.16f,1.35f];
        bool profile=mesh.Profile.Length==sides*radii.Length && mesh.Angle.Length==sides;
        bool order=mesh.Triangles.Length==sides*(radii.Length-1)*6;
        int cursor=0;
        for(int i=0;i<sides;i++)
        {
            float angle=MathF.PI+i*MathF.Tau/sides;
            (float sy,float cx)=MathF.SinCos(angle);
            profile &= EqualBits(mesh.Angle[i],angle);
            for(int j=0;j<radii.Length;j++)
            {
                var sample=mesh.Profile[i*radii.Length+j];
                float u=radii[j],top=MathF.Sqrt(MathF.Max(0,1-u*u));
                profile &= EqualBits(sample.X,u*cx) && EqualBits(sample.Y,u*sy) && EqualBits(sample.Top,top)
                    && EqualBits(sample.Rim,Ease((u-.40f)*2.5f)*Ease((1.2f-u)*3))
                    && EqualBits(sample.Light,MathF.Max(0,-.49f*cx*u-.51f*sy*u+.69f*top))
                    && EqualBits(sample.Edge,Ease((1-u)*3)) && sample.Fade==(j==8?0:j==7?.62f:1);
                if(j==0) continue;
                int band=i<sides/2?radii.Length-j:j;
                int k=band*sides+i, right=band*sides+(i+1)%sides;
                ReadOnlySpan<int> expected=[k-sides,k,right,k-sides,right,right-sides];
                order &= mesh.Triangles.AsSpan(cursor,6).SequenceEqual(expected);
                cursor+=6;
            }
        }
        t.Check(profile, $"气泡各环带采样和受光逐位保持 {level}");
        t.Check(order && cursor==mesh.Triangles.Length, $"气泡破裂时仍从后往前绘制 {level}");
    }

    private static void CheckMesh(TestRunner t, bool depth, bool texture, int first, int parts)
    {
        const int start=5, count=57;
        const float surfaceZ=-.625f;
        int n=parts==1?37:16387, stride=depth?3:2;
        var xyz=new float[n*stride];
        var uv=texture?new float[2*n]:null;
        var rgba=new uint[n];
        var indices=new int[count+1];
        for(int i=0;i<xyz.Length;i++) xyz[i]=i*.125f-10;
        if(uv!=null)for(int i=0;i<uv.Length;i++)uv[i]=1-i*.0625f;
        for(int i=0;i<n;i++)rgba[i]=0xff000000u+(uint)i;
        for(int i=0;i<count;i++)indices[i]=i==0?n-1:(i*13)%n;
        indices[count]=int.MaxValue;
        var vertices=new DxRenderer.Vertex[first+n+1];
        var faces=new int[start+count+1];
        Array.Fill(faces,-1);
        var mesh=new DxRenderer.MeshCopy(vertices,faces,xyz,rgba,indices,uv,n,count,first,start,depth,surfaceZ);
        if(parts==1)mesh.Pack(0,1);
        else Parallel.For(0,parts,i=>mesh.Pack(i,parts));
        bool ok=faces[start-1]==-1 && faces[start+count]==-1 && vertices[first+n]==default
            && (first==0 || vertices[first-1]==default);
        for(int i=0;i<n;i++)
            ok &= vertices[first+i]==new DxRenderer.Vertex(xyz[stride*i],xyz[stride*i+1],
                depth?xyz[stride*i+2]:surfaceZ,uv?[i*2]??0,uv?[i*2+1]??0,rgba[i]);
        for(int i=0;i<count;i++)ok &= faces[start+i]==first+indices[i];
        t.Check(ok,$"网格分片与原坐标、深度、纹理、顶点序和索引偏移一致 {depth}/{texture}/{first}/{parts}");
    }
}
#endif
