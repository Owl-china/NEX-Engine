#if NEX_BETA
using System;
using System.IO;
using Nex.Core;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private CampaignSession? _campaign;
    private CampaignPresentation? _campaignMedia;
    private (int X,int Y)? _campaignFocus;
    private bool _campaignReady;
    private bool CampaignInputLocked=>_campaignMedia?.Blocking==true || !_matchOver &&
        (_campaign?.Locked==true || _campaign?.PausedFor>0);

    private void BuildCampaign(CampaignMission mission)
    {
        ClearCampaign();
        if(_map==null || _mapCatalog?.CampaignLibrary is not {} library || mission.Source.IsEmpty)
            throw new InvalidDataException("缺少战役地图数据，请检查本机资源目录。");
        var settings=CampaignSession.Settings();
        if(settings.GetSection("CampaignEffects")==null)
            throw new InvalidDataException("未找到战役执行配置 rules/CampaignPlay.ini。");
        _campaign=new CampaignSession(_world,_map,mission,settings,_playerFaction,_difficulty);
        _campaign.Opening.Build();
        _campaignMedia=new CampaignPresentation(mission,library,settings){GainAt=CampaignVolume};
        _campaign.Present=action=>_campaignMedia?.Apply(action,_sound);
        _campaign.Center=CampaignCamera;
        _campaign.Radar=(x,y)=>RememberAttack(x+.5f,y+.5f);
    }

    private float CampaignVolume(int id)
    {
        if(!_campaignReady || _map==null || !_map.Waypoints.TryGetValue(id,out var p))return 0;
        var pt=TileToScreen(p.X+.5f,p.Y+.5f);
        float dx=(pt.X-SidebarLeft*.5f)/Math.Max(1,SidebarLeft);
        float dy=(pt.Y-Height*.5f)/Math.Max(1,Height);
        return Math.Clamp(1.35f-MathF.Sqrt(dx*dx+dy*dy),0,1);
    }
    private void CampaignCamera(int x,int y)
    {
        if(!_campaignReady){_campaignFocus=(x,y);return;}
        FocusHotkey(x+.5f,y+.5f);
        ClampCamera();
    }
    private void BeginCampaignView()
    {
        _campaignReady=true;
        if(_campaignFocus is {} p)CampaignCamera(p.X,p.Y);
        else if(_map!=null && _map.Waypoints.TryGetValue(98,out var home))CampaignCamera(home.X,home.Y);
    }
    private bool UpdateCampaignMedia(float dt)
    {
        if(_campaignMedia==null || _campaign==null)return false;
        bool playing=_campaignMedia.Blocking;
        _campaignMedia.Update(dt,Input,_sound);
        if(playing || _campaignMedia.Blocking)return true;
        if(_campaign.PausedFor<=0 || _matchOver)return false;
        _campaign.PausedFor=Math.Max(0,_campaign.PausedFor-dt);
        return true;
    }
    private void ClearCampaign()
    {
        _campaignMedia?.Dispose();
        _campaignMedia=null;
        _campaignFocus=null;
        _campaignReady=false;
        _campaign=null;
    }
}
#endif
