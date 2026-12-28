using System;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private AnimSequence? _vehicleSmoke;

    private void LoadVehicleSmoke(Ra2AssetLibrary library, Palette palette)
    {
        var smoke = UnitRules.DamageSmoke;
        string file = smoke.Image.ToLowerInvariant();
        if (!file.EndsWith(".shp",StringComparison.Ordinal)) file += ".shp";
        _vehicleSmoke = smoke.Enabled ? AnimSequence.Load(library,palette,file,
            smoke.StateAIAdvance / UnitRules.LogicFramesPerSecond) : null;
    }

    // 只取本次跨线后的局部时间。镜头移动、跳帧或恢复显示时不补发、不重启。
    internal readonly record struct SmokePuff(float Age,float Drift,float Rise,float Alpha);

    internal static int VehicleSmokePuffs(Unit unit,Span<SmokePuff> output)
    {
        if (!unit.IsSmoking) return 0;
        var rules = UnitRules.DamageSmoke;
        float frame = unit.DamageSmokeAge * UnitRules.LogicFramesPerSecond;
        int last = (int)(frame / rules.SpawnFrames);
        float fade = rules.FadeSeconds <= 0 ? 1 : Math.Min(1,unit.DamageSmokeLeft /
            Math.Min(rules.FadeSeconds,unit.DamageSmokeAge + unit.DamageSmokeLeft));
        float opacity = (1 - rules.Translucency * .01f) * fade;
        int count = 0;
        for (int n=last; n>=0 && count<Math.Min(output.Length,rules.ParticleCap); n--)
        {
            float age = frame - n * rules.SpawnFrames;
            if (age >= rules.MaxEC) break;
            float t = rules.Deacc > 0 ? Math.Min(age,rules.Velocity/rules.Deacc) : age;
            float rise = t * (rules.Velocity - .5f * t * rules.Deacc) * (TileHeight/256f);
            float progress = age / rules.MaxEC;
            float drift = MathF.Sin(unit.Id * .37f + n * 2.4f + progress) * rise * .12f;
            output[count++] = new SmokePuff(age / UnitRules.LogicFramesPerSecond, drift, rise,
                opacity * (1 - progress * progress));
        }
        return count;
    }

    internal static (float X, float Y) VehicleSmokeOrigin(float left, float top, float right, float bottom) =>
        ((left + right) * .5f, top + (bottom - top) * UnitRules.DamageSmoke.OriginFromTop);

    private void DrawVehicleSmoke(Unit unit, float centerX, float originY)
    {
        Span<SmokePuff> puffs = stackalloc SmokePuff[UnitRules.DamageSmoke.ParticleCap];
        int count = VehicleSmokePuffs(unit,puffs);
        for (int i=count-1; i>=0; i--)
        {
            var puff = puffs[i];
            float x = centerX + puff.Drift * Zoom;
            float y = originY - puff.Rise * Zoom;
            if (_vehicleSmoke?.FrameAt(puff.Age) is {} frame)
            {
                float width = frame.Width * Zoom, height = frame.Height * Zoom;
                Renderer.Draw(frame,x-width*.5f,y-height*.5f,width,height,puff.Alpha);
            }
            else
            {
                // 所有画质共用基础烟团，缺图也保留同一触发、发射节奏和消散时间。
                float size = (6f + puff.Rise*.2f) * Zoom;
                Renderer.FillGlow(x,y,size,size*.86f,.13f,.12f,.11f,puff.Alpha);
                Renderer.FillGlow(x-size*.15f,y-size*.2f,size*.75f,size*.68f,.42f,.40f,.38f,puff.Alpha*.9f);
            }
        }
    }
}
