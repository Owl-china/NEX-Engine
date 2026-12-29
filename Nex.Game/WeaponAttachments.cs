#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private readonly Dictionary<(string,int),VoxelUnitArt> _siteMounts=new();

    private readonly Dictionary<(string,int),VoxelUnitArt> _siteBarrels=new();
    private readonly HashSet<string> _editableSites=new(StringComparer.OrdinalIgnoreCase);
    private void LoadSiteMounts(Ra2AssetLibrary library)
    {
        _siteMounts.Clear();_siteBarrels.Clear();_editableSites.Clear();
        if(!BattleMedia.WeaponEffects)return;
        foreach(string type in BattleMedia.MountTypes("WeaponSiteMounts"))
            LoadMount(type,type);
        foreach(string type in BattleMedia.MountTypes("WeaponSiteFallbacks"))
        {
            if(_buildingArt.ContainsKey(type) || BattleMedia.Field("WeaponSiteFallbacks",type) is not {Length:>0} alt)
                continue;
            if(BuildingArt.Defense(library,alt,_theater.ArtLetter,_theater.BuildupLetter) is not {} body)continue;
            _buildingArt[type]=body;
            LoadMount(type,alt);
        }

        // Some defenses declare a VXL turret but have no automatic mount.
        // Keep those art resources ready for live editing. Without a placement
        // override their rendering and fire ports retain the original behavior.
        foreach(string type in BattleMedia.MountTypes("WeaponDefenses"))
        {
            if(BattleMedia.Field("WeaponSiteMounts",type)!=null||BattleMedia.Field("WeaponSiteFallbacks",type)!=null||
                !BattleMedia.Flag(type,"TurretAnimIsVoxel"))continue;
            _editableSites.Add(type);
            LoadMount(type,type);
        }

        void LoadMount(string type,string section)
        {
            if(!BattleMedia.Flag(section,"TurretAnimIsVoxel") ||
                BattleMedia.Field(section,"TurretAnim") is not {Length:>0} stem)return;
            var file=WithArtExtension(stem,".vxl");
            if(!library.Contains(file))return;
            foreach(var (owner,palette) in _ownerPalettes)
            {
                var turret=VoxelUnitArt.Load(library,file,HvaSidecar(file),palette,_voxelVpl,
                    Unit.TurretFacings,UnitBrightness,CellWidthFor);
                if(turret==null)continue;
                _siteMounts[(type,owner)]=turret;
                if(ModelLayout.SiteBarrelFile(file) is {} tube&&library.Contains(tube)&&
                    VoxelUnitArt.Load(library,tube,HvaSidecar(tube),palette,_voxelVpl,
                        Unit.TurretFacings,UnitBrightness,CellWidthFor) is {} barrel)
                    _siteBarrels[(type,owner)]=barrel;
                if(owner==PlayerOwner && !_editableSites.Contains(type) && BattleMedia.UseBarrel(type))
                    BattleMedia.RegisterBarrels(type,turret.MuzzleTips(false,TileWidth*.5f));
            }
        }
    }
    private void DrawSiteMount(Structure site)
    {
        if(SiteMountPose(site,out var model,out var projection) is not {} turret)return;
        var layout=ModelLayout.For(site.Type);
        var flash=_world.AttackFlashOf(site);
        turret.DrawSolid(Renderer,0,model,projection,1f,flash,layout:layout,group:ModelLayout.Tower);
        if(SiteTube(site,model,layout,out var mount) is {} tube)
            tube.DrawSolid(Renderer,0,mount,projection,1f,flash,layout:layout,group:ModelLayout.Tube);
    }
    private readonly Dictionary<string,string> _emptyRacks=new(StringComparer.OrdinalIgnoreCase);
    private float _rackReload;
    private string FiringArt(Unit unit,string key) =>
        !unit.IsDead && _emptyRacks.TryGetValue(key,out var empty)
            && (unit.SpawnRackEmpty ?? RackEmpty(unit.TimeSinceShot,unit.AttackCooldown,_rackReload))?empty:key;
    internal static bool RackEmpty(float elapsed,float reload,float fraction) =>
        elapsed>=0 && elapsed<reload*fraction;

    private void LoadVehicleMounts(Ra2AssetLibrary library,Palette palette)
    {
        _emptyRacks.Clear();
        if(!BattleMedia.WeaponEffects)return;
        _rackReload=BattleMedia.SettingNumber("RackReloadFraction",.9f,0,1);
        foreach(string type in BattleMedia.MountTypes("WeaponRacks"))
        {
            if(!_unitArts.ContainsKey(type)||BattleMedia.Field("WeaponRacks",type) is not {Length:>0} stem)continue;
            var file=WithArtExtension(stem,".vxl");
            if(!library.Contains(file))continue;
            try
            {
                var transform=BattleMedia.Field("WeaponRackTransforms",type);
                var hva=transform!=null && library.Contains(WithArtExtension(transform,".hva"))
                    ? WithArtExtension(transform,".hva"):HvaSidecar(file);
                var unloaded=VoxelUnitArt.Load(library,file,hva,palette,_voxelVpl,
                    Unit.Facings,UnitBrightness,limb=>CellWidthFor(limb,type));
                if(unloaded==null)continue;
                unloaded.PrebakeGroundShadow();
                // Only the world model and contact shadow change. Never register a second footprint.
                var key=type+"@empty";
                _unitArts[key]=unloaded;
                _emptyRacks[type]=key;
                var red=unloaded.WithPalette(_enemyVoxelColors);
                red.PrebakeGroundShadow();
                var redKey=EnemyArtKey(key);
                _unitArts[redKey]=red;
                _emptyRacks[EnemyArtKey(type)]=redKey;
            }
            catch(InvalidDataException){ /* Keep the normal model. */ }
        }
        foreach(string type in BattleMedia.MountTypes("WeaponVehicleMounts"))
        {
            if(!_unitArts.ContainsKey(type))continue;
            var stem=BattleMedia.Field("WeaponVehicleMounts",type);
            if(!_turretArts.ContainsKey(type) && library.Contains(stem+"tur.vxl"))
                LoadVoxelTurret(library,palette,type,stem+"tur.vxl");
            if(!_barrelArts.ContainsKey(type) && library.Contains(stem+"barl.vxl"))
                LoadVoxelBarrel(library,palette,type,stem+"barl.vxl");
        }
    }
}
#endif
