#if NEX_BETA
using System;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // Draw on the existing terrain pass, before the scene and shroud. Gameplay visibility
    // and coverage are the same at every quality tier. No optional textures are required.
    private void DrawIrradiatedCells()
    {
        if(_world.RadiationFields.Count==0 || BattleRules.Active is not {} rules)return;
        var display=rules.Row("NexHazardDisplay");
        if(!display.Has("ShowRadiation",true))return;
        float max=rules.Radiation.Value("RadLevelMax",500,1);
        float opacity=display.Value("RadiationAlpha",.42f,0,1);
        foreach(var site in _world.RadiationFields)
        {
            for(int y=Math.Max(0,site.Y-site.Radius);y<=Math.Min(_world.Height-1,site.Y+site.Radius);y++)
            for(int x=Math.Max(0,site.X-site.Radius);x<=Math.Min(_world.Width-1,site.X+site.Radius);x++)
            {
                float level=site.At(x,y);
                if(level<=0||!_observing&&!_world.Fog.IsVisible(x,y))continue;
                var p=GroundPointOf(x+.5f,y+.5f);
                if(p.X< -TileWidth*Zoom||p.Y< -TileHeight*Zoom||p.X>Width+TileWidth*Zoom||p.Y>Height+TileHeight*Zoom)continue;
                Renderer.FillDiamond(p.X,p.Y,TileWidth*Zoom*.5f,TileHeight*Zoom*.5f,
                    .16f,.97f,.08f,opacity*MathF.Sqrt(Math.Min(1,level/max)));
            }
        }
    }

    private void DrawDangerMarkers()
    {
        if(BattleRules.Active is not {} rules || _world.TimedBombs.Count==0 && _world.Infestations.Count==0)return;
        var display=rules.Row("NexHazardDisplay");
        if(!display.Has("ShowMarkers",true))return;
        float size=display.Value("MarkerSize",12,6,48);
        float blink=rules.Combat.Int("IvanIconFlickerRate",8,1);
        bool lit=((int)(_world.MatchSeconds*UnitRules.LogicFramesPerSecond/blink)&1)==0;
        void Marker(IDamageable target,int? time)
        {
            if(target.IsDead || target is Unit {IsLoaded:true} || !_observing && target.Owner!=PlayerOwner &&
                (target is Unit u ? !_world.Fog.IsVisible(u) : !_world.Fog.IsVisible(target.CenterX,target.CenterY)))return;
            var point=GroundPointOf(target.CenterX,target.CenterY);
            float x=point.X,y=point.Y-(target is Structure ? 60 : 35)*Zoom;
            float half=size*.5f;
            float g=time==null?.68f:lit?.19f:.42f;
            Renderer.FillDiamond(x,y,half+2,half+2,.10f,.03f,.02f,.92f);
            Renderer.FillDiamond(x,y,half,half,1,g,.06f,1);
            Renderer.Fill(x-1,y-half*.62f,2,half*.69f,.14f,.06f,.01f,1);
            Renderer.Fill(x-1,y+half*.26f,2,2,.14f,.06f,.01f,1);
            if(time is {} seconds)
            {
                Renderer.Fill(x+half+1,y-5,13,10,.05f,.025f,.01f,.9f);
                DrawNumber(seconds,x+half+3,y-3,1,1,.91f,.70f);
            }
        }
        foreach(var bomb in _world.TimedBombs)
            Marker(bomb.Target,(int)Math.Clamp(MathF.Ceiling(bomb.Detonation-_world.MatchSeconds),0,99));
        foreach(var infestation in _world.Infestations) Marker(infestation.Victim,null);
    }
}
#endif
