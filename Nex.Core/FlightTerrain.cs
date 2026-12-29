#if NEX_BETA
using System;

namespace Nex.Core;

/// <summary>Heights in aircraft altitude units, relative to the local map surface.</summary>
public interface IFlightTerrain
{
    (float Surface, float Minimum) Sample(float x, float y);
    bool CanLand(float x, float y);
}

public sealed partial class GameWorld
{
    private IFlightTerrain? _flightTerrain;
    public IFlightTerrain? FlightTerrain => _flightTerrain;

    public void SetFlightTerrain(IFlightTerrain terrain)
    {
        _flightTerrain = terrain;
        foreach (var unit in Units)
            if (unit.IsAircraft) unit.FlightTerrain = terrain;
    }
}

public sealed partial class Unit
{
    internal IFlightTerrain? FlightTerrain;
    private float _previousAltitude, _previousTerrainBelow;
    public float TerrainBelow { get; private set; }

    private bool InterpolateFlight => FlightTerrain != null && _sampled && !IsDead &&
        !IsDockedOnCarrier && Altitude > 0;
    public float RenderAltitude(float fraction) => InterpolateFlight
        ? float.Lerp(_previousAltitude, Altitude, fraction) : Altitude;
    public float RenderSurface(float fraction) => InterpolateFlight
        ? float.Lerp(_previousTerrainBelow, TerrainBelow, fraction) : TerrainBelow;

    // Run after horizontal movement. Preserve the normal takeoff, approach and crash controllers.
    private float FollowTerrain(float before, float dt)
    {
        TerrainBelow = 0;
        if (FlightTerrain == null || IsDead || IsCrashing || IsLoaded || IsDockedOnCarrier ||
            (!IsLanding && _altitudeTarget <= 0) || dt <= 0)
            return 0;

        var (surface, minimum) = FlightTerrain.Sample(X, Y);
        TerrainBelow = surface;
        float travel = Speed * dt;
        if (IsLanding)
        {
            // Taper the protection into the final approach, including vertical landing on flat ground.
            float dx = X - _landingX, dy = Y - _landingY;
            if (dx * dx + dy * dy <= LandingCompleteRadius * LandingCompleteRadius) return 0;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            minimum = MathF.Max(surface + MathF.Min(surface, 1.5f), MathF.Min(minimum, distance));
        }
        else
        {
            // Round off the transition between level cruise and the terrain-following profile.
            float delta = minimum - _flightAltitude;
            if (delta < -1f && before <= _flightAltitude) return 0;
            if (before < _flightAltitude && delta <= 0) return 0;
            if (delta < 1f)
            {
                float blend = MathF.Max(0, delta + 1f);
                minimum = _flightAltitude + .25f * blend * blend;
            }
            if (before < _flightAltitude)
                minimum = MathF.Min(minimum, before + MathF.Max(travel, AircraftClimbRate * dt));
        }
        // Allow the aircraft to follow the descending slope all the way into the rounded level-off.
        if (before > _flightAltitude && !IsLanding)
            Altitude = MathF.Max(_flightAltitude, before - MathF.Max(travel * .8f, HelicopterClimbRate * dt));
        Altitude = MathF.Max(Altitude, minimum);
        if (MathF.Max(before, Altitude) <= _flightAltitude) return 0;
        return Math.Clamp((Altitude - before) / MathF.Max(.001f, travel), -.75f, .85f) * _flight.PitchLimit;
    }
}
#endif
