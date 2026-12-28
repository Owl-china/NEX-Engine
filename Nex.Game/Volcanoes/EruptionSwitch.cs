#if NEX_BETA
using Nex.Core;
using Nex.Engine;

namespace Nex.App;
public sealed partial class Ra2Game
{
    private void ToggleEruption(int site)
    {
        if(_active==null)BeginBurst(site);
        else if(_active.Id==site)EndBurst(true);
        else FocusRange(_active.Id);
    }
    private int _commonPreset;
    private void EnsurePreset(int site)
    {
        // While erupting, the selected program belongs to the source, even
        // if the player is viewing a different mountain.
        if(_active!=null || _waveModes.Length==0 || _waves.Supports(site))return;
        _waveIndex=_commonPreset;
        PrepareBeatSounds();
    }
    private void CycleEruption()
    {
        if(_active!=null)return;
        if(_waves.OnlyShape==0)_commonPreset=_waveIndex;
        _waveIndex=WaveTrain.Next(_waveModes,_waveIndex,_rangeIndex);
        PrepareBeatSounds();
    }
    private bool EruptionButton(int n)
    {
        float left=LabPanelLeft+14+94*n,top=RangeRowY+43;
        return IsInButton(left,top,left+86,top+34);
    }
    private void DrawEruptionButtons()
    {
        if(_rangeIndex<12)return;
        var source=_world.Volcanoes[_rangeIndex];
        bool elsewhere=_active!=null && !source.Running;
        string phase=source.Phase switch
        {
            VolcanoPhase.Warning=>"预警中",VolcanoPhase.Erupting=>"喷发中",
            VolcanoPhase.Cooling=>"冷却中",_=>"休眠"
        };
        for(int n=0;n<3;n++)
        {
            float left=LabPanelLeft+14+94*n,top=RangeRowY+43;
            string label=n==2?"布置建筑":n==0?"布置试验组":elsewhere?"定位喷发点":source.Running?"停止喷发":"开启喷发";
            float alpha=n!=1 && _active!=null?.36f:EruptionButton(n)?1:.86f;
            Renderer.Fill(left,top,86,34,n!=1?.13f:source.Running?.64f:.15f,
                n!=1?.26f:source.Running?.19f:.39f,n!=1?.28f:source.Running?.10f:.26f,alpha);
            UiText.Draw(Renderer,label,left+(86-UiText.Measure(label,15).Width)/2,top+7,15,(255,246,226));
        }
        string name=_waves.Preset switch{"Short"=>"短喷","Medium"=>"中喷","Long"=>"长喷",_=>"狂暴"};
        string presetText=!_waves.Supports(_rangeIndex)?"异地喷发":
            _waves.Preset=="Sustained"?"持续狂暴 ›":$"{name} {_waves.Beats.Count}次 ›";
        float presetLeft=LabPanelLeft+14+3*94,presetTop=RangeRowY+43;
        float opacity=_active!=null?.42f:EruptionButton(3)?1:.86f;
        bool fierce=_waves.Supports(_rangeIndex) && _waves.Preset is "Frenzy" or "Sustained";
        Renderer.Fill(presetLeft,presetTop,86,34,fierce?.68f:.22f,fierce?.21f:.35f,fierce?.09f:.42f,opacity);
        UiText.Draw(Renderer,presetText,presetLeft+(86-UiText.Measure(presetText,14).Width)/2,presetTop+7,14,(255,246,226));
        string detail=$"每股限{source.TilesPerFront}格";
        var period=_periods[_rangeIndex];
        if(period!=null)
        {
            float x=presetLeft+94;
            bool on=period.Enabled;
            string label=on?"自然周期 开":"自然周期 关";
            Renderer.Fill(x,presetTop,86,34,on?.13f:.16f,on?.45f:.26f,on?.34f:.32f,EruptionButton(4)?1:.86f);
            UiText.Draw(Renderer,label,x+(86-UiText.Measure(label,14).Width)/2,presetTop+7,14,(234,246,226));
            if(on)
            {
                phase=period.Phase switch{
                    VentPhase.Deep=>"深眠",VentPhase.Dormant=>"休眠",VentPhase.Active=>"活跃",
                    VentPhase.Charge=>"蓄压",VentPhase.Ready=>"待喷",VentPhase.Decline=>"衰减",
                    VentPhase.Recovery=>"恢复",_=>phase};
                if(!source.Running)detail=period.Phase switch{
                    VentPhase.Ready=>"等待喷发",
                    VentPhase.Active or VentPhase.Charge=>$"压力 {period.Pressure*100:0}%",
                    _=>$"剩 {System.MathF.Ceiling(period.Duration-period.Elapsed):0} 秒"};
            }
        }
        string status=source.Running?$"{phase} {source.Fronts.Count}股":phase;
        UiText.Draw(Renderer,status,presetLeft+188,presetTop,13,(207,233,248));
        UiText.Draw(Renderer,detail,presetLeft+188,presetTop+16,13,(207,233,248));
    }
}
#endif
