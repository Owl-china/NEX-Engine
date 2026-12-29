#if NEX_BETA
using System;
using Nex.Core;
using Nex.App;

namespace Nex.Tests;

internal static class MountainFlightTests
{
    internal static void Run(TestRunner t, int n)
    {
        const float dt = 1f / 60;
        var world = new GameWorld(n,n);
        LabRanges.Block(world);
        var (cx,cy) = LabRanges.Center(20);
        var heli = world.Spawn(ProductCatalog.NightHawkType, Scenario.PlayerOwner, cx-24, cy+24, 4);
        var terrain = new RangeFlightTerrain(world);
        for (int site = 0; site < LabRanges.Count; site++)
        {
            var (x,y) = LabRanges.Center(site);
            terrain.Place(new(new MountainAsset(site),x,y,1,1,world.LevelAt(x,y)));
        }
        for (int site = 0; site < LabRanges.Count; site++)
        {
            var (x,y) = LabRanges.Center(site);
            var jet = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, x-36, y+36, 5);
            jet.SetBodyAngle(-MathF.PI/4);
            jet.TakeOff();
            jet.MoveTo(x+48,y-48);
            float top = 0, clearance = 100, jump = 0;
            bool up = false, down = false;
            for (int j = 0; j < 4000 && jet.X < x+24; j++)
            {
                float prev = jet.Altitude;
                jet.Update(dt);
                if (jet.X < x-18) continue;
                if (jet.Altitude > jet.FlightAltitude+.25f && jet.X < x-4 && jet.PitchAngle > .04f) up = true;
                if (jet.X > x && jet.PitchAngle < -.04f) down = true;
                top = MathF.Max(top,jet.Altitude);
                clearance = MathF.Min(clearance,jet.Altitude - jet.TerrainBelow);
                jump = MathF.Max(jump,MathF.Abs(jet.Altitude-prev));
            }
            t.Check(up && down && jet.X >= x+24 && top > jet.FlightAltitude+2 &&
                clearance > 1.5f && jump < jet.Speed*dt*1.1f &&
                MathF.Abs(jet.Altitude-jet.FlightAltitude)<.01f,
                $"越山 {site} 抬头{up} 俯冲{down} 峰值{top:F2} 净空{clearance:F2} 最大步长{jump:F3} 结束{jet.Altitude:F2}");
        }
        heli.TakeOff();
        heli.MoveTo(cx,cy);
        for (int j=0; j<2400; j++) heli.Update(dt);
        float held = heli.Altitude;
        for (int j=0; j<180; j++) heli.Update(dt);
        t.Check(held > heli.FlightAltitude + 4 && MathF.Abs(held-heli.Altitude)<.01f &&
            !heli.ToggleHelicopterLanding(), "雪地火山上空稳定悬停，禁止降落");
        heli.MoveTo(cx+25,cy-25);
        for (int j=0; j<2400; j++) heli.Update(dt);
        t.Check(MathF.Abs(heli.Altitude-heli.FlightAltitude)<.01f && heli.ToggleHelicopterLanding(),
            "离山后回到直升机巡航高度，可在平地降落");
        for (int j=0; j<900; j++) heli.Update(dt);
        t.Check(heli.IsManualLanded && heli.Altitude == 0, "直升机落地后不被抬起");
        var returning = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, cx-30, cy-30, 5);
        returning.SetBodyAngle(MathF.PI/4);
        returning.TakeOff();
        returning.MoveTo(cx+45,cy+45);
        float peak = 0;
        for (int j=0; j<2400 && returning.X < cx+12; j++)
        {
            returning.Update(dt);
            peak = MathF.Max(peak, returning.Altitude);
        }
        returning.BeginLanding(cx+17,cy+17,0);
        for (int j=0; j<900; j++) returning.Update(dt);
        t.Check(peak > 12 && !returning.IsLanding && returning.Altitude == 0 &&
            returning.ParkedPadIndex == 0, "纵向越过火山并在返航进近后正常停机");
        var jet2 = world.Spawn(ProductCatalog.IntruderType, Scenario.PlayerOwner, cx-30, cy+30, 5);
        jet2.SetBodyAngle(-MathF.PI/4);
        jet2.TakeOff();
        jet2.MoveTo(cx+40,cy-40);
        for (int j=0; j<2400 && jet2.X < cx; j++) jet2.Update(dt);
        jet2.TakeDamage(jet2.MaxHp);
        for (int j=0; j<900; j++) jet2.Update(dt);
        t.Check(jet2.IsDead && !jet2.IsCrashing && jet2.Altitude == 0, "坠机时越山控制退出");
    }
}
#endif
