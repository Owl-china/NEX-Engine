using System;
using System.Numerics;

namespace Nex.VxlGeometry;

/// <summary>Per-limb treatment for neutral metal. Pass the same indexed unit faces to Build, Align and Filter.</summary>
public sealed class PanelRefinement
{
    private struct Ring
    {
        public Vector3 Area;
        public Vector3 Curvature;
        public float MetalSum, MetalCount, Weight, Bend, Rim;
    }

    private readonly int _levels;
    private readonly Ring[] _ring;
    private readonly float[] _luma;
    private readonly float _strength;
    private readonly byte[] _tones = new byte[256 * 45];
    private PanelRefinement(int count, float[] luma, float strength, Vector3[] materials, int levels)
    {
        _levels = levels;
        _ring = new Ring[count];
        _luma = luma;
        _strength = strength;
        // 保持原色相。只允许相同色偏的近邻色阶，避免冷灰装甲串到暖灰。
        for (int row=0;row<256;row++)
        {
            if (luma[row] <= 0) continue;
            var tint=materials[row]-new Vector3(luma[row]);
            var table = _tones.AsSpan(row*45,45);
            table.Fill((byte)row);
            for (int j=0;j<256;j++)
            {
                if (luma[j]<=0 || MathF.Abs(luma[j]-luma[row])>22) continue;
                if (Vector3.DistanceSquared(tint,materials[j]-new Vector3(luma[j]))>16) continue;
                for (int d=0;d<table.Length;d++)
                {
                    float target=luma[row]+d-22;
                    if (MathF.Abs(luma[j]-target)<MathF.Abs(luma[table[d]]-target)-.1f)
                        table[d]=(byte)j;
                }
            }
        }
    }

    // 只统计中性金属，忽略阵营色、玻璃和纯黑色。按部件分析，不依赖文件名。
    /// <summary>Supply 256 RGB entries in 0..255. Use zero for protected paint. Quad.Color is palette row times levels.</summary>
    public static PanelRefinement? Build(Quad[] faces, int vertexCount, Vector3[] materials, int levels)
    {
        if (materials.Length != 256 || levels < 1) throw new ArgumentException("Expected 256 palette rows and a positive shade count.");
        if (faces.Length < 96) return null;
        var luma = new float[256];
        Span<int> hist = stackalloc int[256];
        hist.Clear();
        for (int i = 0; i < materials.Length; i++)
            luma[i] = Math.Clamp(Vector3.Dot(materials[i], new(.26f,.61f,.13f)),0f,255f);
        int count = 0;
        foreach (var q in faces)
        {
            int y = (int)MathF.Round(luma[q.Color/levels]);
            if (y == 0) continue;
            hist[y]++; count++;
        }
        if (count < 64 || count < faces.Length / 5) return null;
        int left = (count+1)/2, median = 0;
        while (median < 255 && (left -= hist[median]) > 0) median++;
        float strength = Math.Clamp((104f-median)/20,0,1);
        if (strength <= 0) return null;
        return new PanelRefinement(vertexCount,luma,strength,materials,levels);
    }


