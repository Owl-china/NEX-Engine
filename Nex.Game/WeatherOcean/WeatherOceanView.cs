#if NEX_BETA
using System;
using System.Numerics;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private WeatherOceanSite _oceanSite;
    private ShelfPart _part;
    private float LifeZoom=>Zoom*(_part.Scale+.07f);
    private Bathymetry? _labBed;
    private Bathymetry _subterrain=>_labBed??=new();
    private bool HasOceanSites=>_oceanMesh.Laboratory is {Active.Count:>0};
    private int _oceanIndex=-1,_rimView=-1;
    private float _compareUntil;
    private bool _rimHeld;
    private void FocusRim(int facing)
    {
        if(!HasOceanSites)return;
        _oceanMesh.Laboratory!.Atlas=false;
        _labHidden=true;
        _rimView=(facing+8)%8;
        _oceanIndex=-1;_currentBase=-1;
        _zoom=Math.Clamp(MathF.Min(SidebarLeft/1500f,Height/894f),.62f,1.63f);
        var (u,v)=OuterShelf.Views[_rimView];
        FocusPosition(WeatherLabMap.Center+(u+v)/2,WeatherLabMap.Center+(v-u)/2,SidebarLeft*.5f);
        _optFlag=_elapsed+3.4f;
    }
    private bool _oceanPageHeld;
    private float OceanRowTop=>LabPanelTop+298;

    private void ReleaseWeatherOcean()
    {
        ReleaseIce();
        if (_oceanMesh.Laboratory is { Gpu: true }) Renderer.ReleaseOcean();
        _oceanMesh.Laboratory?.Dispose();
        _oceanMesh.Laboratory=null;
        _oceanMesh.ReleaseInland();
        _compareUntil=0;
        _oceanMesh.ReleaseProjectionCache();
        _lastWaterView = default;
        _waterBounds = [];
        _indexedWater = null;
        _labWaterView.Clear();
        _sea.StormSounding=null;
        _oceanIndex=_rimView=-1;
        _oceanPageHeld=_rimHeld=false;
        _surveyShips.Clear();
        _bead?.Dispose();_bead=null;
        _ventCloud?.Dispose();_ventCloud=null;
        _sprayCloud?.Dispose();_sprayCloud=null;
        _labBed=null;
        _salt=null;
    }
    private void StartWeatherOcean()
    {
        ReleaseWeatherOcean();
        var floor = _oceanMesh.Laboratory=new OceanMesh.LabFloor(_waterDepth);
        var gravel=InlandField.BeginGravel(InlandWater.Config,GraphicsQuality.Active);
        if (InlandWater.Config.Enabled)
            _oceanMesh.Fresh=new InlandField(InlandWater.Config,_waterCells,floor.InlandCorner);
        _sea.StormSounding = (x,y,u,v,depth) => floor.Inland(x,y) ? 0f : floor.Sounding(x,y,u,v,depth);
        IndexLabWater();
        PrepareIce();
        Renderer.PrepareSeafloor(labSurface: true);
        string? trial=System.Environment.GetEnvironmentVariable("NEX_SEA_TRIAL");
        floor.Style=OceanOptics.Config.Select(GraphicsQuality.Active,trial,Renderer.LabSurfaceReady);
        floor.ViewStage=floor.Style.Stage;
        floor.BasicInland=!Renderer.LabSurfaceReady && OceanOptics.Config.Stage>0;
        _oceanMesh.PrepareLabWater(_sea, _shoreline, _waterCells, Height);
        if (floor.Style.Stage > 0 || Renderer.PrepareGpuFoam()) floor.PrepareOcean(Renderer);
        _oceanMesh.Laboratory.GroundAtlas();
        _oceanMesh.Laboratory.EdgeTexture();
        _oceanMesh.Laboratory.Karst();
        if (floor.Style.Stage>0) _oceanMesh.Fresh?.PrepareGravel(gravel);
    }
    private void FocusWeatherOcean(int index)
    {
        if(!HasOceanSites)return;
        var sites=_oceanMesh.Laboratory!.Active;
        _oceanIndex=(index+sites.Count)%sites.Count;
        _oceanMesh.Laboratory!.Exhibit=sites[_oceanIndex];
        _oceanMesh.Laboratory!.Atlas=true;
        _rimView=-1;
        _shelfCamera=0;
        PrepareDemoShip(sites[_oceanIndex]);
        _optFlag=_elapsed+2.5f;
        var center=sites[_oceanIndex].At();
        float start=_labHidden?0:MathF.Min(SidebarLeft*.47f,LabPanelLeft+LabPanelWidth);
        _currentBase=-1;
        _zoom=Math.Clamp(MathF.Min((SidebarLeft-start)/1600f,Height/945f),.55f,1.72f);
        FocusPosition((int)center.X,(int)center.Y,(SidebarLeft+start)*.5f);
    }
    private void StepWeatherOcean(int direction)
    {
        FocusWeatherOcean(_oceanIndex<0?(direction<0?-1:0):_oceanIndex+direction);
    }
    private void UpdateWeatherOcean()
    {
        if(_oceanMesh.Laboratory==null)return;
        if(Bindings.Pressed(Input,"NexInland"))NextInlandView();
        if(_pendingWaterView>=0)FinishWaterView();
        if(HasOceanSites){ OpticalKeys(); MarineKeys(); }
        if (Bindings.Pressed(Input,"NexOceanCompare") && _oceanMesh.Laboratory is { Style.Stage: > 0 } lab)
        {
            lab.ViewStage=lab.Style.Next(lab.ViewStage);
            _optical=true;
            _compareUntil=_elapsed+2.4f;
        }
        if(!HasOceanSites)return;
        bool edge=Bindings.Pressed(Input,"NexRim");
        if(edge&&!_rimHeld)FocusRim(_rimView+1);
        _rimHeld=edge;
        bool prev=Bindings.Pressed(Input,"NexPrev"),next=Bindings.Pressed(Input,"NexNext");
        if((prev||next)&&!_oceanPageHeld)StepWeatherOcean(prev?-1:1);
        _oceanPageHeld=prev||next;
    }
    private bool OceanHit(int i)
    {
        float x=LabPanelLeft+14+(i==0?0:i==1?126:432);
        return IsInButton(x,OceanRowTop,x+(i==1?298:118),OceanRowTop+34);
    }
    private bool ClickWeatherOcean()
    {
        if(!HasOceanSites)return false;
        for(int i=0;i<3;i++)
            if(OceanHit(i)){if(i==1)NextSeaView();else StepWeatherOcean(i-1);return true;}
        return false;
    }
    private void DrawWeatherOceanButtons()
    {
        if(!HasOceanSites)return;
        var sites=_oceanMesh.Laboratory!.Active;
        string title=_oceanIndex<0?$"海洋巡览 {Bindings.Label("NexTour")}   珊瑚礁 · 沉船 · 破冰":$"巡览 {Bindings.Label("NexTour")}   {_oceanIndex+1:00}  {sites[_oceanIndex].Name}";
        for(int i=0;i<3;i++)
        {
            float x=LabPanelLeft+14+(i==0?0:i==1?126:432),w=i==1?298:118;
            string label=i==0?"上一处":i==2?"下一处":title;
            Renderer.Fill(x,OceanRowTop,w,34,.085f,.29f,.32f,OceanHit(i)?1f:.71f);
            UiText.Draw(Renderer,label,x+(w-UiText.Measure(label,16).Width)*.5f,OceanRowTop+7,16,(193,236,230));
        }
    }
    private void FinishWeatherOcean()
    {
        if(_oceanMesh.Laboratory is not {} floor)return;
        floor.Trim();
        DrawSubmergedShadows(floor);
        if(floor.GyreVisible)DrawGyreLife();
        uint sites=floor.Visible;
        while(sites!=0)
        {
            int index=BitOperations.TrailingZeroCount(sites);
            sites&=sites-1;
            _oceanSite=WeatherOceanSite.Sites[index];
            _part=default;
            var p=DivePixel(0,0);
            if(p.X < -26*30*Zoom || p.X>Width+26*30*Zoom ||
               p.Y < -25*15*Zoom || p.Y>Height+31*15*Zoom)continue;
            var region=OceanRegion.Of(_oceanSite.Stage);
            foreach(var part in region.Parts)
            {
                _part=part;
                DrawLabOceanLife(part.Art,_sea.Time+part.Art*.37f);
            }
        }
    }
}
#endif








