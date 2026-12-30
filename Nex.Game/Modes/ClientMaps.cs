#if NEX_BETA
using System;
using System.Threading.Tasks;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

// One owner for the cached catalog. Package order and deduplication belong to MapCatalog.
// A cancelled transition may finish warming the catalog but cannot open a scene.
public sealed partial class Ra2Game
{
    private Task<MapCatalog>? catalogJob;
    private MenuAction requestedMapPage;
    private MapSelectScene? arriving;
    private MenuLabels? arrivingLabels;
    private MenuAction destination;

    private MapSelectScene CreateSelector(MapCatalog catalog,MapSelectMode mode)
    {
        var scene=new MapSelectScene(catalog,mode,_menu?.SelectedFaction??_playerFaction,
            _menu?.SelectedDifficulty??_difficulty);
        if(mode==MapSelectMode.Campaign && _menu?.CampaignPoint is {} point)scene.OpenFrom(point);
        scene.AttachMenu(_menu);
        return scene;
    }

    private bool PrepareSelector(MenuAction action)
    {
        if(arriving==null || action!=destination)
        {
            destination=action;
            var mode=action==MenuAction.OpenCampaign?MapSelectMode.Campaign:MapSelectMode.Skirmish;
            arriving=CreateSelector(_mapCatalog!,mode);
            arrivingLabels=new MenuLabels();
            arrivingLabels.Begin(new OpsCanvas(Input,Width,Height),arriving.DrawDeployment);
        }
        return arrivingLabels!.Finish();
    }

    private void ClearArrival()
    {
        arriving=null;
        arrivingLabels=null;
        destination=MenuAction.None;
    }

    private bool CatalogReady(MenuAction action) =>
        catalogJob==null && _mapCatalog!=null && (action!=MenuAction.OpenCampaign || _mapCatalog.CampaignScanned);

    private void PrepareCatalog(MenuAction action)
    {
        if(catalogJob!=null || CatalogReady(action))return;
        if(Ra2AssetLibrary.FindGameDirectory() is not {} folder)return;
        var catalog=_mapCatalog;
        var quality=GraphicsQuality.Active;
        catalogJob=Task.Run(()=>
        {
            var result=catalog??MapCatalog.LoadForMenu(folder,quality);
            try
            {
                if(action==MenuAction.OpenCampaign)_=result.CampaignMaps;
                return result;
            }
            catch
            {
                if(catalog==null)result.Dispose();
                throw;
            }
        });
    }

    private MenuAction UpdateClientMenu(float delta)
    {
        var menu=_menu!;
        if(catalogJob is { IsCompleted:true } job)
        {
            catalogJob=null;
            try { _mapCatalog=job.GetAwaiter().GetResult(); }
            catch(Exception error)
            {
                menu.Status="读取地图失败，"+error.Message;
                requestedMapPage=MenuAction.None;
                menu.LoadingMaps=false;
                ClearArrival();
                menu.CancelTransition();
                return MenuAction.None;
            }
        }
        var action=menu.Update(Input,delta,Width,Height);
        if(menu.LoadingMaps)action=requestedMapPage;
        else requestedMapPage=MenuAction.None;
        bool opening=action is MenuAction.OpenCampaign or MenuAction.OpenSkirmish;
        var page=opening?action:menu.Preparing;
        if(page is not (MenuAction.OpenCampaign or MenuAction.OpenSkirmish))
        {
            if(arriving!=null)ClearArrival();
            return action;
        }
        PrepareCatalog(page);
        bool loaded=CatalogReady(page);
        bool ready=loaded && PrepareSelector(page);
        if(!opening)return action;
        if(ready)
        {
            arriving?.Synchronize(menu.FlightPose);
            menu.LoadingMaps=false;
            requestedMapPage=MenuAction.None;
            return action;
        }
        if(!loaded && catalogJob==null)
        {
            menu.CancelTransition();
            menu.Status="未找到原版游戏目录，无法读取地图";
            return MenuAction.None;
        }
        requestedMapPage=action;
        menu.LoadingMaps=true;
        return MenuAction.None;
    }

    private void ReleaseClientMaps()
    {
        ClearCampaign();
        ClearArrival();
        _mapSelect?.CloseArchive();
        if(catalogJob!=null)
        {
            try { _mapCatalog=catalogJob.GetAwaiter().GetResult(); }
            catch(Exception error){Console.Error.WriteLine(error.Message);}
            catalogJob=null;
        }
        _mapCatalog?.Dispose();
        _mapCatalog=null;
    }
}
#endif
