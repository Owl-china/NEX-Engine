#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed class MediaRules
{
    internal record Item(string Id,string Group,string Image,string? Icon,string? Sequence,IniSection? Section);
    public readonly List<Item> Items=new();
    public readonly IniFile Art, Rules;
    public static string? Clean(string? value)
    {
        var s=value?.Split(';')[0].Trim();
        return string.IsNullOrEmpty(s) || s.Equals("<none>",StringComparison.OrdinalIgnoreCase) ? null : s;
    }
    public static string? Field(IniSection? s,string key)=>Clean(s?.ReadString(key));
    public MediaRules(MediaCatalog catalog)
    {
        IniFile Load(string name)=>IniFile.ParseText(Encoding.Latin1.GetString(catalog.Read(name) ?? Array.Empty<byte>()));
        Rules=Load("rulesmd.ini");
        Art=Load("artmd.ini");
        foreach(var group in new[]{"InfantryTypes","VehicleTypes","AircraftTypes","BuildingTypes","Animations"})
        {
            if (Rules.GetSection(group) is not {} list) continue;
            foreach(var value in list.Values.Values)
            {
                if(Clean(value) is not {} id) continue;
                var section=Rules.GetSection(id);
                var data = group is "InfantryTypes" or "VehicleTypes" or "AircraftTypes" ? OriginalUnits.Active : null;
                if (data?.Excluded(id)==true) continue;
                var image=Clean(data?.FindCode(id)?.Effective.GetValueOrDefault("Image")) ?? Field(section,"Image") ?? id;
                var art=Art.GetSection(image);
                Items.Add(new(id,group,(Field(art,"Image")??image).ToLowerInvariant(),
                    Field(art,"Cameo"),Field(art,"Sequence"),section));
            }
        }
    }
}

public sealed partial class Ra2Game
{
    private MediaRules? _mediaRules;
    private readonly Dictionary<string,(int Walk,int Fire)> _spriteVehicles=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,UnitArt> _otherInfantry = new(StringComparer.OrdinalIgnoreCase);

    // 共享 harv 操作的车型仍有独立的车体和部件，倒矿时才使用原版 UnloadingClass。
    private readonly Dictionary<string,string> _unloadModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> _meshUnloadModels = new(StringComparer.OrdinalIgnoreCase);

    internal static string? UnloadModel(OriginalUnits data,string profile)
    {
        var id=MediaRules.Clean(data.FindType(profile)?.Effective.GetValueOrDefault("UnloadingClass"));
        return id!=null && data.FindCode(id) is {Family:"VehicleTypes"} model ? model.Type : null;
    }

    private string ModelTypeOf(Unit unit)
    {
        if(_campaign?.Model(unit) is {} model && _unitArts.ContainsKey(model))return model;
        if(unit.Type!="harv" || !CanRenderMapUnit(unit.ProfileType))
            return unit.Type;
        if(!unit.IsDead && _unloadModels.TryGetValue(unit.ProfileType,out var empty) &&
            _world.HarvestStatusOf(unit) is {Phase:GameWorld.HarvestPhase.Unloading,Interrupted:false} &&
            _world.HarvesterCargoOf(unit)>0 && CanRenderMapUnit(empty))
            return empty;
        return unit.ProfileType;
    }

