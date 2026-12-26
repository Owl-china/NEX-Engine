#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Rendering;

namespace Nex.App;

// 在每层规则中只覆盖明确给出的值，进入下一局重新加载。
internal sealed record BuildingPickRules(bool FootprintFallback = true, int AlphaThreshold = 32)
{
    internal static BuildingPickRules Active { get; set; } = new();

    internal BuildingPickRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("BuildingPicking", out var s)) return this;
        bool footprint = s.GetValueOrDefault("FootprintFallback")?.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => FootprintFallback
        };
        return new(footprint, int.TryParse(s.GetValueOrDefault("AlphaThreshold"), out var alpha)
            ? Math.Clamp(alpha, 0, 254) : AlphaThreshold);
    }
}

// 每个逻辑像素只保留一个位。任一个子像素越过阈值即算命中，透明像素永不命中。
internal sealed class BuildingPickMask
{
    private readonly int _width, _height;
    private readonly uint[] _bits;

    internal BuildingPickMask(int width, int height, byte[] rgba, int scale, int threshold)
    {
        if (scale is not (1 or 2) || width < 1 || height < 1 || width % scale != 0 || height % scale != 0 ||
            (long)width * height * 4 != rgba.Length) throw new InvalidDataException("建筑轮廓图集尺寸无效");
        _width = width / scale;
        _height = height / scale;
        _bits = new uint[(_width * _height + 31) / 32];
        for (int y=0; y<_height; y++)
        for (int x=0; x<_width; x++)
        {
            int p = (y * scale * width + x * scale) * 4 + 3;
            if (rgba[p] <= threshold && (scale == 1 || (rgba[p+4] <= threshold &&
                rgba[p+width*4] <= threshold && rgba[p+width*4+4] <= threshold))) continue;
            int i = y * _width + x;
            _bits[i >> 5] |= 1u << (i & 31);
        }
    }

    internal bool Hit(int x, int y)
    {
        if ((uint)x >= _width || (uint)y >= _height) return false;
        int i = y * _width + x;
        return (_bits[i >> 5] & (1u << (i & 31))) != 0;
    }

    internal bool Frame(int x, int y, int width, int height, int columns, int frame)
        => (uint)x < width && (uint)y < height &&
           Hit(x + frame % columns * width, y + frame / columns * height);
}

public sealed partial class Ra2Game
{
    // 两种素材共用同一选区。SHP 与增强版只合并实际帧，不能用所有帧的外接矩形。
    private bool HitStructureArt(BuildingArt art, int x, int y, Structure s, float mx, float my)
    {
        if (!s.IsUnderConstruction && HitSiteMount(s, mx, my)) return true;
        int damage = DamageState(s);
        if ((uint)x < art.CanvasWidth && (uint)y < art.CanvasHeight &&
            HitOriginalLayers(art, x, y, s, damage)) return true;
        if (!s.IsUnderConstruction && damage != 0 && !UsesAlliedAttachment(s.Type)) return false;
        if (V1Id(s.Type) is not {} id || !_v1Layout.TryGetValue(id, out var m)) return false;
        int u = x - m.Left(art), v = y - m.Top(art);
        // 允许吊臂和旋转炮管超出主体裁切框。
        if ((uint)(x + m.W) >= art.CanvasWidth + 2 * m.W ||
            (uint)(y + m.H) >= art.CanvasHeight + 2 * m.H) return false;
        return PickArt(id, V1Climate(s.X,s.Y)).Hit(this, s, m, u, v);
    }

