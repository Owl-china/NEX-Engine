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
    private bool EruptionButton(int n)
    {
        float left=LabPanelLeft+14+112*n,top=RangeRowY+43;
        return IsInButton(left,top,left+105,top+34);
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
            float left=LabPanelLeft+14+112*n,top=RangeRowY+43;
            string label=n==2?"布置建筑":n==0?"布置试验组":elsewhere?"定位喷发点":source.Running?"停止喷发":"开启喷发";
            float alpha=n!=1 && _active!=null?.36f:EruptionButton(n)?1:.86f;
            Renderer.Fill(left,top,105,34,n!=1?.13f:source.Running?.64f:.15f,
                n!=1?.26f:source.Running?.19f:.39f,n!=1?.28f:source.Running?.10f:.26f,alpha);
            UiText.Draw(Renderer,label,left+(105-UiText.Measure(label,16).Width)/2,top+6,16,(255,246,226));
        }
        UiText.Draw(Renderer,$"{phase}  先锋 {source.Fronts.Count}/{source.FrontCount}  限 {source.TilesPerFront} 格",
            LabPanelLeft+350,RangeRowY+50,14,(207,233,248));
    }
}
#endif
