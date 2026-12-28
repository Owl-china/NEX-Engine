#if NEX_BETA
using System;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

internal sealed partial class WeatherOverlay
{
    public float HailImpact { get; private set; }

    private struct IceChip
    {
        public float X, Y, VX, VY, Rise, Age, Life;
    }

    private readonly IceChip[] _iceChips = new IceChip[112];
    private int _iceCount;

    // 以首次接触点为准，按剩余帧时间积分。触地后不再绕屏。
    private void AdvanceHail(ref Hail ice, float dt, int width, int height)
    {
        if (ice.Bounce == 0)
        {
            ice.VX += (_dirX * ice.VY * .22f - ice.VX) * (1 - MathF.Exp(-6 * dt));
            float travel = MathF.Min(dt, MathF.Max(0, (ice.Floor - ice.Y) / ice.VY));
            ice.X += ice.VX * travel;
            ice.Y += ice.VY * travel;
            if (ice.X < -20) ice.X += width + 40;
            if (ice.X > width + 20) ice.X -= width + 40;
            if (travel >= dt && ice.Y < ice.Floor) return;
            dt -= travel;
            ice.Y = ice.Floor;
            if (!FieldTerrain(ice.X, ice.Y, out var terrain))
            {
                RespawnHail(ref ice, width, height, false);
                return;
            }
            if (terrain == TerrainType.Water)
            {
                SpawnRipple(ice.X, ice.Y, 1, fine: ice.Size < 2.5f);
                RespawnHail(ref ice, width, height, false);
                return;
            }

            bool hard = terrain == TerrainType.Rock;
            float speed = ice.VY;
            float hardness = (hard ? 1f : .62f) * (1 - .8f * _cover) * (1 - .22f * _wet);
            float ix = ice.X, iy = ice.Y;
            if (Project(ref ix, ref iy)) HailImpact = MathF.Max(HailImpact, hardness * MathF.Min(1, speed / 1200f) * ice.Size / 3.45f);
            ice.Restitution = .25f + .28f * hardness;
            float rebound = speed * hardness * (.065f + .135f * _random.NextSingle());
            if (ice.Size > 2.65f && speed > 1060 && _random.NextSingle() < hardness)
            {
                ChipIce(ice.X, ice.Y, hard ? 5 : 3);
                rebound *= .55f;
                ice.Size *= .7f;
            }
            ice.VX = (ice.VX * .18f + (_random.NextSingle() - .5f) * 112) * hardness;
            ice.VY = -MathF.Min(215, rebound);
            ice.Bounce = 1;
        }

        if (ice.Rest > 0)
        {
            ice.Rest -= dt;
            if (ice.Rest <= 0) RespawnHail(ref ice, width, height, false);
            return;
        }

        float gravity = 1550;
        // 求与地面相交的正根，低帧率下也保留小幅回弹。
        while (dt > 0)
        {
            float hit = (MathF.Sqrt(ice.VY * ice.VY + 2 * gravity * MathF.Max(0, ice.Floor - ice.Y)) - ice.VY) / gravity;
            float time = MathF.Min(hit, dt);
            ice.X += ice.VX * time;
            ice.Y += time * (ice.VY + .5f * gravity * time);
            ice.VY += gravity * time;
            if (hit > dt) break;
            dt -= time;
            ice.Y = ice.Floor;
            if (FieldTerrain(ice.X, ice.Y, out var ground) && ground == TerrainType.Water)
            {
                SpawnRipple(ice.X, ice.Y, 0, true);
                RespawnHail(ref ice, width, height, false);
                return;
            }
            ice.VX *= .57f;
            ice.VY *= -ice.Restitution;
            if (ice.Bounce >= 3 || -ice.VY < 37)
            {
                ice.Rest = .18f + _random.NextSingle() * .32f;
                ice.VX = ice.VY = 0;
                break;
            }
            ice.Bounce++;
        }
    }

    private void ChipIce(float x, float y, int count)
    {
        for (int i = 0; i < count && _iceCount < _iceChips.Length; ++i)
        {
            float angle = _random.NextSingle() * MathF.Tau;
            float speed = 32 + 65 * _random.NextSingle();
            _iceChips[_iceCount++] = new IceChip {
                X = _fieldLeft + x*_fieldUnit, Y = _fieldTop + y*_fieldUnit,
                VX = MathF.Cos(angle) * speed, VY = MathF.Sin(angle) * speed * GroundSquash,
                Rise = 2 + 5 * _random.NextSingle(), Life = .12f + .12f * _random.NextSingle()
            };
        }
    }

