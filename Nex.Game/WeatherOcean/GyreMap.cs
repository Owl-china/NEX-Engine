#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private bool _focusGyreAfterStep;
    private string? _lastGyreText;
    private (SeaGyre? eye,GyrePhase phase,int number,int seconds,int affected,int trapped,
             int x,int y,bool drifting,int duration,int rate) _gyreStatus;
    private void FinishGyreRefresh()
    {
        _focusGyreAfterStep=false;
        if(NavalButtons)LocateGyre();
    }

    private void LocateGyre()
    {
        if(_waterDepth.Gyre is not {} site)return;
        _navalView=5;
        _zoom=Math.Clamp(MathF.Min(SidebarLeft/1000f,Height/610f)*10/site.Rules.Radius,.55f,2.8f);
        FocusPosition((int)site.Center.X,(int)site.Center.Y,SidebarLeft*.5f);
        _cameraY+=Height*.06f;
        ClampCamera();
        Console.WriteLine($"Frontier gyre focus #{_waterDepth.Gyres?.Number??0} center={site.Center} radius={site.Rules.Radius}");
    }

    private void DrawGyreReadout(float y)
    {
        var cycle=_waterDepth.Gyres;
        var eye=_waterDepth.Gyre;
        var state=(eye,phase:cycle?.Phase??GyrePhase.NoWater,number:cycle?.Number??0,
                   seconds:(int)MathF.Ceiling(cycle?.Remaining??0),affected:eye?.Affected??0,trapped:eye?.Captured??0,
                   x:(int)(eye?.Center.X??0),y:(int)(eye?.Center.Y??0),drifting:cycle?.Drifting??false,
                   duration:(int)MathF.Ceiling(cycle?.DriftRemaining??0),rate:(int)MathF.Round((cycle?.Speed??0)*10));
        if(_lastGyreText==null || state!=_gyreStatus)
        {
            _gyreStatus=state;
            string head=state.phase switch {
                GyrePhase.Forming=>"形成中",GyrePhase.Fading=>"消退中",GyrePhase.Active=>state.drifting
                    ? $"漂移  {state.rate/10f:F1} 格/秒" : "停留",
                GyrePhase.Blocked=>"避让中",GyrePhase.Waiting=>"间歇",_=>"固定"
            };
            if(eye!=null)
            {
                string timing=cycle==null?"":$"    剩余 {state.seconds} 秒";
                if(state.phase==GyrePhase.Active && !state.drifting && state.duration>0 && state.duration<state.seconds)
                    head+=$"  {state.duration} 秒";
                string prefix=cycle==null?"固定涡眼":$"漩涡 #{state.number}  {head}";
                _lastGyreText=$"{prefix}    坐标 {state.x}, {state.y}{timing}    受流 {state.affected}    内圈 {state.trapped}";
            }
            else if(cycle==null)_lastGyreText="当前无涡眼  ·  可独立演示沉船";
            else if(cycle.CandidateCount==0)_lastGyreText="无合适的开阔海域";
            else _lastGyreText=$"{head}    {state.seconds} 秒后尝试刷新    候选 {cycle.CandidateCount}    种子 {cycle.Seed}";
        }
        int font=SidebarLeft<560?12:14;
        float w=UiText.Measure(_lastGyreText,font).Width+32, x=(SidebarLeft-w)*.5f;
        Renderer.Fill(x,y,w,26,.022f,.087f,.12f,.91f);
        UiText.Draw(Renderer,_lastGyreText,x+16,y+3,font,(158,227,221));
        if(eye!=null && cycle!=null)
            Renderer.Fill(x,y+24,w*Math.Clamp(cycle.Remaining/cycle.Lifetime,0,1),2,.26f,.76f,.72f,.94f);
    }

    private void StartOceanGyres(bool provingGround)
    {
        var naval=NavalRules.Active;
        var cfg=naval.Spawn;
        if(!cfg.Enabled || _map==null || _theater==TheaterProfile.Lunar || _worldMap)return;
        bool Inland(int x,int y)=>_oceanMesh.Fresh?.Get(x,y).Active==true || _oceanMesh.Laboratory?.Inland(x,y)==true;
        if(InFrontier)
            FrontierMap.StartGyres(_world,_frontierRules,_mapCells,naval,Inland);
        else
        {
            Vector2? fixedPoint=null;
            if(provingGround && _oceanMesh.Laboratory!=null)
                fixedPoint=WeatherOceanSite.Sites[29-8].At(-4,-2)-new Vector2(.5f);
            else if(_weatherLab || TerrainPreview || !(_pendingMap?.Campaign==true ? cfg.Campaigns : cfg.Matches))
                return;
            _waterDepth.StartGyres(_world,naval,_mapCells,fixedPoint,Inland);
        }
        if(_waterDepth.Gyre!=null || _waterDepth.Gyres is {CandidateCount:>0})
        {
            GyreAudio.Prepare(_sound);
            _oceanMesh.PrepareGyre(Renderer);
        }
        if(InFrontier && _waterDepth.Gyres is {} cycle)
            Console.WriteLine($"Frontier gyre seed={cycle.Seed} candidates={cycle.CandidateCount} phase={cycle.Phase} center={_waterDepth.Gyre?.Center} time={cycle.Remaining:F2}");
    }
}
#endif
