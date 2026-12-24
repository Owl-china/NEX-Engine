#if NEX_BETA
using System;
using Nex.Core;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private bool _gyreHeld,_floeHeld;
    private int _iceIndex,_tourIndex;
    private bool _tourHeld;
    private float _tourUntil;
    private static readonly string[] TourNames=["珊瑚礁与蓝洞","沉船与海底山脉","黑烟囱与浮游生物","黑涡眼","驱逐舰破冰","等距海悬崖","群岛海床","北侧深海","内陆湖底","海洞","海坑","火山弧"];
    private static readonly int[] SeaTour=[152,141,142,138,170,186,181,180,184,192,191,143];
    private void NextSeaView()
    {
        _labHidden=true;
        _optical=true;
        SelectMarineStation(SeaTour[_tourIndex]);
        _tourUntil=_elapsed+4.5f;
        _tourIndex=(_tourIndex+1)%SeaTour.Length;
    }
    private void ReleaseIce()
    {
        _iceJob=null;
        _iceShip=null;_passShip=null;
        _iceDrift=null;
        _iceHulls.Clear();
        _iceIndex=0;_optical=true;_shelfHeld=_optHeld=_moveHeld=false;
        _gyreHeld=_floeHeld=_tourHeld=false;_tourIndex=0;_tourUntil=0;
        _oceanMesh.ShelfIce?.Dispose();
        _oceanMesh.ShelfIce=null;
        _oceanMesh.EnableIce(false);
        for(int i=0;i<_iceTextures.Length;i++)
        {
            _iceTextures[i].Art?.Dispose();
            _iceTextures[i]=default;
        }
    }
    private void MarineKeys()
    {
        bool tour=Input.IsKeyDown(0x73); // F4
        if(tour&&!_tourHeld)NextSeaView();
        _tourHeld=tour;
        bool g=Input.IsKeyDown(0x55),i=Input.IsKeyDown(0x49);
        if(g&&!_gyreHeld)SelectMarineStation(138);
        if(i&&!_floeHeld){
            SelectMarineStation(170+_iceIndex);
            _iceIndex=(_iceIndex+1)%5;
        }
        _gyreHeld=g;_floeHeld=i;
    }
    private void SelectMarineStation(int id)
    {
        if(id==179){NextSeaView();return;}
        if(id is >=130 and <=137){FocusRim(id-130);return;}
        if(id is >=150 and <=169){FocusWeatherOcean(id-150);return;}
        if(id is >=141 and <=144){FocusWeatherOcean(20+id-141);return;}
        if(id!=138 && id is not (>=170 and <=174) && id is not (>=180 and <=192))return;
        _oceanMesh.Laboratory!.Atlas=false;
        _labHidden=true;
        _oceanIndex=_rimView=-1;
        _currentBase=-1;
        if(id>=180){
            var (u,v,span)=id switch{
                180=>(372,-396,3590f),181=>(210,-250,2020f),182=>(-442,-84,1840f),183=>(26,-404,3290f),184=>(-370,176,2580f),185=>(86,134,1590f),
                186=>(-266,-378,4750f),187=>(-432,-418,3620f),188=>(200,-452,1770f),189=>(328,-366,4230f),
                190=>(-452,-352,1470f),191=>(456,-268,1740f),_=>(-442,-364,760f)};
            _zoom=Math.Clamp(MathF.Min(SidebarLeft/span,Height/(span*.59f)),.33f,2.35f);
            FocusPosition(WeatherLabMap.Center+(u+v)/2,WeatherLabMap.Center+(v-u)/2,SidebarLeft*.5f);
        }
        else if(id==138){
            var point=WeatherOceanSite.Sites[29-8].At(-2,0);
            _zoom=Math.Clamp(MathF.Min(SidebarLeft/1220f,Height/710f),.55f,1.9f);
            FocusPosition((int)point.X,(int)point.Y,SidebarLeft*.5f);
        }
        else if(id==170)StartFloeRun();
        else if(id==171)StartIcePass();
        else FocusIce(id switch{172=>2,173=>3,_=>4});
    }
}
#endif
