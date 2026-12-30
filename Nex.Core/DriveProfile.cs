#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

// Profiles are keyed by runtime type. A variant copying its parent unit's section
// never opts in implicitly. A live unit keeps the snapshot it was spawned with.
internal sealed class DriveProfile
{
    internal readonly float Acceleration, Braking;
    internal readonly bool Pivot, Float;
    internal readonly float TrackTolerance, KeepSpeedAngle;
    internal readonly float StartPitch, BrakePitch, CruisePitch, Suspension;
    internal readonly float SlideDistance, SlideFactor, SlideBank, RollIn, Drift;
    internal readonly float BobHeight, BobPeriod;
    internal readonly FlightTuning? Flight;

    internal static DriveProfile? Read(Dictionary<string, Dictionary<string, string>> sections,
        string type, bool aircraft)
    {
        if (!sections.TryGetValue("NexDrive", out var master) ||
            !UnitRules.TryParseFlag(master, "Enabled", out var enabled) || !enabled ||
            !sections.TryGetValue("Drive." + type, out var settings) ||
            !UnitRules.TryParseFlag(settings, "Enabled", out var use) || !use) return null;
        float keep = UnitRules.TryFloat(master, "GroundKeepSpeedDegrees", out var degrees) &&
            degrees is > 0 and <= 180 ? degrees * (MathF.PI / 180) : 0;
        return new DriveProfile(settings, aircraft, keep);
    }

    // Compare the whole change of heading, including turns across the ±π seam.
    // Allow for rounding when a configured boundary is rebuilt from float coordinates.
    internal bool KeepsSpeed(float turn) => KeepSpeedAngle > 0 && turn <= KeepSpeedAngle + 1e-5f;

    private DriveProfile(Dictionary<string, string> settings, bool aircraft, float keep)
    {
        bool Flag(string key) => UnitRules.TryParseFlag(settings, key, out var value) && value;
        float Number(string key, float min, float max, float fallback = 0) =>
            UnitRules.TryFloat(settings, key, out float value) && value >= min && value <= max ? value : fallback;
        float Pitch(string key) => Number(key, -15, 15) * (MathF.PI / 180);
        Acceleration = Number("AccelerationSeconds", 0, 30);
        Braking = Number("BrakeSeconds", 0, 30);
        Pivot = !aircraft && Flag("StopToTurn");
        KeepSpeedAngle = Pivot ? keep : 0;
        TrackTolerance = Number("TrackTolerance", 0, 30) * (MathF.PI / 180);
        StartPitch = Pitch("StartPitch");
        BrakePitch = Pitch("BrakePitch");
        CruisePitch = Pitch("CruisePitch");
        Suspension = Number("SuspensionSeconds", .1f, 2, .32f);
        if (!aircraft) return;

        Flight = new FlightTuning(settings);
        Float = Flag("HoldPosition");
        SlideDistance = Number("SlideDistance", 0, 12);
        SlideFactor = Number("SlideSpeed", .05f, 1, .5f);
        SlideBank = Number("SlideBank", 0, 45) * (MathF.PI / 180);
        RollIn = Number("TurnRampSeconds", 0, 5);
        Drift = Number("DriftSeconds", 0, 5);
        BobHeight = Number("BobHeight", 0, .5f);
        BobPeriod = Number("BobPeriod", .5f, 30, 5);
    }
}
#endif