    private void AgeIceChips(float dt, WeatherType type)
    {
        HailImpact = 0;
        if (type != WeatherType.Hail) _iceCount = 0;
        for (int i = _iceCount - 1; i >= 0; --i)
            if ((_iceChips[i].Age += dt) >= _iceChips[i].Life)
                _iceChips[i] = _iceChips[--_iceCount];
    }

    private void DrawIceChips(SpriteRenderer r, float intensity)
    {
        for (int i = 0; i < _iceCount; ++i)
        {
            ref var c = ref _iceChips[i];
            float t = c.Age / c.Life;
            float x = _originX + _zoom * (c.X + c.VX * c.Age);
            float y = _originY + _zoom * (c.Y + c.VY * c.Age - 4 * c.Rise * t * (1 - t));
            r.AddLine(x, y, x + _zoom * c.VX * .02f, y - _zoom, 1.1f * _zoom,
                .85f, .94f, 1, intensity * (1 - t * t) * .86f);
        }
    }

    // 偶尔有一小股干尘被热对流卷起，根部始终贴在同一处地面。
    private void DrawThermalDust(SpriteRenderer r, in HeatPatch spot, float alpha)
    {
        float life = spot.Life / spot.MaxLife;
        float phase = spot.Phase + _time * 3.2f;
        float size = MathF.Min(spot.RadiusX * .16f, 23 * _zoom);
        float x = spot.X, y = spot.Y;
        alpha *= MathF.Sin(life * MathF.PI) * Daylight;
        if (alpha < .04f) return;
        r.FillGlow(x,y,size*1.7f,size*.46f,.94f,.71f,.38f,.21f*alpha);
        r.BeginLineBatch();
        for (int k = 0; k < 64; ++k)
        {
            float t = Frac(_time * (.41f + .03f * (k%5)) + k * .618034f);
            float angle = phase + k * 2.4f + t * 6;
            float radius = size * (.19f + .78f*t) * (.7f + .3f * MathF.Sin(k));
            float sx = x + radius*MathF.Cos(angle) + size*t*(_dirX + .35f*MathF.Sin(phase*.7f+t*5));
            float sy = y + radius*.44f*MathF.Sin(angle) - t*size*3.6f;
            float a = MathF.Sin(t*MathF.PI) * alpha * (.55f + .2f*MathF.Sin(angle));
            r.AddLine(sx,sy,sx - radius*.17f*MathF.Sin(angle),sy-_zoom,1.24f*_zoom,1,.78f,.43f,a);
        }
        r.EndLineBatch();
    }

    // 反光带随太阳位置偏移，闪点固定在水面坐标上。
    private void DrawSunGlints(SpriteRenderer r, int width, int height, float strength)
    {
        if (WaterProbe == null || Daylight < .08f) return;
        float spacing = 44 * _zoom;
        float phase = .32f + .06f * MathF.Sin(_time * .13f);
        r.BeginLineBatch();
        for (int row = (int)MathF.Floor(-_originY / spacing); row * spacing + _originY < height; row++)
        for (int col = (int)MathF.Floor(-_originX / spacing); col * spacing + _originX < width; col++)
        {
            float seed = col * 73.17f + row * 91.51f;
            float gleam = MathF.Sin(seed + _time * (3.7f + MathF.Sin(seed * .65f)));
            if (gleam < .65f) continue;
            float x = _originX + (col + .5f + .45f * MathF.Sin(seed * 3)) * spacing;
            float y = _originY + (row + .5f + .45f * MathF.Cos(seed * 2)) * spacing;
            float dx = Frac((x-_originX)/(_zoom*1700) - phase - (y-_originY)/(_zoom*3800) + .5f) - .5f;
            float light = (1 - 10 * dx * dx) * (gleam - .65f) * 2.8f * strength * Daylight;
            if (light < .05f || !WaterProbe(x,y)) continue;
            float size = (1.2f + 5 * light) * _zoom;
            r.AddLine(x-size,y,x+size,y,1.35f*_zoom,1,.92f,.68f,light*.81f);
            r.AddLine(x,y-size*.4f,x,y+size*.4f,_zoom,1,1,.9f,light*.58f);
        }
        r.EndLineBatch();
    }
}
#endif
