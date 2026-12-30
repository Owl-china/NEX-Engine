using System.Globalization;
using Nex.Core;

namespace Nex.Tools;

// Expose only items that can actually enter a production queue or deploy as a yard.
// The source fields are references so the calculated value follows unsaved edits.
static class BuildTimes
{
    public static void Extend(List<Source> files)
    {
        Source? FileOf(string name)=>files.FirstOrDefault(x=>x.Name==name);
        var beta=FileOf("rulesmd.beta.ini");
        var units=FileOf("OriginalUnits.beta.ini");
        var sites=FileOf("OriginalBuildings.beta.ini");
        if(beta==null || units==null || sites==null)return;
        var local=beta.Fields.ToLookup(x=>x.Section,Store.Eq);
        var origin=units.Fields.Concat(sites.Fields).ToLookup(x=>x.Section,Store.Eq);
        Field? Last(IEnumerable<Field> rows,string key)=>rows.LastOrDefault(x=>Store.Eq.Equals(x.Key,key));
        string Map(string section,string id)=>Last(local[section],id)?.Value??id;
        var general=origin["General"].Concat(local["General"]).ToList();
        string? Option(string key)=>Last(local["NexParity"],key)?.Value;
        static bool On(string? v,bool fallback=true)=>v==null?fallback:v.ToLowerInvariant() is "yes" or "true" or "on" or "1";
        static int Integer(string? v,int def)=>int.TryParse(v,out int n)?Math.Clamp(n,1,10000):def;
        static double Number(string? v,double def,double max=100)
        {
            if(v==null)return def;
            bool pct=v.EndsWith('%');
            return double.TryParse(pct?v[..^1]:v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)
                && double.IsFinite(n)?Math.Clamp(pct?n/100:n,.001,max):def;
        }
        ProductionClock Clock()
        {
            int min=Integer(Option("MinStepFrames"),1);
            return new ProductionClock(Integer(Option("ProductionSteps"),54),min,Math.Max(min,Integer(Option("MaxStepFrames"),255)),
                Number(Last(general,"BuildSpeed")?.Value,.7),Number(Option("FramesPerCredit"),.9),
                Number(Last(general,"WallBuildSpeedCoefficient")?.Value,3),0,15).WithDivisors(Option);
        }
        void Add(string section,Func<float> automatic,bool deploy=false)
        {
            string key=deploy?ProductionClock.DeployKey:ProductionClock.Key;
            var f=Last(local[section],key);
            if(f==null)
            {
                f=new Field(beta,section,key,"",-1,0,deploy?"基地车展开建造时间":"生产时间、施工工期、建造所需时间，单位为秒");
                beta.Fields.Add(f);
            }
            f.Caption=deploy?"基地展开时间（秒）":"建造时间（秒）";
            f.AutoTime=automatic;
            f.Minimum=.1;f.Maximum=ProductionClock.Maximum;f.Tunable=true;
        }
        var defaults=local[ProductionClock.Table];
        var scale=Last(defaults,ProductionClock.ScaleKey);
        foreach(var row in defaults)
        {
            bool factor=Store.Eq.Equals(row.Key,ProductionClock.ScaleKey);
            row.Caption=factor?"工期倍率":(Catalog.Named(row.Key)??row.Key)+" · 基准秒数";
            row.Minimum=factor?0:ProductionClock.Minimum;
            row.Maximum=factor?100:ProductionClock.Maximum;
        }
        var infantryCodes=origin["InfantryTypes"].Select(f=>f.Value).ToHashSet(Store.Eq);
        Func<float> Timer(string section,string code,float fallback,int catalogCost,bool building,bool variant=false)
        {
            var rows=origin[code].Concat(variant?local[Map("NexUnitSections",code)]:Enumerable.Empty<Field>()).Concat(local[section]).ToList();
            var basis=Last(defaults,variant || code.Length==0 ? section : code);
            var price=Last(rows,"Cost");var factor=Last(rows,"BuildTimeMultiplier");var wall=Last(rows,"Wall");
            return ()=>{
                float multiplier=building?(float)Number(factor?.Value,1,float.MaxValue):
                    float.TryParse(factor?.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out float m)&&float.IsFinite(m)&&m>0?m:1;
                int cost=int.TryParse(price?.Value,out int n)?Math.Max(0,n):0;
                bool extended=On(Option("CatalogCostTiming"),false);
                if(!On(Option("Enabled")) || !On(Option("ProductionTiming")) ||
                    !extended && (variant || !building && cost==0 || code.Length==0))
                    return building?fallback:fallback*multiplier;
                float seconds=ProductionClock.TableSeconds(basis?.Value,scale?.Value);
                if(seconds>0)return seconds;
                if(extended && price==null)cost=catalogCost;
                return Clock().Seconds(cost,multiplier,building&&On(wall?.Value,false),
                    infantry:!building && infantryCodes.Contains(code));
            };
        }
        var products=ProductCatalog.All.ToDictionary(p=>p.UnitType,Store.Eq);
        foreach(var mapping in local["NexFactionProfiles"])
            if(products.TryGetValue(mapping.Key.Split('.')[0],out var p))products.TryAdd(mapping.Value,p);
        foreach(var item in origin["InfantryTypes"].Concat(origin["VehicleTypes"]).Concat(origin["AircraftTypes"]))
        {
            string id=item.Value,section=Map("NexUnitSections",id);
            if(products.TryGetValue(Map("NexUnitTypes",id),out var p))
                Add(section,Timer(section,id,p.Time,p.Cost,false));
        }
        foreach(var item in local["NexUnitVariants"])
            if(products.TryGetValue(item.Key,out var p))Add(item.Key,Timer(item.Key,item.Value,p.Time,p.Cost,false,true));
        var ids=new Dictionary<string,string>(Store.Eq);
        foreach(var entry in origin["OriginalBuildingTypes"])ids.TryAdd(Map("NexSiteTypes",entry.Value),entry.Value);
        foreach(var site in BuildingCatalog.All)
        {
            if(ids.TryGetValue(site.Type,out string? id))Add(id,Timer(id,id,site.BuildSeconds,site.Cost,true));
            else
            {
                var section=site.Type.ToUpperInvariant();
                Add(section,Timer(section,"",site.BuildSeconds,site.Cost,true));
            }
        }
        foreach(string type in new[]{BuildingCatalog.ConstructionYard,BuildingCatalog.SovietConstructionYard})
            if(ids.TryGetValue(type,out var id))Add(id,()=>ProductionClock.DeployAnimation-ProductionClock.DeploySkip,true);
    }
}
