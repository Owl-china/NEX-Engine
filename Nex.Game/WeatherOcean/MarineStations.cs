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
    internal static readonly (int View,string Name)[] InlandTour=[
        (193,"林河弯道"),(194,"林间浅溪"),(195,"溪口汇流"),(196,"泉眼与砾滩"),
        (185,"静水湖"),(184,"绿洲"),(197,"河源湖"),(198,"入海口")
    ];
    private int _inlandView=-1;
    private int _pendingWaterView=-1;
    private (float X,float Y,float Zoom,int W,int H) _waitingCamera;
    private void CancelWaterView()
    {
        if(_pendingWaterView<0) return;
        _pendingWaterView=-1;
        foreach(var view in _groundViews) view?.CancelView();
    }
    private void NextInlandView()
    {
        int next=((_pendingWaterView>=0 ? _pendingWaterView : _inlandView)+1)%InlandTour.Length;
        if (!InlandWater.Config.Tributary && next is 1 or 2 or 3) next=4;
        CancelWaterView();
        _pendingWaterView=next;
        _waitingCamera=(_cameraX,_cameraY,_zoom,Width,Height);
        try
        {
            AimWaterView(InlandTour[next].View);
            var p=TileToScreen(0,0);
            foreach(var view in _groundViews)
                view?.RequestView(p.X+30*Zoom,p.Y+15*Zoom,Zoom,Width,Height);
        }
        finally
        {
            (_cameraX,_cameraY,_zoom)=(_waitingCamera.X,_waitingCamera.Y,_waitingCamera.Zoom);
        }
    }
    private void FinishWaterView()
    {
        if (_pendingWaterView<0)return;
        // User pan, zoom, resize and other shortcuts always win.
        if(_waitingCamera!=(_cameraX,_cameraY,_zoom,Width,Height))
        {
            CancelWaterView();
            return;
        }
        foreach(var view in _groundViews)
            if(view is { ViewReady:false })return;
        int next=_pendingWaterView;
        _optical=true;
        SelectMarineStation(InlandTour[next].View);
        _inlandView=next;
        _tourUntil=_elapsed+4.5f;
    }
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
        CancelWaterView();
        _inlandView=-1;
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
        bool tour=Bindings.Pressed(Input,"NexTour"); // F4
        if(tour&&!_tourHeld)NextSeaView();
        _tourHeld=tour;
        bool g=Bindings.Pressed(Input,"NexGyre"),i=Bindings.Pressed(Input,"NexIce");
        if(g&&!_gyreHeld)SelectMarineStation(138);
        if(i&&!_floeHeld){
            SelectMarineStation(170+_iceIndex);
            _iceIndex=(_iceIndex+1)%5;
        }
        _gyreHeld=g;_floeHeld=i;
    }
    private bool _shelfLaunchHandled;
    private void SelectMarineStation(int id)
    {
        CancelWaterView();
        _inlandView=-1;
        if(id==179){NextSeaView();return;}
        if(id is >=130 and <=137){FocusRim(id-130);return;}
        if(id is >=150 and <=169){
            FocusWeatherOcean(id-150);
            if(!_shelfLaunchHandled && id==_mapOrdinal && _oceanIndex>=0){
                _shelfLaunchHandled=true;
                if(int.TryParse(Environment.GetEnvironmentVariable("NEX_SHELF_CAMERA"),out int section)
                    && section is >=1 and <=4)SetSection(section);
            }
            return;
        }
        if(id is >=141 and <=144){FocusWeatherOcean(20+id-141);return;}
        if(id!=138 && id is not (>=170 and <=174) && id is not (>=180 and <=198))return;
        _oceanMesh.Laboratory!.Atlas=false;
        _labHidden=true;
        _oceanIndex=_rimView=-1;
        _currentBase=-1;
        if(id>=180){
            AimWaterView(id);
            if(id>=193){
                _inlandView=Array.FindIndex(InlandTour,item=>item.View==id);
                _tourUntil=_elapsed+4.5f;
            }
        }
        else if(id==138){
            if(_waterDepth.Gyre is not {} eye)return;
            var point=eye.Center;
            _zoom=Math.Clamp(MathF.Min(SidebarLeft/1220f,Height/710f),.55f,1.9f);
            FocusPosition((int)point.X,(int)point.Y,SidebarLeft*.5f);
        }
        else if(id==170)StartFloeRun();
        else if(id==171)StartIcePass();
        else FocusIce(id switch{172=>2,173=>3,_=>4});
    }

    private void AimWaterView(int id)
    {
        var (u,v,span)=id switch{
            180=>(372,-396,3590f),181=>(210,-250,2020f),182=>(-442,-84,1840f),183=>(26,-404,3290f),184=>(-370,176,2580f),185=>(86,134,1590f),
            186=>(-266,-378,4750f),187=>(-432,-418,3620f),188=>(200,-452,1770f),189=>(328,-366,4230f),
            190=>(-452,-352,1470f),191=>(456,-268,1740f),192=>(-442,-364,760f),
            193=>(-104,202,1610f),194=>(-166,282,905f),195=>(-120,262,1280f),
            196=>(-214,310,1070f),197=>(-94,404,1980f),_=>(-98,24,2750f)};
        _zoom=Math.Clamp(MathF.Min(SidebarLeft/span,Height/(span*.59f)),.33f,2.35f);
        FocusPosition(WeatherLabMap.Center+(u+v)/2,WeatherLabMap.Center+(v-u)/2,SidebarLeft*.5f);
    }
}
#endif