    // 同材质内部的边成对消去，余下的是金属与其他涂装的交界。
    // 仅放松相邻且反向的锯齿拐点，孤立直角和交叉处保留。
    public void Align(Quad[] faces, Vector3[] grid, Vector3[] p, Vector3[] limits)
    {
        if (ReferenceEquals(p,grid) || p.Length != grid.Length || p.Length != _ring.Length || limits.Length != p.Length)
            throw new ArgumentException("Expected separate grid and position buffers with matching lengths.");
        Array.Clear(_ring);
        var edges = new int[6*p.Length];
        void Edge(int i, int j)
        {
            var d = grid[j] - grid[i];
            int slot = d.X != 0 ? 0 : d.Y != 0 ? 2 : 4;
            if (d.X + d.Y + d.Z < 0) slot++;
            edges[6*i+slot] ^= j+1;
            edges[6*j+(slot^1)] ^= i+1;
        }
        foreach (var q in faces)
        {
            var area=Vector3.Cross(p[q.C]-p[q.A],p[q.D]-p[q.B]);
            _ring[q.A].Area+=area; _ring[q.B].Area+=area; _ring[q.C].Area+=area; _ring[q.D].Area+=area;
            _ring[q.A].Weight++; _ring[q.B].Weight++; _ring[q.C].Weight++; _ring[q.D].Weight++;
            if (_luma[q.Color/_levels]==0) continue;
            Edge(q.A,q.B); Edge(q.B,q.C); Edge(q.C,q.D); Edge(q.D,q.A);
        }
        var corner = new Vector3[p.Length];
        for (int i=0;i<p.Length;i++)
        {
            int a=-1,b=-1;
            for (int k=6*i;k<6*i+6;k++)
            {
                int j=edges[k]-1;
                if(j<0) continue;
                if(a<0) a=j;
                else if(b<0) b=j;
                else {b=-1;break;}
            }
            if(b<0) continue;
            corner[i]=(grid[a]-grid[i])+(grid[b]-grid[i]);
        }
        var next=(Vector3[])p.Clone();
        for (int i=0;i<p.Length;i++)
        {
            if(corner[i]==Vector3.Zero) continue;
            int turns=0;
            var move=Vector3.Zero;
            for(int k=6*i;k<6*i+6;k++)
            {
                int j=edges[k]-1;
                if(j<0) continue;
                if(Vector3.Dot(corner[i],corner[j]) < -1.5f) turns++;
                move+=p[j]-p[i];
            }
            if(turns==0) continue;
            var n=_ring[i].Area;
            float length=n.LengthSquared();
            if(length<.001f) continue;
            move-=n*(Vector3.Dot(n,move)/length);
            move*=(_strength*(turns == 2 ? .24f : .16f));
            var bound=limits[i];
            for(int j=0;j<3;j++)
            {
                if(bound[j]>.2f) bound[j]=.497f;
                else move[j]=0;
            }
            next[i]=grid[i]+Vector3.Clamp(p[i]-grid[i]+move,-bound,bound);
        }
        // 两条对角线中点允许沿面内错开。只校正垂直分量，避免把梯形强行拉成平行四边形。
        for (int pass=0;pass<5;pass++)
        {
            Array.Clear(corner);
            foreach(var q in faces)
            {
                var a=next[q.A]; var b=next[q.B]; var c=next[q.C]; var d=next[q.D];
                var n=Vector3.Cross(c-a,d-b);
                float n2=n.LengthSquared();
                if(n2<.0001f) continue;
                float amount=Vector3.Dot((a-b)+(c-d),n)/n2;
                var step=n*(amount*.36f*_strength);
                corner[q.A]-=step; corner[q.C]-=step;
                corner[q.B]+=step; corner[q.D]+=step;
            }
            for(int i=0;i<p.Length;i++)
            {
                if(corner[i].LengthSquared()<1e-10f)continue;
                var bound=limits[i];
                for(int j=0;j<3;j++) if(bound[j]>.2f)bound[j]=.497f;
                var move=next[i]-grid[i]+corner[i]/_ring[i].Weight;
                next[i]=grid[i]+Vector3.Clamp(move,-bound,bound);
            }
        }
        // 几何点不分裂，只有两个三角形绕序和面积都可靠时才接受。
        for(int pass=0;pass<4;pass++)
        {
            bool changed=false;
            foreach(var f in faces)
            {
                int a=f.A,b=f.B,c=f.C,d=f.D;
                if(next[a]==p[a] && next[b]==p[b] && next[c]==p[c] && next[d]==p[d])continue;
                if(Vector3.DistanceSquared(next[a],next[c])>Vector3.DistanceSquared(next[b],next[d]))
                    (a,b,c,d)=(b,c,d,a);
                var n=Vector3.Cross(grid[b]-grid[a],grid[d]-grid[a]);
                var u=Vector3.Cross(next[b]-next[a],next[c]-next[a]);
                var v=Vector3.Cross(next[c]-next[a],next[d]-next[a]);
                if(Vector3.Dot(u,n)>.001f && Vector3.Dot(v,n)>.001f &&
                   Vector3.Dot(u,v)>.86f*MathF.Sqrt(u.LengthSquared()*v.LengthSquared())) continue;
                next[a]=p[a]; next[b]=p[b]; next[c]=p[c]; next[d]=p[d];
                changed=true;
            }
            if(!changed){next.CopyTo(p,0);break;}
        }
    }

