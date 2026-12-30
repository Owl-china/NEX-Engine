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
    private readonly RecentAttacks _attackAreas=new();
    private bool ReviewingResult => _world.Experience.ReviewKey is >0 and var key && Input.IsKeyDown(key);

    private void ResetBattleGuidance()
    {
        _baseHint=_guardHint=_confirmLeave=_wasHidden=false;
        _warnedSites.Clear();
        _attackAreas.Clear();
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

    private static string CommandHint(string id,string action,KeyBindings? keys=null)
    {
        keys??=Bindings;
        return keys[id]==0 ? action+"（未绑定）" : keys.Label(id)+" "+action;
    }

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

    private bool RememberAttack(float x,float y) =>
        _attackAreas.Record(x,y,_world.MatchSeconds,_world.Experience);

    private void FocusRecentAttack(bool preview=false)
    {
        var target=_attackAreas.Next(_world.MatchSeconds,_world.Experience,advance:!preview);
        if(target is not {} p) { Notice("暂无近期遇袭位置"); return; }
        if(preview) SaveCamera();
        FocusHotkey(p.X,p.Y);
        if(!preview && p.Count>1) Notice($"遇袭位置 {p.Number} / {p.Count}   ·   再按切换");
    }
}

// Preview and jump share one cursor. Keep its target stable when earlier entries expire.
internal sealed class RecentAttacks
{
    private readonly List<(float X,float Y,float At)> areas=new();
    private int next;
    internal void Clear() { areas.Clear(); next=0; }

    private void Expire(float now,PlayerExperience cfg)
    {
        for(int i=areas.Count-1;i>=0;i--)
        {
            if(now-areas[i].At<=cfg.AlertSeconds) continue;
            areas.RemoveAt(i);
            if(i<next) next--;
        }
        if(next>=areas.Count) next=0;
    }

    internal bool Record(float x,float y,float now,PlayerExperience cfg)
    {
        Expire(now,cfg);
        for(int i=0;i<areas.Count;i++)
        {
            var p=areas[i];
            float dx=x-p.X,dy=y-p.Y;
            if(dx*dx+dy*dy>cfg.AlertRadius*cfg.AlertRadius) continue;
            areas[i]=(x,y,now);
            return false;
        }
        if(areas.Count>=cfg.AlertCount)
        {
            int oldest=0;
            for(int i=1;i<areas.Count;i++) if(areas[i].At<areas[oldest].At) oldest=i;
            areas.RemoveAt(oldest);
        }
        areas.Insert(0,(x,y,now));
        next=0;
        return true;
    }

    internal (float X,float Y,int Number,int Count)? Next(float now,PlayerExperience cfg,bool advance)
    {
        Expire(now,cfg);
        if(areas.Count==0)return null;
        var p=areas[next];
        var result=(p.X,p.Y,next+1,areas.Count);
        if(advance) next=(next+1)%areas.Count;
        return result;
    }
}
#endif
