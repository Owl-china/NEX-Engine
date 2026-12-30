#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nex.Core;
using Nex.Studio;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private FrontierStudio? _studio;
    private void StartStudio()
    {
        var value=Environment.GetEnvironmentVariable(StudioProtocol.Variable);
        if(string.IsNullOrEmpty(value))return;
        Environment.SetEnvironmentVariable(StudioProtocol.Variable,null);
        if(!FrontierStudio.Allowed(_launchMode,InFrontier,_startFrontierVolcano||Ember!=null,_frontierRules,value))
        {
            Window.Close();return;
        }
        bool opponent=Environment.GetEnvironmentVariable(StudioProtocol.Opponent)=="1";
        _studio=new FrontierStudio(_world,_frontierRules,opponent?_difficulty:null,
            name=>File.ReadAllText(FindLocalRules(name)??throw new FileNotFoundException(name)));
        _studio.RefreshCuts=type=>{
            if(UnitRules.Get(type) is not {Aircraft:true} rule)return;
            foreach(string key in new[]{type,EnemyArtKey(type)})
                if(_unitArts.TryGetValue(key,out var art))art.PrepareFailure(FlightCrashSystem.For(type,rule.Helicopter),type);
        };
        _studio.RestartGyres=()=>
        {
            StartOceanGyres(false);
            _lastGyreText=null;
            _focusGyreAfterStep=false;
            if(NavalButtons && _navalView==5)LocateGyre();
        };
        _studio.Connect(value);
    }
    private bool PumpStudio()
    {
        if(_studio==null)return true;
        if(_mode==GameMode.Test && InFrontier && Ember==null && _studio.Tick())return true;
        Window.Close();
        return false;
    }
}

// Owned by a single, dedicated Frontier game process. The pipe thread never touches game state.
internal sealed class FrontierStudio
{
    internal Action<string>? RefreshCuts;
    internal Action? RestartGyres;
    string? gyreStatus;
    readonly GameWorld world;
    readonly FrontierRules map;
    readonly Dictionary<string,string> baseline=new();
    readonly Dictionary<string,float> scaleAtLoad=new(StringComparer.OrdinalIgnoreCase);
    readonly AiDifficulty? difficulty;
    readonly Faction enemy;
    Dictionary<string,string> current=new();
    sealed record Pending(StudioFrame Frame,TaskCompletionSource<StudioReply> Done);
    Pending? pending;
    volatile bool disconnected;
    int revision;
    public static bool Allowed(string? mode,bool frontier,bool alternate,FrontierRules rules,string? token)=>
        mode=="frontier" && frontier && !alternate && rules.StudioLive && Guid.TryParseExact(token,"N",out _);

    public FrontierStudio(GameWorld world,FrontierRules map,AiDifficulty? difficulty,Func<string,string> read)
    {
        this.world=world;this.map=map;this.difficulty=difficulty;
        enemy=FrontierOpponent.Opposite(world.PlayerFaction);
        foreach(var name in StudioProtocol.Files)baseline[name]=read(name);
        if(OriginalUnits.Active is {} units)
            foreach(var u in units.Entries)scaleAtLoad[u.Type]=UnitArtRules.ModelScaleFor(u.Type);
        if(difficulty is {} level)
            FrontierOpponent.Spawn(world,enemy,level,map.StudioOpponentDistance,map.Credits,baseline["SkirmishAi.beta.ini"]);
    }

    public float ModelRatio(string type)=>scaleAtLoad.TryGetValue(type,out var initial)&&initial>0?
        UnitArtRules.ModelScaleFor(type)/initial:1;