    public void Filter(Quad[] faces, Vector3[] p, Vector3[] normals)
    {
        Array.Clear(_ring);
        void Corner(int i, int j, int k, Vector3 area, float luma)
        {
            ref var r = ref _ring[i];
            r.Area += area;
            r.Curvature += (p[j]-p[i])+(p[k]-p[i]);
            r.Weight += 2;
            if (luma > 0) { r.MetalSum += luma; r.MetalCount++; }
        }
        foreach (var q in faces)
        {
            float y = _luma[q.Color/_levels];
            var n = Vector3.Cross(p[q.C]-p[q.A],p[q.D]-p[q.B]);
            Corner(q.A,q.B,q.D,n,y); Corner(q.B,q.C,q.A,n,y);
            Corner(q.C,q.D,q.B,n,y); Corner(q.D,q.A,q.C,n,y);
        }
        for (int i=0; i<p.Length; i++)
        {
            ref var r = ref _ring[i];
            if (r.MetalCount == 0 || r.Area.LengthSquared()<.0001f) continue;
            var raw = Vector3.Normalize(r.Area);
            r.Rim = Math.Clamp(1f-2*r.MetalCount/r.Weight,0,.5f);
            float bend = Vector3.Dot(r.Curvature,raw)/r.Weight;
            r.Bend = Math.Clamp(bend,-.25f,.25f);
            // 把轻微起伏的平板法线收束到主方向，大折角保留原来方向。
            var n = normals[i];
            if (Vector3.Dot(n,raw) < .35f) continue;
            // 缓和被台阶打碎的法线。过渡角只由共用的局部曲面决定。
            n = Vector3.Normalize(Vector3.Lerp(n,raw,.18f));
            var v = Vector3.Abs(n);
            float axis = Math.Max(v.X,Math.Max(v.Y,v.Z));
            var guide = v.Z == axis ? Vector3.UnitZ : v.X == axis ? Vector3.UnitX : Vector3.UnitY;
            float flat = Math.Clamp((axis - .88f)/.104f,0,1);
            var target = Vector3.Lerp(n,guide*MathF.Sign(Vector3.Dot(guide,n)),flat*.71f);
            normals[i] = Vector3.Normalize(Vector3.Lerp(normals[i],target,_strength));
        }
    }
    public void Shade(int i, ref int color, ref uint ao)
    {
        int row = color / _levels;
        float y=_luma[row];
        ref var r=ref _ring[i];
        if (y <= 0 || r.MetalCount == 0) return;
        float local = r.MetalSum/r.MetalCount;
        float lift = Math.Clamp((y-48)/31,0,1)*Math.Clamp((138-y)/40,0,1)*10;
        float tone = y + (Math.Clamp(local-y,-15,15)*.47f+lift)*_strength;
        int near = _tones[row*45+22+Math.Clamp((int)MathF.Round(tone-y),-22,22)];
        color=near*_levels;
        y=_luma[color/_levels];
        float gain = Math.Clamp((y-40)/32,0,1)*.031f;
        float blend = Math.Clamp((tone-y)/Math.Max(60,y),-.1f,.1f)*.85f;
        float crease = Math.Clamp(r.Bend-.035f,0,.19f);
        float edge = Math.Clamp(-r.Bend-.04f,0,.12f);
        ao=(uint)Math.Clamp(MathF.Round(ao*(1+_strength*(gain+blend-crease+edge*.65f-r.Rim*.18f))),96,255);
    }
}
