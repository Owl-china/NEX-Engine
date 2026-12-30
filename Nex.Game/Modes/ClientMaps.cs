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
                menu.CancelTransition();
                return MenuAction.None;
            }
        }
        var action=menu.Update(Input,delta,Width,Height);
        if(menu.Preparing is MenuAction.OpenCampaign or MenuAction.OpenSkirmish)
            PrepareCatalog(menu.Preparing);
        if(menu.LoadingMaps)
            action=requestedMapPage;
        else requestedMapPage=MenuAction.None;
        if(action is not (MenuAction.OpenCampaign or MenuAction.OpenSkirmish))return action;

        if(CatalogReady(action))
        {
            menu.LoadingMaps=false;
            requestedMapPage=MenuAction.None;
            return action;
        }
        PrepareCatalog(action);
        if(catalogJob==null)
        {
            menu.Status="未找到原版游戏目录，无法读取地图";
            return MenuAction.None;
        }
        requestedMapPage=action;
        menu.LoadingMaps=true;
        return MenuAction.None;
    }

    private void ReleaseClientMaps()
    {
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
