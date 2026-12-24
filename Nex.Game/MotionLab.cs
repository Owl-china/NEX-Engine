#if NEX_BETA
using Nex.Core;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private Unit? _demoShip, _demoPlane, _demoTank, _demoCarrier;
    private float _demoTime;
    private GameWorld? _demoWorld;

    private void SetupMotionLab()
    {
        if (_launchMode is not ("motionlab" or "fleetlab" or "wakelab")) return;
        _demoWorld = _world;
        _demoTime = 0;
        foreach (var unit in _world.Units)
        {
            if (_launchMode == "wakelab")
            {
                if (GameWorld.IsCarrier(unit))
                {
                    _demoCarrier = unit;
                    unit.SetPosition(44.5f, 24f);
                    unit.SetBodyAngle(0);
                    unit.MoveAlong(new (float, float)[] { (53, 24), (56, 25), (59, 26) });
                }
                else if (unit.Type == ProductCatalog.DestroyerType)
                {
                    unit.SetPosition(50.5f, 26.3f);
                    unit.SetBodyAngle(-.35f);
                }
                else if (unit.Type == ProductCatalog.AegisType)
                    unit.SetPosition(54, 21.5f);
                continue;
            }
            if (_launchMode == "fleetlab")
            {
                if (unit.Type == ProductCatalog.DestroyerType)
                {
                    unit.SetPosition(44.5f, 22.5f);
                    unit.MoveAlong(new (float, float)[] { (51, 22.5f), (55, 21), (60, 21) });
                }
                if (unit.Type == ProductCatalog.AegisType)
                {
                    _demoShip = unit;
                    unit.SetPosition(51.5f, 27.5f);
                }
                if (GameWorld.IsCarrier(unit))
                {
                    _demoCarrier = unit;
                    unit.SetPosition(54.5f, 25.5f);
                    unit.MoveTo(59, 25.5f);
                }
                if (unit.Type == ProductCatalog.CarrierIntruderType) _demoPlane = unit;
            }
            else if (unit.X > 41 && unit.Y < 17 && !unit.IsDockedOnCarrier)
            {
                switch (unit.Type)
                {
                    case "gtnk":
                        _demoTank = unit;
                        unit.SetPosition(46, 10);
                        unit.MoveAlong(new (float, float)[] { (50, 10), (51, 13), (54, 13) });
                        break;
                    case "prism": unit.SetPosition(50, 14); unit.SetBodyAngle(-.8f); break;
                    case "fv": unit.SetPosition(52, 9); unit.SetBodyAngle(2.4f); break;
                    case "bfort": unit.SetPosition(48, 12); unit.SetBodyAngle(.55f); break;
                    case "shad": unit.SetPosition(49, 7); unit.TakeOff(); break;
                    case "orca":
                        _demoPlane = unit;
                        unit.SetPosition(47, 14);
                        unit.TakeOff();
                        unit.MoveTo(52, 11);
                        break;
                }
            }
        }
    }

    private void AdvanceMotionLab(float delta)
    {
        if (_world != _demoWorld || !_weatherLab) return;
        float last = _demoTime;
        _demoTime += delta;
        bool At(float time) => last < time && _demoTime >= time;
        if (_launchMode == "motionlab")
        {
            if (At(1.6f) && _demoTank is { } tank) tank.ApplyBlast(tank.Weight * Unit.FlipImpulse * .64f, 47, 9);
            if (At(2f)) _demoPlane?.MoveTo(49, 14);
            if (At(3.8f)) _demoPlane?.MoveTo(53, 9);
            if (At(5f)) _demoTank?.MoveTo(48, 10);
        }
        if (_launchMode != "fleetlab") return;
        if (At(1.5f) && _demoPlane is { IsDockedOnCarrier: true } jet)
        {
            jet.TakeOff();
            jet.MoveTo(46, 26);
        }
        if (At(3f) && _demoShip is { IsDead: false } hit)
        {
            hit.ApplyBlast(hit.Weight * Unit.FlipImpulse * .48f, hit.X - 1, hit.Y + 2);
            hit.TakeDamage(.68f * hit.MaxHp);
        }
        if (At(5.2f) && _demoShip is { IsDead: false } ship)
            ship.TakeDamage(2 * ship.MaxHp);
        if (At(7f) && _demoCarrier is { IsDead: false } carrier && _demoPlane is { IsDead: false } plane)
            _world.OrderAircraftReturn(new[] { plane }, carrier);
    }
}
#endif
