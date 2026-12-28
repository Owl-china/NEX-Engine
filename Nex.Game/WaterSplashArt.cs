#if NEX_BETA
using System;
using System.IO;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 每幅图集是同一次喷溅的 8×6 帧。水柱和水面波纹分层，波纹在舰船下面。
    private readonly Texture?[] _waterBursts = new Texture?[15];
    private const int RingSegments = 48;
    private readonly float[] _impactRingXY = new float[RingSegments*4*2];
    private readonly uint[] _impactRingColors = new uint[RingSegments*4];
    private readonly int[] _impactRingIndices = new int[RingSegments*3*6];

    private void LoadWaterBursts()
    {
        if (_breakupRules.Enabled && _breakupRules.Limit>0) _burstArt??=new();
        int native=0;
        for (int i=0; i<_waterBursts.Length; i++)
        {
            if (_waterBursts[i] != null) continue;
            string file = Path.Combine(AppContext.BaseDirectory,"Assets","GroundV3","WaterImpacts",
                $"splash{i/3+1}_{i%3+1}.png");
            var dds = Nex.Engine.Formats.Bc7Dds.ForPng(file);
            if (dds != null && dds.Width % 8 == 0 && dds.Height*8 == dds.Width*6 && dds.Levels == 1)
            {
                _waterBursts[i] = Texture.FromBc7(dds);
                native++;
                continue;
            }
            if (!File.Exists(file)) continue;
            var art = PngDecoder.Decode(file);
            if (art.Width % 8 == 0 && art.Height*8 == art.Width*6)
                _waterBursts[i] = Texture.FromPixels(art.Width,art.Height,art.Rgba);
        }
        if (native > 0) Console.WriteLine($"WaterImpacts BC7 GPU {native}");
    }

    private void ReleaseWaterBursts()
    {
        foreach (var tex in _waterBursts) tex?.Dispose();
        Array.Clear(_waterBursts);
        _burstArt?.Dispose();
        _burstArt=null;
    }

    private static float BurstSpan(SplashTier tier) => tier switch
    {
        SplashTier.Bullet => 30, SplashTier.Autocannon => 49, SplashTier.Shell => 81,
        SplashTier.Heavy => 117, _ => 162
    };

    private bool ImpactScreen(Effect e, out float x, out float y, out float width)
    {
        var pt = TileToScreen(e.X,e.Y);
        width = BurstSpan(e.Splash.Tier)*Zoom;
        x = pt.X + TileWidth*Zoom*.5f;
        y = pt.Y - GroundLift(e.X,e.Y);
        if (x < -width || x > Width+width || y < -width || y > Height+width) return false;
            y -= _sea.HeightAt(e.X,e.Y,_waterDepth)*SeaWaves.HeightScale*_waterDepth.WaveFactor(e.X,e.Y)*TileHeight*Zoom;
        return true;
    }

    private void DrawWaterBurst(Effect e)
    {
        if (!ImpactScreen(e,out float x,out float y,out float w)) return;
        DrawImpactFrame(e.Splash.Tier,e.Splash.Variant,e.Progress,x,y,w,1);
    }

    private bool DrawImpactFrame(SplashTier tier,int variant,float phase,float x,float y,float w,float alpha)
    {
        int start = 3*(int)tier;
        var atlas = _waterBursts[start+variant] ?? _waterBursts[start]
            ?? _waterBursts[start+1] ?? _waterBursts[start+2];
        if (atlas == null) return false;
        float frame = phase*58;
        if (frame<0 || frame >= 48) return true;
        int n = (int)frame;
        int cell = atlas.Width/8;
        Renderer.DrawRegion(atlas,n%8*cell,n/8*cell,cell,cell,x-w*.5f,y-w*.72f,w,w,alpha);
        return true;
    }

    private void DrawImpactRipples()
    {
        foreach (var e in _world.Effects)
        {
            if (e.Kind != EffectKind.WaterSplash ||
                !ImpactScreen(e,out float x,out float y,out float w)) continue;
            DrawImpactRing(e,x,y,w,e.Progress,1f);
            if (e.Progress > .19f && e.Splash.Tier >= SplashTier.Shell)
                DrawImpactRing(e,x,y,w*.74f,(e.Progress-.19f)/.81f,.63f);
        }
    }

    private void DrawImpactRing(Effect e,float x,float y,float width,float t,float strength)=>
        DrawWaterRing(e.X,e.Y,e.Splash.Variant,x,y,width,t,strength);

    private void DrawWaterRing(float wx,float wy,int variant,float x,float y,float width,float t,float strength)
    {
        float radius = width*(.044f+.53f*MathF.Sqrt(t));
        float thickness = MathF.Min(radius*.24f,MathF.Max(1f,width*.025f)*(1-.5f*t));
        float alpha = strength*(1-t)*(1-t*.64f);
        int segments = width<55 ? 20 : width<125 ? 32 : RingSegments;
        int count = 0;
        // 深色波谷与迎光浪尖。把每段反投影回世界格，岸上不画波纹。
        for (int i=0; i<segments; i++)
        {
            float a = MathF.Tau*i/segments;
            var (sn,cs) = MathF.SinCos(a);
            float rough = Hash01(i+17,variant+69);
            float r = radius*(.985f+.04f*rough+.025f*MathF.Sin(5*a+variant));
            float opacity = alpha*(.10f+.76f*rough)*(.9f+.1f*MathF.Cos(a*7+t*9));
            for(int k=0;k<4;k++)
            {
                int p = i*4+k;
                float radial = r+thickness*(k-1.45f);
                float dx = cs*radial,dy = sn*radial*.5f;
                _impactRingXY[2*p]=x+dx;
                _impactRingXY[2*p+1]=y+dy;
                int tx=(int)MathF.Floor(wx+dx/(TileWidth*Zoom)+dy/(TileHeight*Zoom));
                int ty=(int)MathF.Floor(wy-dx/(TileWidth*Zoom)+dy/(TileHeight*Zoom));
                uint shade = k<2 ? 0x0036250bU : 0x00fff9dfU;
                int amount = k==1 ? 112 : k==2 ? 201 : 0;
                if (amount!=0 && _world.TerrainAt(tx,ty)!=TerrainType.Water) amount=0;
                _impactRingColors[p]=shade | ((uint)(amount*opacity)<<24);
            }
            for (int k=0;k<3;k++)
            {
                int p=i*4+k, q=(i+1)%segments*4+k;
                _impactRingIndices[count++]=p;
                _impactRingIndices[count++]=q;
                _impactRingIndices[count++]=p+1;
                _impactRingIndices[count++]=q;
                _impactRingIndices[count++]=q+1;
                _impactRingIndices[count++]=p+1;
            }
        }
        Renderer.DrawColoredMesh(_impactRingXY,_impactRingColors,_impactRingIndices,count);
    }
}
#endif