    private bool HitOriginalLayers(BuildingArt art, int x, int y, Structure s, int damage)
    {
        if (s.IsUnderConstruction)
        {
            float progress = Math.Clamp(s.BuildProgress,0f,1f);
            if (art.BuildupFrames is { Count: >0 } build)
                return HitShpFrame(build[BuildupIndex(progress*s.BuildSeconds+s.BuildupSkipSeconds,build.Count)],x,y);
            if (y+.5f < art.CanvasHeight - ConstructionReveal(art.CanvasHeight, art.TopInset, progress)) return false;
            damage = 0;
        }

        if (HitShpFrame(art.Frames[Math.Min(damage,art.Frames.Count-1)],x,y)) return true;
        if (art.BibFrames is { Count: >0 } bib &&
            HitShpFrame(bib[damage>=2 && bib.Count>1 ? 1 : 0],x,y)) return true;
        if (!s.IsUnderConstruction && art.UnderDoorAnimation is { Frames.Count: >0 } under &&
            HitShpFrame(under.Frames[0],x,y)) return true;
        for (int i=0; i<art.Animations.Count; ++i)
        {
            var a = art.Animations[i];
            if (a.Frames.Count==0) continue;
            var frame = !s.IsUnderConstruction && !a.BehindBody && i==art.DoorAnimationIndex
                ? a.Frames[DoorFrameIndex(s,a.Rate,a.Frames.Count)]
                : a.Frame(_elapsed,damage>0,s.Id);
            if (HitShpFrame(frame,x,y)) return true;
        }
        if (s.IsUnderConstruction) return false;
        if (art.SpecialAnimation is { Frames.Count: >0 } unload && _world.IsUnloadingAt(s) &&
            HitShpFrame(unload.Frame(_elapsed,false,s.Id),x,y)) return true;
        return _eventParts.TryGetValue(s.Type,out var parts) && SitePose(s,parts) is {} pose &&
            HitShpFrame(parts[pose.Part].Frames[pose.Frame],x,y);
    }

    private readonly Dictionary<(string,string),V1PickArt> _pickArt = new();

    private V1PickArt PickArt(string id, string climate)
    {
        if (!_pickArt.TryGetValue((id,climate),out var masks))
        {
            _v1IdleLayout.TryGetValue(climate+"/"+id,out var idle);
            masks = new V1PickArt(Path.Combine(V1Root,climate,id),idle);
            _pickArt.Add((id,climate),masks);
        }
        return masks;
    }

    // 复用上传前的 RGBA。手动关闭增强渲染时也可单独读取轮廓，不创建纹理或回读显存。
    private sealed class V1PickArt(string path, IdleLayout? idle)
    {
        private readonly Dictionary<string, BuildingPickMask?> _layers = new();
        private string? _motion;

        public void Remember(string suffix, DecodedImage image, int scale)
        {
            if (!_layers.ContainsKey(suffix))
                _layers[suffix] = new BuildingPickMask(image.Width,image.Height,image.Rgba,scale,
                    BuildingPickRules.Active.AlphaThreshold);
        }

        private BuildingPickMask? Layer(string suffix, int w, int h, int scale=2)
        {
            if (_layers.TryGetValue(suffix,out var mask)) return mask;
            try { Remember(suffix, ReadV1Image(path+suffix,w*scale,h*scale,false),scale); }
            catch (Exception ex) when (V1AssetError(ex)) { _layers[suffix] = null; }
            return _layers[suffix];
        }

        public bool Hit(Ra2Game game, Structure s, V1Layout m, int x, int y)
        {
            if (s.IsUnderConstruction)
            {
                var (_,duration,k) = V1BuildPose(s,m);
                if (duration<=0) return false;
                if (k != m.Count-1 && s.Type != BuildingCatalog.ConcreteWall)
                {
                    if (m.Columns<=0) return false;
                    _motion ??= File.Exists(path+".body2x.atlas.png") ? ".body2x.atlas.png" : ".body.atlas.png";
                    int rows = (m.Count+m.Columns-1)/m.Columns;
                    var build = Layer(_motion,m.Bw*m.Columns,m.Bh*rows,_motion==".body2x.atlas.png"?2:1);
                    return build?.Frame(x+m.PadX,y+m.PadY,m.Bw,m.Bh,m.Columns,k) == true;
                }
            }
            else
            {
                if (V1AimPose(s) is int pose)
                {
                    int pad=V1AimPadding(s.Type), w=m.W+2*pad, h=m.H+2*pad;
                    if (Layer(".aim.png",w*8,h*4) is {} aim)
                        return aim.Frame(x+pad,y+pad,w,h,8,pose);
                }
                if (idle is { MapOnly:false, Count:>1, Columns:>0, StepMs:>0 } &&
                    Layer(".idle.png",idle.Fw/2*idle.Columns,idle.Fh/2*((idle.Count-1)/idle.Columns+1)) is {} loop)
                    return loop.Frame(x-idle.Left/2,y-idle.Top/2,idle.Fw/2,idle.Fh/2,idle.Columns,
                        V1IdleFrame(idle,game.V1IdleSeconds(s)));
            }
            return Layer(".png",m.W,m.H)?.Hit(x,y) == true;
        }
    }
}
#endif
