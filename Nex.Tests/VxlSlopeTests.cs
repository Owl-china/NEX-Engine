#if NEX_BETA
using System;
using System.Numerics;
using System.Collections.Generic;
using Nex.VxlGeometry;

namespace Nex.Tests;
internal static class VxlSlopeTests
{
    internal static void Run(TestRunner t)
    {
        static (Vector3[] grid, Quad[] faces) Strip(string directions,int axis=0,int sign=1)
        {
            var points=new List<Vector3>();
            var faces=new List<Quad>();
            Vector3 p=new(90,90,90), up=default,run=default,rise=default;
            run[axis]=1; rise[(axis+1)%3]=sign; up[(axis+2)%3]=1;
            points.Add(p);points.Add(p+up);
            foreach(char c in directions)
            {
                p+=c=='x'?run:c=='+'?rise:-rise;
                int j=points.Count;
                faces.Add(new Quad(j-2,j-1,j+1,j,j%4));
                points.Add(p);points.Add(p+up);
            }
            return (points.ToArray(),faces.ToArray());
        }
        static bool[] Fit(Vector3[] grid, Quad[] faces,out Vector3[] mesh,float limit=.39f)
        {
            mesh=(Vector3[])grid.Clone();
            var limits=new Vector3[mesh.Length];
            Array.Fill(limits,new Vector3(limit));
            return Staircase.Reconstruct(grid,faces,mesh,limits);
        }
        int fitted=0;
        float peak=0;
        foreach(int pitch in new[]{1,2,3,5,8})
        for(int axis=0;axis<3;axis++)
        foreach(int sign in new[]{-1,1})
        {
            string stairs=new string('x',pitch);
            for(int j=0;j<12;j++) stairs+="+"+new string('x',pitch);
            var (grid,faces)=Strip(stairs,axis,sign);
            var mask=Fit(grid,faces,out var mesh);
            var again=Fit(grid,faces,out var copy);
            bool complete=true, repeat=true,regular=true;
            var normal=Vector3.Zero;
            normal[axis]=-1; normal[(axis+1)%3]=sign*pitch;
            normal=Vector3.Normalize(normal);
            int margin=2*(pitch+1);
            for(int i=margin;i<mesh.Length-margin;i++)
            {
                complete&=mask[i];
                repeat&=copy[i]==mesh[i] && mask[i]==again[i];
                peak=Math.Max(peak,Math.Abs(Vector3.Dot(mesh[i]-mesh[margin],normal)));
                if(mask[i]) fitted++;
            }
            foreach(var f in faces)
            {
                var n=Vector3.Cross(grid[f.B]-grid[f.A],grid[f.D]-grid[f.A]);
                var m=Vector3.Cross(mesh[f.B]-mesh[f.A],mesh[f.D]-mesh[f.A]);
                regular&=Vector3.Dot(n,m)>0;
            }
            t.Check(complete && regular && repeat,$"坡比 1:{pitch} 轴 {axis} 方向 {sign} 连续、绕序正确、可重复");
        }
        Console.WriteLine($"Slope samples: {fitted}, max plane residual {peak:F7} voxels");
        t.Check(peak<.00005f,"跨材质的阶梯重建成共面三角形");
        foreach(string shape in new[]{"xxxxxxxx","xxxx++++","xxx+xxxx","xxx+xx-xxx","xxx++xxx++xxx"})
        {
            var (grid,faces)=Strip(shape);
            var mask=Fit(grid,faces,out var mesh);
            t.Check(Array.IndexOf(mask,true)<0 && grid.AsSpan().SequenceEqual(mesh),"保留直角、台座和凸起 "+shape);
        }
        var (slim,strip)=Strip("xxx+xxx+xxx+xxx+xxx");
        Fit(slim,strip,out var thin,.095f);
        bool protectedWall=true;
        for(int i=0;i<thin.Length;i++)
            protectedWall &= Vector3.Abs(thin[i]-slim[i]).Y<.096f;
        t.Check(protectedWall,"单体素薄壁不被削穿");
        var (flat,quad)=Strip("x");
        Vector3[] normals=[Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitX,Vector3.UnitX];
        Staircase.FilterNormals(quad,[true,true,true,true],normals);
        t.Check(normals[0]==Vector3.UnitZ && normals[3]==Vector3.UnitX,"斜面法线不跨越直角");
        normals=[Vector3.UnitZ,Vector3.UnitZ,new(.2f,0,1),new(.2f,0,1)];
        Staircase.FilterNormals(quad,[true,true,false,false],normals);
        t.Check(normals[0].X>0 && normals[0].Z>.97f && normals[2]==new Vector3(.2f,0,1),"只在已拟合的点上过渡高光");
        var baseline=(Vector3[])flat.Clone();
        baseline[0]+=new Vector3(.12f);
        var keep=baseline[0];
        Staircase.Reconstruct(flat,quad,baseline,new Vector3[flat.Length]);
        t.Check(baseline[0]==keep,"没有阶梯时完全保留已有网格");

        // 同一条坡面，两侧截面有不一致的轴向位移。
        var (profile, sides) = Strip("xx+xx+xx+xx+xx+xx+xx");
        var perturbed = (Vector3[])profile.Clone();
        var bounds = new Vector3[profile.Length];
        Array.Fill(bounds, new Vector3(.39f));
        perturbed[16].Z += .35f;
        var covered = Staircase.Reconstruct(profile, sides, perturbed, bounds);
        var q = sides[8];
        var twist = (perturbed[q.A] - perturbed[q.B]) + (perturbed[q.C] - perturbed[q.D]);
        t.Check(covered[16] && twist.Length() < .1f, "截面之间的局部错位不会挤出尖角");
        var region = SurfaceFairing.ShadingRegion(sides, covered);
        t.Check(region[16] && region[17], "材质边界两侧保持连续的反光");
        var isolated = new bool[profile.Length];
        isolated[16] = true;
        region = SurfaceFairing.ShadingRegion(sides, isolated);
        t.Check(region[14] && region[19] && !region[20] && !isolated[19],
            "法线过渡仅延伸到相邻面，原有拟合标记不变");
        // 12×12 有界薄板，包含交替的涂装台阶和单点非共面扰动。
        var palette = new Vector3[256];
        var plate = new Vector3[13*13];
        var panelFaces = new List<Quad>();
        for (int y = 0; y <= 12; y++)
        for (int x = 0; x <= 12; x++)
        {
            int v = y * 13 + x;
            plate[v] = new Vector3(x, y, 0);
            if (x < 12 && y < 12)
                panelFaces.Add(new Quad(v, v+1, v+14, v+13, (x+y<14 ? 91 : 16)*32));
        }
        var pf = panelFaces.ToArray();
        t.Check(PanelRefinement.Build(pf, plate.Length, palette, 32) == null, "非金属部件跳过校正");
        palette[91] = new Vector3(106,106,119);
        t.Check(PanelRefinement.Build(pf, plate.Length, palette, 32) == null, "亮银色基准不重复提亮");
        palette[91] = new Vector3(82,82,95);
        palette[90] = new Vector3(94,94,107);
        palette[65] = new Vector3(95,95,82);
        var panel = PanelRefinement.Build(pf, plate.Length, palette, 32)!;
        var sheet = (Vector3[])plate.Clone();
        var clamps = new Vector3[plate.Length];
        Array.Fill(clamps, new Vector3(.39f,.39f,.095f));
        sheet[42].Z=.09f;
        var orig = (Vector3[])sheet.Clone();
        panel.Align(pf, plate, sheet, clamps);
        panel.Align(pf, plate, orig, clamps);
        t.Check(plate[42].Z==0 && MathF.Abs(sheet[42].Z)<.09f && sheet.AsSpan().SequenceEqual(orig),
            "消减面内扭曲，重复运行得到相同结果，输入网格保持原样");
        t.Check(Array.TrueForAll(sheet, point=>MathF.Abs(point.Z)<=.095f), "薄板不超出厚度约束");
        bool oriented=true;
        foreach(var face in pf)
        {
            var a=sheet[face.A]; var b=sheet[face.B]; var c=sheet[face.C]; var d=sheet[face.D];
            oriented &= Vector3.Cross(b-a,c-a).Z>0 && Vector3.Cross(c-a,d-a).Z>0;
        }
        t.Check(oriented && sheet[7*13+7]!=plate[7*13+7], "斜向涂装边界得到调整，三角形朝向不变");
        var shade = new Vector3[sheet.Length];
        Array.Fill(shade,Vector3.UnitZ);
        panel.Filter(pf,sheet,shade);
        int painted=16*32; uint occlusion=215;
        panel.Shade(42,ref painted,ref occlusion);
        t.Check(painted==16*32 && occlusion==215,"保留阵营色和原有遮蔽");
        painted=91*32;
        panel.Shade(42,ref painted,ref occlusion);
        t.Check(painted==90*32 && occlusion<=255,"冷灰金属沿同一色相提亮");

    }
}
#endif