    // 只为当前地图存在的额外体素烘焙各朝向。已有 mesh、序列图与手工校准的车体继续优先。
    private void BindMedia(Ra2AssetLibrary library, Palette friendly,Palette hostile)
    {
        if(_mediaRules is not {} registry) return;
        var wanted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _campaign?.CollectArt(wanted);
        if(_map!=null)
            foreach(var placed in _map.Units) wanted.Add(MapScenario.EngineName(placed.Type));
        foreach(var u in _world.Units) wanted.Add(u.Type);
        // 矿厂赠车、战车工厂出车和地图预置都可能晚于加载。不能按玩家阵营推断车型。
        _unloadModels.Clear();
        foreach(var (profile,empty) in _meshUnloadModels) _unloadModels[profile]=empty;
        if(OriginalUnits.Active is {} data && data.Sections.TryGetValue("NexUnitRoles",out var roles))
            foreach(var (profile,role) in roles)
            {
                if(!role.Equals("harv",StringComparison.OrdinalIgnoreCase)) continue;
                wanted.Add(profile);
                if(UnloadModel(data,profile) is not {} empty) continue;
                wanted.Add(empty);
                _unloadModels[profile]=empty;
            }
        // Trial vessels can include non-purchasable civilian craft; request only the chosen three.
        if (InFrontier && _frontierRules is {Gyre:true,Fleet:true,NavalTrials:true} cfg)
        {
            wanted.Add(cfg.SmallHull);
            wanted.Add(cfg.MediumHull);
            wanted.Add(cfg.LargeHull);
        }
        // Purchasable units may first appear after the map has loaded.
        foreach(var item in ProductCatalog.All)
            if(UnitArtRules.Get(item.UnitType)==null)wanted.Add(item.UnitType);
        var icons=library.LoadPalette("cameo.pal") ?? library.LoadPalette("sidebar.pal");
        foreach(var item in registry.Items)
        {
            if(item.Group=="Animations") continue;
            var building=item.Group=="BuildingTypes";
            if(!building && OriginalUnits.Active?.Excluded(item.Id)==true) continue;
            var key=building?MapScenario.BuildingName(item.Id):MapScenario.EngineName(item.Id);
            var stem=item.Image;
            if(icons!=null && !_cameos.ContainsKey(key) && item.Icon is {} icon &&
                library.LoadShp(WithArtExtension(icon,".shp")) is {Frames.Count:>0} shp)
                _cameos[key]=FrameTexture(shp,0,icons,portrait:!building);
            if(building)
            {
                if (_buildingArt.TryGetValue(key,out var mapped))
                    mapped.BindAmbient(library,registry.Art,stem,_theater.ArtLetter);
                continue;
            }
            string? Cue(string field)=>MediaRules.Field(item.Section,field)?.Split(',')[0].Trim();
            UnitSounds.RegisterMedia(key,Cue("VoiceSelect"),Cue("VoiceMove"),Cue("VoiceAttack"),
                Cue("DieSound"),Cue("MoveSound"));
            if(item.Group=="InfantryTypes")
            {
                if(key is "gi" or "cons" or "engineer") continue;
                var body=library.LoadShp(WithArtExtension(stem,".shp"));
                if(body==null || body.Frames.Count==0) continue;
                if(item.Sequence is {} sequence && registry.Art.GetSection(sequence) is {} actions)
                {
                    var table=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var pair in actions.Values)
                        if(MediaRules.Clean(pair.Value) is {} text)
                            table[pair.Key]=text;
                    InfantryArtRules.RegisterMedia(key,stem,sequence,table);
                }
                UnitCatalog.RegisterMediaInfantry(key);
                _extraInfantryArt[key]=new UnitArt(body,friendly).WaterFrames(key);
                _otherInfantry[key]=new UnitArt(body,hostile).WaterFrames(key);
                continue;
            }
            var artRule=registry.Art.GetSection(stem);
            if(artRule?.ReadInt("WalkFrames") is >0 and var walk &&
                library.LoadShp(stem+".shp") is {Frames.Count:>0} sprite && !_voxelSprites.ContainsKey(key))
            {
                var fire=Math.Max(0,artRule.ReadInt("FiringFrames"));
                _spriteVehicles[key]=(walk,fire);
                _extraInfantryArt[key]=new UnitArt(sprite,friendly);
                _otherInfantry[key]=new UnitArt(sprite,hostile);
                continue;
            }
            if(!wanted.Contains(key) || _meshTypes.Contains(key)) continue;
            if(UnitArtRules.Get(key)!=null) stem=UnitArtRules.ImageFor(key);
            var file=WithArtExtension(stem,".vxl");
            if(!library.Contains(file)) continue;
            if(!_voxelSprites.ContainsKey(key)) LoadVoxelUnit(library,friendly,key,file);
            if(!_turretSprites.ContainsKey(key) && library.Contains(stem+"tur.vxl"))
                LoadVoxelTurret(library,friendly,key,stem+"tur.vxl",key);
            if(!_barrelSprites.ContainsKey(key) && library.Contains(stem+"barl.vxl"))
                LoadVoxelBarrel(library,friendly,key,stem+"barl.vxl",key);
        }
    }

    private bool _hadElectricity=true;
    private void AnnouncePower()
    {
        var powered=_world.HasPower(PlayerOwner);
        if(!powered && _hadElectricity) _sound?.Play("EVA_LowPower",0.8f);
        _hadElectricity=powered;
    }
}
#endif


