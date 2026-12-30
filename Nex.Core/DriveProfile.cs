#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

// Profiles are keyed by runtime type. A variant copying its parent unit's section
// never opts in implicitly. Only a Studio trial can rebind a live aircraft.
internal sealed class DriveProfile
{
    internal readonly float Acceleration, Braking;
    internal readonly bool Pivot, Float;
    internal readonly float TrackTolerance, KeepSpeedAngle;
    internal readonly float StartPitch, BrakePitch, CruisePitch, Suspension;
    internal readonly float SlideDistance, SlideFactor, SlideBank, RollIn, Drift;
    internal readonly float BobHeight, BobPeriod, DriftDip, DriftPitch, DriftResponse;
    internal readonly FlightTuning? Flight;

    internal static DriveProfile? Read(Dictionary<string, Dictionary<string, string>> sections,
        string type, bool aircraft)
    {
        if (!sections.TryGetValue("NexDrive", out var master) ||
            !UnitRules.TryParseFlag(master, "Enabled", out var enabled) || !enabled) return null;
        // A local section always wins, even an explicit opt-out. One level only.
        if (!sections.TryGetValue("Drive." + type, out var settings) &&
            (aircraft || !sections.TryGetValue("DriveBindings", out var links) ||
             !links.TryGetValue(type, out var source) ||
             !sections.TryGetValue("Drive." + source, out settings))) return null;
        if (!UnitRules.TryParseFlag(settings, "Enabled", out var use) || !use) return null;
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
        float Drive(string key) => FlightDriveTuning.Read(settings, key);
        Acceleration = Drive("AccelerationSeconds");
        Braking = Drive("BrakeSeconds");
        Pivot = !aircraft && Flag("StopToTurn");
        KeepSpeedAngle = Pivot ? keep : 0;
        TrackTolerance = Number("TrackTolerance", 0, 30) * (MathF.PI / 180);
        StartPitch = Pitch("StartPitch");
        BrakePitch = Pitch("BrakePitch");
        CruisePitch = Pitch("CruisePitch");
        Suspension = Number("SuspensionSeconds", .1f, 2, .32f);
        if (!aircraft)
        {
            Drift = Drive("DriftSeconds");
            DriftDip = Number("DriftDip", 0, Unit.HoverHeight);
            DriftPitch = Pitch("DriftPitch");
            DriftResponse = Number("DriftResponseSeconds", 0, 2, .1f);
            return;
        }

        Flight = new FlightTuning(settings);
        Float = Flag("HoldPosition");
        SlideDistance = Drive("SlideDistance");
        SlideFactor = Drive("SlideSpeed");
        SlideBank = Drive("SlideBank") * (MathF.PI / 180);
        RollIn = Drive("TurnRampSeconds");
        Drift = Drive("DriftSeconds");
        BobHeight = Drive("BobHeight");
        BobPeriod = Drive("BobPeriod");
    }
}
#endif
