#if NEX_BETA
using System;
using Nex.Core;
namespace Nex.App;
public sealed partial class Ra2Game
{
    private readonly (Unit Vehicle,int X,int Y)[] _testBases = new (Unit,int,int)[3];
    private static readonly string[] TestNames = ["沙漠","常温","雪地"];
    private bool _baseButtonsReady;
    private bool McvDemo => _baseButtonsReady && _weatherLab && _map!=null && _earth==null && _playerFaction==Faction.Allied;
    private int _currentBase;
    private bool SetupTestBases()
    {
        // 先检查全部落点，未来地图变更时仍可进入原有观测站。
        Array.Clear(_testBases);
        var pads = new (int X,int Y)[3];
        for (int i=0;i<3;i++)
        {
            if (FindTestPad(i) is not {} pad) return false;
            pads[i]=pad;
        }
        for (int i=0;i<3;i++)
        {
            var (x,y)=pads[i];
            var car=_world.Spawn("amcv",PlayerOwner,x,y,2f);
            _world.Select(car);
            _world.AssignControlGroup(i+1);
            _testBases[i]=(car,x,y);
        }
        _world.Select(null);
        return true;
    }

    private (int X,int Y)? FindTestPad(int zone)
    {
        // 远离观测站，避开海湾和跨剧场单元。在平坦的 4×4 占地外围尽量多留出两圈。
        int u=zone switch {0=>-304,1=>60,_=>296},v=zone switch {0=>158,1=>112,_=>160};
        int cx=WeatherLabMap.Center+(u+v)/2,cy=WeatherLabMap.Center+(v-u)/2;
        for(int pad=4;pad>=2;pad--)
        for(int ring=0;ring<=57;ring++)
        for(int x=cx-ring;x<=cx+ring;x++)
        for(int y=cy-ring;y<=cy+ring;y++)
        {
            if (Math.Max(Math.Abs(x-cx),Math.Abs(y-cy))!=ring) continue;
            if (WeatherLabMap.Zone(x,y)!=zone || !_world.CanPlace(x-pad,y-pad,2*pad,2*pad)) continue;
            bool clear=true;
            for(int a=x-pad;a<x+pad && clear;a++)
            for(int b=y-pad;b<y+pad;b++)
                if (WeatherLabMap.Zone(a,b)!=zone || !_mapCells![b*_mapSize+a] ||
                    WeatherLabSlope.At(_labCorners!,a,b).Mask!=0 || _world.OreAt(a,b)>0)
                { clear=false; break; }
            if(!clear) continue;
            foreach(var vehicle in _world.Units)
                if(Math.Abs(vehicle.X-x)<pad+1 && Math.Abs(vehicle.Y-y)<pad+1) {clear=false;break;}
            if(clear) return (x,y);
        }
        return null;
    }

    private void FocusTestBase(int i)
    {
        _currentBase=i;
        var (car,x,y)=_testBases[i];
        Unit? active=null;
        foreach(var unit in _world.Units)
        {
            if (unit.IsDead || unit.Owner!=PlayerOwner || unit.Type!="amcv") continue;
            if (unit==car) { active=unit;break; }
            if (Math.Abs(unit.X-car.X)<2 && Math.Abs(unit.Y-car.Y)<2) active=unit;
        }
        if (active==null) { x=(int)car.X; y=(int)car.Y; }
        _world.Select(active);
        if (active!=null) { x=(int)active.X;y=(int)active.Y; }
        else
        {
            _world.SelectStructure(null);
            foreach(var building in _world.Structures)
                if (!building.IsDead && building.Owner==PlayerOwner && building.Type==BuildingCatalog.ConstructionYard &&
                    building.Contains(x,y)) { _world.SelectStructure(building);break; }
        }
        var point=TileToScreen(x,y);
        _cameraX+=point.X+TileWidth*Zoom*.5f-SidebarLeft*.62f;
        _cameraY+=point.Y-GroundLift(x,y)-Height*.54f;
        ClampCamera();
    }

    private bool OnBaseButton(int i)
    {
        float left=LabPanelLeft+14+(i+2)*(LabButtonWidth+LabButtonGap),top=LabPanelTop+44+3*LabRowStep;
        return Input.MouseX>=left && Input.MouseX<left+104 && Input.MouseY>=top && Input.MouseY<top+40;
    }

    private void DrawTestBases()
    {
        for(int i=0;i<3;i++)
        {
            float x=LabPanelLeft+14+(i+2)*(LabButtonWidth+LabButtonGap),y=LabPanelTop+44+3*LabRowStep;
            bool sel=i==_currentBase;
            Renderer.Fill(x,y,104,40,sel?.14f:.09f,sel?.32f:.19f,sel?.29f:.24f,.98f);
            Renderer.Fill(x,y,104,2,.83f,.76f,.49f,OnBaseButton(i)||sel?1:.45f);
            string label=TestNames[i]+"基地";
            UiText.Draw(Renderer,label,x+(104-UiText.Measure(label,18).Width)/2,y+9,18,(244,234,199));
        }
    }
}
#endif
