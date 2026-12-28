#if NEX_BETA
using System;

namespace Nex.Core;

// The renderer listens to committed events. No extra Effect ids, clocks, or simulation RNG.
public enum PowerBeat { Discharge, Transfer, Curtain, Protected, Blocked, Detonation }
public readonly record struct PowerSignal(PowerBeat Beat, float Time, float X, float Y, int Owner,
    IDamageable? Subject = null, float Radius = 0, float Seconds = 0, float ToX = 0, float ToY = 0);

public sealed partial class GameWorld
{
    public event Action<PowerSignal>? PowerPresented;

    private void PowerDischarged(Structure source) =>
        PowerPresented?.Invoke(new(PowerBeat.Discharge, MatchSeconds, source.CenterX, source.CenterY, source.Owner, source));

    private void CurtainPulse(Structure source, float x, float y, float radius)
    {
        _effects.Add(new Effect(EffectKind.ChronoIn, x, y, radius, 1f) { PowerLayer = true });
        PowerPresented?.Invoke(new(PowerBeat.Curtain, MatchSeconds, x, y, source.Owner, source, radius));
        PowerDischarged(source);
    }

    // Both the two-click order and the selection-based order commit exactly the same pair.
    // A miner returning home never goes through this method.
    private void TransferUnit(Structure source, Unit unit, float x, float y)
    {
        float fromX = unit.X, fromY = unit.Y;
        _effects.Add(new Effect(EffectKind.ChronoOut, fromX, fromY, 1f, ChronoEffectSeconds) { PowerLayer = true });
        unit.TeleportTo(x, y);
        _effects.Add(new Effect(EffectKind.ChronoIn, unit.X, unit.Y, 1f, ChronoEffectSeconds) { PowerLayer = true });
        PowerPresented?.Invoke(new(PowerBeat.Transfer, MatchSeconds, fromX, fromY, source.Owner, source,
            SuperWeaponRadiusFor(source.Type), ChronoEffectSeconds, unit.X, unit.Y));
    }

    private void NuclearFlash(int owner, float x, float y, float radius) =>
        PowerPresented?.Invoke(new(PowerBeat.Detonation, MatchSeconds, x, y, owner, Radius: radius));
}
#endif
