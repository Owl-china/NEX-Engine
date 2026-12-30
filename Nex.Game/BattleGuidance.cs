#if NEX_BETA
using Nex.Engine;
using Nex.Core;
using System;
using System.Collections.Generic;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private string _briefingTitle="";
    private bool _wasHidden;
    private float _hiddenSince;
    private bool _confirmLeave, _baseHint, _guardHint;
    private readonly HashSet<int> _warnedSites=new();
    private readonly List<(float X,float Y,float At)> _attackAreas=new();
    private int _nextAttack;
    private bool ReviewingResult => _world.Experience.ReviewKey is >0 and var key && Input.IsKeyDown(key);

    private void ResetBattleGuidance()
    {
        _baseHint=_guardHint=_confirmLeave=_wasHidden=false;
        _warnedSites.Clear();
        _attackAreas.Clear();
        _nextAttack=0;
    }

    private void PanBattleCamera(float delta,bool review)
    {
        bool Down(int key)=>review?Input.IsKeyDown(key):PanKey(key);
        var speed=600f*Zoom*delta;
        if(Down(Key.Left)) _cameraX-=speed;
        if(Down(Key.Right)) _cameraX+=speed;
        if(Down(Key.Up)) _cameraY-=speed;
        if(Down(Key.Down)) _cameraY+=speed;
    }

    private static string CommandHint(string id,string action) =>
        Bindings[id]==0 ? action+"（未绑定）" : Bindings.Label(id)+" "+action;

    private void UpdateOpeningHints()
    {
        var cfg=_world.Experience;
        if(_observing || TerrainPreview || _matchOver || _noticeTime>0 || _saving!=null ||
            !_world.TrackOutcome || _world.MatchSeconds>=cfg.GuideSeconds || _baseHint && _guardHint) return;
        if(!_baseHint)
        {
            _baseHint=true;
            foreach(var u in _world.Units)
                if(u.Owner==PlayerOwner && !u.IsLoaded && !u.IsDead && u.DeployInto is {} type &&
                    BuildingCatalog.IsConstructionYard(type) && u.State==UnitState.Idle)
                {
                    Notice("选中基地车   ·   "+CommandHint("DeployObject","展开")+"   ·   先供电，再建精炼厂");
                    return;
                }
        }
        if(_guardHint || cfg.GuardTypes.Length==0) return;
        foreach(var s in _world.Structures)
        {
            if(s.Owner!=PlayerOwner || s.IsDead || !BuildingCatalog.IsRefinery(s.Type)) continue;
            foreach(var u in _world.Units)
            {
                if(u.Owner!=PlayerOwner || u.IsDead || u.IsLoaded || u.IsDeployed || !u.CanDeploy) continue;
                bool eligible=false;
                foreach(var type in cfg.GuardTypes)
                    if(string.Equals(type,u.Type,StringComparison.OrdinalIgnoreCase)) { eligible=true; break; }
                if(!eligible) continue;
                _guardHint=true;
                Notice("护矿   ·   把"+DeckTitle(u.Type)+"调到矿区，选中后按 "+CommandHint("DeployObject","展开防守"));
                return;
            }
            break;
        }
    }

    // Merge consecutive hits in the same area without treating each projectile as a new location.
    private bool RememberAttack(float x,float y)
    {
        _radarEvent=(x,y);
        var cfg=_world.Experience;
        float now=_world.MatchSeconds;
        for(int i=_attackAreas.Count-1;i>=0;i--)
            if(now-_attackAreas[i].At>cfg.AlertSeconds) _attackAreas.RemoveAt(i);
        for(int i=0;i<_attackAreas.Count;i++)
        {
            var p=_attackAreas[i];
            float dx=x-p.X,dy=y-p.Y;
            if(dx*dx+dy*dy>cfg.AlertRadius*cfg.AlertRadius) continue;
            _attackAreas[i]=(x,y,now);
            return false;
        }
        if(_attackAreas.Count>=cfg.AlertCount)
        {
            int oldest=0;
            for(int i=1;i<_attackAreas.Count;i++) if(_attackAreas[i].At<_attackAreas[oldest].At) oldest=i;
            _attackAreas.RemoveAt(oldest);
        }
        _attackAreas.Insert(0,(x,y,now));
        _nextAttack=0;
        return true;
    }

    private void FocusRecentAttack()
    {
        for(int i=_attackAreas.Count-1;i>=0;i--)
            if(_world.MatchSeconds-_attackAreas[i].At>_world.Experience.AlertSeconds) _attackAreas.RemoveAt(i);
        if(_attackAreas.Count==0)
        {
            if(_radarEvent is {} last) FocusHotkey(last.X,last.Y);
            else Notice("暂无雷达事件");
            return;
        }
        int index=_nextAttack%_attackAreas.Count;
        var p=_attackAreas[index];
        FocusHotkey(p.X,p.Y);
        _nextAttack=(index+1)%_attackAreas.Count;
        if(_attackAreas.Count>1) Notice($"遇袭位置 {index+1} / {_attackAreas.Count}   ·   再按切换");
    }
}
#endif
