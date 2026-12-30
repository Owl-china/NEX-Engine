#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 单位为格和秒。发射后只保留世界位置和初速度，镜头、航向、升沉不再参与。
    internal readonly record struct SprayDrop(Vector2 Origin, Vector2 Velocity, Vector2 Wind,
        float Height, float Rise, float Born, float Radius, float Alpha, Vector2 LandingNormal)
    {
        internal Vector2 At(float t) => Origin + (Velocity + Wind * (.85f * t)) * t;
        internal float Z(float t) => Height + t * (Rise - 3.8f * t);
    }

    internal static float BowPressure(float speed, float mass, float crest, float rise,
        float headwind, float outside)
    {
        // 平水切浪由航速主导。抬头越过波峰时减弱，向下拍入下一道浪时短暂增强。
        // 驱逐舰的常规航速约为每秒 0.92 格。低速靠岸仍要平滑收浪。
        float drive = 1 - MathF.Exp(-MathF.Max(0,speed-.08f) * 2.2f / (.81f + .19f * mass));
        float slam = Math.Clamp((crest - .035f) * 3.5f + .36f * rise, 0, 1);
        float approach = .80f + .14f * headwind + .22f * outside;
        float contact = Math.Clamp(1 + 2.9f * crest + .16f * rise, .24f, 1.08f);
        return Math.Clamp(drive * approach * contact + slam * (.75f + .22f * drive), 0, 1.25f);
    }

    private sealed class BowSpray
    {
        private struct Shoulder
        {
            public float Level, Rise, FoamTime, Drops;
            public bool Ready, LandingPending;
        }

        private Shoulder _port, _starboard;
        private float _entry, _rise, _shoulderLoad;
        private bool _tracking;
        private readonly List<SprayDrop> _drops = new();
        private int _serial;

        internal void Reset()
        {
            _port = _starboard = default;
            _tracking = false;
            _rise = _shoulderLoad = 0;
            _drops.Clear();
        }

        internal void Advance(Ra2Game game, Unit ship, Voyage track, Vector2 center, ShipMotion pose,
            Vector2 wind, OceanOptics style, float dt)
        {
            if (dt <= 0) return;
            if (dt > .25f) { Reset(); return; }
            float time = game._sea.Time;
            var field = game._sea.Wakes;
            int keep = 0;
            for (int k = 0; k < _drops.Count; k++)
            {
                var d = _drops[k];
                float t = time - d.Born;
                var p = d.At(t);
                if (t < 0 || t > .94f || !Wet(game,p)) continue;
                if (7.6f*t > d.Rise && d.Z(t) <= Surface(game,p))
                {
                    // 每簇只让较大的落水点留下二次波，避免按画质叠加水量。
                    if (d.LandingNormal != default)
                        field.Reentry(p, d.LandingNormal, d.Alpha * style.BowBreak, time);
                    continue;
                }
                if (keep != k) _drops[keep] = d;
                keep++;
            }
            _drops.RemoveRange(keep,_drops.Count-keep);

            var forward = new Vector2(pose.Cos,pose.Sin);
            var right = new Vector2(-pose.Sin,pose.Cos);
            center += forward * pose.Surge + right * pose.Sway;
            float headwind = -Vector2.Dot(forward,wind);
            float drive = track.Drive;
            float contactScale = track.Surface * track.Foam;
            var hull = track.Shape;
            int budget = GraphicsQuality.Active.WeatherCount(80);
            var front = new WakeField.BowFront(center,forward,hull);
            // 从艏尖前方读取正在撞来的浪，比较真实艏尖的高度与入水速度。
            var ahead = front.Stem + forward*.42f;
            if (!Wet(game,front.Stem) || !Wet(game,ahead))
            {
                _port = _starboard = default;
                _tracking = false;
                _rise = _shoulderLoad = 0;
                return;
            }
            float entry = Surface(game,ahead)-pose.Heave -
                VoxelSurface.Vertical*1.10f*hull.Length*MathF.Sin(pose.Pitch)*MathF.Cos(pose.Roll);
            float closing = _tracking ? Math.Clamp((entry-_entry)/dt,-2,2) : 0;
            _tracking=true;
            _entry=entry;
            _rise=float.Lerp(_rise,closing,1-MathF.Exp(-13*dt));
            float impact=BowPressure(drive,hull.Mass,entry,_rise,headwind,0)*contactScale*
                game._waterDepth.WaveFactor(ahead.X,ahead.Y);
            // 艏尖触浪后压力才传到艏肩。相同航速下，宽船的分流建立稍慢。
            float response = 1-MathF.Exp(-dt*(1.75f+drive)/front.Shoulder);
            _shoulderLoad = float.Lerp(_shoulderLoad,impact,response);
            float port=0, starboard=0;
            for (int s = -1; s <= 1; s += 2)
            {
                ref Shoulder side = ref (s < 0 ? ref _port : ref _starboard);
                float across = .47f * front.Shoulder;
                var contact = front.Point(s*across);
                float along = Vector2.Dot(contact-center,forward);
                if (!Wet(game,contact)) { side = default; continue; }
                float surface = Surface(game,contact);
                float rail = pose.Heave + VoxelSurface.Vertical *
                    (along * MathF.Sin(pose.Pitch) + s * across * MathF.Sin(pose.Roll));
                float level = surface - rail;
                float rate = side.Ready ? Math.Clamp((level - side.Level) / dt, -2, 2) : 0;
                side.Level = level;
                side.Ready = true;
                side.Rise = float.Lerp(side.Rise,rate,1-MathF.Exp(-12*dt));
                float energy = BowPressure(drive,hull.Mass,level,side.Rise,headwind,-s*track.Turn)
                    * contactScale * game._waterDepth.WaveFactor(contact.X,contact.Y);
                energy = float.Lerp(_shoulderLoad,energy,.56f);
                if (s<0) port=energy;
                else starboard=energy;
                if (energy <= .035f) { side.LandingPending = false; continue; }
                float interval = Math.Clamp(.27f / MathF.Max(drive,.35f), .115f, .26f);
                bool release = time >= side.FoamTime;
                if (release)
                {
                    side.FoamTime = time + interval;
                    side.LandingPending = true;
                    field.ReleaseBow(front,s,energy*style.BowBreak,time);
                }
            }
            field.BreakBow(front,impact*style.BowBreak,port*style.BowBreak,starboard*style.BowBreak);

            // 两侧压力均已写入同一片水面后，才从浪顶抛出水滴。
            if ((ship.IsSubmarine && track.Swimmer==null) || style.BowSpray <= 0) return;
            for (int s = -1; s <= 1; s += 2)
            {
                ref Shoulder side = ref (s < 0 ? ref _port : ref _starboard);
                float energy = s<0 ? port : starboard;
                if (energy < .16f) continue;
                var outward = right * s;
                side.Drops += dt * budget * .98f * energy * style.BowSpray;
                int emit = (int)side.Drops;
                side.Drops -= emit;
                for (int j = 0; j < emit && _drops.Count < budget; j++)
                {
                    uint seed = unchecked((uint)(++_serial * 1877 + ship.Id * 8121));
                    float a = Noise(ref seed), b = Noise(ref seed), c = Noise(ref seed);
                    float t = s*front.Shoulder*(.04f+.59f*a);
                    var normal = front.Normal(t);
                    var lip = front.Point(t);
                    var bow = field.At(lip.X,lip.Y).Bow;
                    var origin = lip + new Vector2(bow.X,bow.Y);
                    if (!Wet(game,origin)) continue;
                    var velocity = forward*(drive*.43f) + normal*(.28f+.4f*b)
                        + outward*((.29f+.82f*energy)*(.4f+.6f*b));
                    float rise = (.36f+1.18f*energy)*(.48f+.62f*c);
                    float radius = .52f + (1.12f-.74f*c)*energy;
                    float alpha = MathF.Min(1,energy*(.66f+.45f*b));
                    float launch = Surface(game,lip)+MathF.Max(0,bow.Z)*game._waterDepth.WaveFactor(lip.X,lip.Y);
                    _drops.Add(new(origin,velocity,wind,launch,rise,time-dt*j/emit,
                        radius,alpha,side.LandingPending ? normal : default));
                    side.LandingPending = false;
                }
            }
        }

        private static bool Wet(Ra2Game game, Vector2 p) =>
            game._waterDepth.WaveFactor(p.X,p.Y)>0 &&
            game._waterDepth.Ice?.Blocked((int)p.X,(int)p.Y)!=true;

        private static float Surface(Ra2Game game, Vector2 p) =>
            game._sea.HeightAt(p.X,p.Y,game._waterDepth) * SeaWaves.HeightScale *
            game._waterDepth.WaveFactor(p.X,p.Y);

        private static float Noise(ref uint x)
        {
            x = unchecked(x * 1664525u + 1013904223u);
            return (x >> 8) * (1f / 16777216);
        }

        internal void Draw(Ra2Game game) => DrawDrops(game,_drops);

        internal static void DrawDrops(Ra2Game game, List<SprayDrop> drops)
        {
            if (drops.Count == 0) return;
            float zoom = game.Zoom, size = TileHeight * zoom;
            var r = game.Renderer;
            r.BeginCircleBatch();
            foreach (var d in drops)
            {
                float t = game._sea.Time - d.Born;
                var p = d.At(t);
                var (x,y) = game.TileToScreen(p.X,p.Y);
                float px = x+size, py = y-game.GroundLift(p.X,p.Y)-size*d.Z(t);
                float age = Math.Clamp(t*3.8f/d.Rise,0,1);
                float alpha = d.Alpha * (1-.65f*age*age);
                float radius = zoom * d.Radius * (1-.34f*age);
                var v = d.Velocity + d.Wind * (1.7f*t);
                float dx = (v.X-v.Y) * size, dy = ((v.X+v.Y)*.5f-d.Rise+7.6f*t)*size;
                // 水幕在起跳处成片，向外逐渐分裂为沿速度方向拉开的细滴。
                if (age < .62f)
                    r.FillGlow(px,py,3.6f*radius,2.6f*radius,.74f,.90f,.96f,alpha*(.68f-age),8);
                r.AddLine(px,py,px-dx*.032f,py-dy*.032f,MathF.Max(.65f,radius),
                    .88f,.96f,1f,alpha);
            }
            r.EndCircleBatch();
        }
    }
}
#endif