    public void Connect(string token)=>_ = Task.Run(async ()=>
    {
        try
        {
            using var pipe=new NamedPipeClientStream(".",StudioProtocol.Prefix+token,PipeDirection.InOut,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(12000);
            await StudioProtocol.Send(pipe,new StudioReply(0,true,"五境前哨"),default);
            while(true)
            {
                var frame=await StudioProtocol.Read<StudioFrame>(pipe,default);
                if(frame.Close)break;
                var job=new Pending(frame,new(TaskCreationOptions.RunContinuationsAsynchronously));
                Interlocked.Exchange(ref pending,job);
                var reply=await job.Done.Task;
                await StudioProtocol.Send(pipe,reply,default);
            }
        }
        catch(Exception ex){Console.WriteLine("Studio disconnected: "+ex.Message);}
        finally{disconnected=true;}
    });

    public bool Tick()
    {
        if(disconnected)return false;
        if(Interlocked.Exchange(ref pending,null) is {} request)
            request.Done.TrySetResult(Apply(request.Frame));
        return !disconnected;
    }

    internal StudioReply Apply(StudioFrame frame)
    {
        if(frame.Revision<=revision||frame.Tables==null||frame.Tables.Any(t=>!baseline.ContainsKey(t.Key)||string.IsNullOrWhiteSpace(t.Value)))
            return new(frame.Revision,false,"已拒绝未知配置或过期版本");
        revision=frame.Revision;
        try
        {
            gyreStatus=null;
            Install(frame.Tables,false);
            current=frame.Tables;
            var tank=world.Units.FirstOrDefault(u=>!u.IsDead&&u.Owner==Scenario.PlayerOwner&&u.Type is "gtnk" or "htnk");
            string stats=tank==null?"":$"  ·  坦克 {tank.Hp:0.#}/{tank.MaxHp:0.#}  伤害 {tank.AttackDamage:0.#}";
            return new(revision,true,(current.Count==0?"原始参数":"已更新")+(gyreStatus??stats));
        }
        catch(Exception error)
        {
            try{Install(current,true);}
            catch{disconnected=true;}
            return new(revision,false,"未应用，已回退 · "+error.GetBaseException().Message);
        }
    }

    void Install(Dictionary<string,string> tables,bool force)
    {
        string Read(string key)=>tables.GetValueOrDefault(key)??baseline[key];
        bool Changed(string key)=>force||Read(key)!=(current.GetValueOrDefault(key)??baseline[key]);
        const string actors="OriginalUnits.beta.ini",sites="OriginalBuildings.beta.ini",beta="rulesmd.beta.ini",
            common="rulesmd.ini",art="artmd.ini",policy="SkirmishAi.beta.ini";
        if(Changed(actors)||Changed(sites)||Changed(beta)||Changed(common))
        {
            var next=OriginalUnits.Compose(Read(actors)+"\n"+Read(sites),Read(beta));
            var shared=UnitRules.ParseSections(Read(common));
            var rows=next.Sections;
            // Reuse the real Beta resolver, including original IDs, section aliases and weapon bindings.
            // No regeneration of terrain, GPU resources, units, paths or in-flight projectiles.
            var previousRules=OriginalUnits.Active?.Sections;
            bool ChangedSection(string name)
            {
                var old=previousRules?.GetValueOrDefault(name);
                var now=rows.GetValueOrDefault(name);
                if(old==null || now==null)return old!=now;
                return old.Count!=now.Count || old.Any(pair=>now.GetValueOrDefault(pair.Key)!=pair.Value);
            }
            bool spawn=ChangedSection(GyreSpawnRules.Section),drift=ChangedSection(GyreDriftRules.Section);
            bool audio=ChangedSection(GyreAudioRules.Section);
            bool pull=ChangedSection("SeaGyre")||ChangedSection("ShipWeights");
            var previous=previousRules?.GetValueOrDefault(ModelLayout.Section);
            var layouts=rows.GetValueOrDefault(ModelLayout.Section);
            next.Install();
            InfantryRules.LoadFromSections(rows);
            UnitRules.LoadFromSections(rows);
            if(RefreshCuts!=null)
                foreach(var key in (previous?.Keys.AsEnumerable()??Array.Empty<string>()).Concat(layouts?.Keys.AsEnumerable()??Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase))
                    if(force||previous?.GetValueOrDefault(key)!=layouts?.GetValueOrDefault(key))RefreshCuts(key.ToLowerInvariant());
            WeaponRules.LoadFromSections(rows);
            ProjectileRules.LoadFromSections(rows,WeaponRules.ReferencedProjectiles);
            WarheadRules.LoadFromSections(rows,WeaponRules.ReferencedWarheads);
            MotionBindings.Reset();
            WeatherEvents.Reset();
            foreach(var layer in new[]{shared,rows})
            {
                MotionBindings.Apply(layer);
                WeatherEvents.Apply(layer);
            }
            UnitBarStyle.Active=new UnitBarStyle().Apply(shared).Apply(rows);
            UnitDetailStyle.Active=new UnitDetailStyle().Apply(shared).Apply(rows);
            RankStyle.Active=new RankStyle().Apply(shared).Apply(rows);
            WadingStyle.Active=new WadingStyle().Apply(shared).Apply(rows);
            SnowTrackStyle.Active=new SnowTrackStyle().Apply(shared).Apply(rows);
            if(spawn || drift || pull || audio)
            {
                float radius=NavalRules.Active.Radius;
                NavalRules.Reset();
                var naval=NavalRules.Active;
                naval.Apply(shared);
                naval.Apply(rows);
                bool replace=spawn || radius!=naval.Radius;
                world.Sea?.RebindGyres(world,naval,replace,drift,pull);
                // Reuse the original map exclusions and renderer when re-enabling a disabled gyre.
                if(replace)RestartGyres?.Invoke();
                gyreStatus=!naval.Spawn.Enabled?"  ·  漩涡已关闭":replace?"  ·  已重置漩涡刷新":
                    drift?"  ·  已更新漂移与停留":pull?"  ·  已更新舰船受力":"  ·  已更新漩涡音效";
            }
            world.RefreshStudioUnits();
            world.Fog.FullVisibility=map.Apply(rows).Reveal;
            world.Fog.Recompute(world,Scenario.PlayerOwner);
        }
        if(Changed(art))UnitArtRules.LoadFromIni(Read(art));
        if(Changed(policy)&&difficulty is {} level)
            world.EnemyAi=new SkirmishAi(world,Scenario.EnemyOwner,enemy,level,Read(policy));
    }
}
#endif
