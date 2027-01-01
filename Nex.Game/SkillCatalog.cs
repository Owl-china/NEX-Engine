#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

public enum SkillCommand
{
    Move, Stop, Attack, Deploy, Unload, Dive, Disguise, Loadout, Deck, Cycle,
    Harvest, Capture, Infiltrate, Repair, Sell, Rally, Pack, Build, Defense, Launch, MotionSkill, Produce, OpenSet, Back, Cancel, Nothing
}

public sealed record SkillButton(SkillCommand Command, string Name, string Tip, int Key,
    SkillCommand Icon, string? Product = null)
{
    public string Id { get; init; } = "";
    public int Slot { get; init; }
    public CommandSet? Set { get; init; }
    public string? Destination { get; init; }
    public bool Navigation => Command is SkillCommand.OpenSet or SkillCommand.Back or SkillCommand.Cancel or SkillCommand.Nothing;
    public string KeyLabel => Key == 32 ? "空格" : Key == 0 ? "" : ((char)Key).ToString();
}

// 配置只负责授权、排布和显示。最终仍需校验实例能力和状态。
public sealed class SkillCatalog
{
    private readonly IniFile _ini;
    private readonly Dictionary<(string Type,bool Building,string Page),SkillButton[]> _cache = new();
    private readonly Dictionary<string,CommandSet> _sets = new(StringComparer.OrdinalIgnoreCase);
    public int FocusKey { get; }
    public bool ClickUnload { get; }
    public bool PrimaryExitCursor { get; }
    public string PrimaryExitSound { get; }
    public float PrimaryExitVolume { get; }
    public bool SpyAppearance { get; }
    public bool CopyFriendly { get; }
    public int ActionLineFrames { get; }

    public SkillCatalog(string text)
    {
        // Kratos INIs allow trailing semicolon comments.
        _ini = IniFile.ParseText(string.Join("\n",Array.ConvertAll(text.Split('\n'),
            line => line.IndexOf(';') is int p && p >= 0 ? line[..p] : line)));
        var pointer = _ini.GetSection("BattlePointer");
        ClickUnload = pointer?.ReadBool("ClickUnload") ?? false;
        PrimaryExitCursor = pointer?.ReadBool("PrimaryExitCursor",true) ?? true;
        PrimaryExitSound = pointer?.ReadString("PrimaryExitSound") ?? "EVA_PrimaryBuildingSelected";
        PrimaryExitVolume = Math.Clamp(pointer?.ReadInt("PrimaryExitVolume",85) ?? 85,0,100)/100f;
        SpyAppearance = pointer?.ReadBool("SpyAppearance") ?? false;
        CopyFriendly = pointer?.ReadBool("CopyFriendly") ?? false;
        ActionLineFrames = Math.Clamp(pointer?.ReadInt("ActionLineFrames",25) ?? 25,0,900);
        FocusKey = Math.Clamp(_ini.GetSection("SkillUI")?.ReadInt("UI.FocusKey",192) ?? 192,1,255);
    }
    public static SkillCatalog Load() => new(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules","Skills.ini")));
    public bool ShowProducts(string type) => _ini.GetSection(type)?.ReadBool("UI.Products",true) ?? true;
    private static string[] Names(string? csv) => (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public IReadOnlyList<SkillButton> For(string type, bool building, string? page = null)
    {
        string fallback = building ? "DefaultStructure" : "DefaultUnit";
        var section = _ini.GetSection(type);
        var key = (section?.Name ?? fallback, building, page ?? "");
        if (_cache.TryGetValue(key, out var known)) return known;
        string Read(string field) => section?.ReadString(field) ?? _ini.ReadString(fallback,field) ?? "";
        var skills = new HashSet<string>(Names(Read("Skills")), StringComparer.OrdinalIgnoreCase);
        var list = new List<SkillButton>();
        foreach (var id in Names(page ?? Read("UI.CommandSets")))
        {
            var source = _ini.GetSection(id);
            if (source == null || source.ReadBool("UI.IsGlobal")) continue;
            if (!_sets.TryGetValue(id,out var set)) _sets[id] = set = new CommandSet(source);
            for (int slot=1; slot<=32; ++slot)
                foreach (var button in Names(source.ReadString("UI.Slot"+slot))) Add(button,slot);
            foreach (var button in Names(source.ReadString("UI.Buttons"))) Add(button,0);

            void Add(string name,int slot)
            {
                if (_ini.GetSection(name) is not {} button) return;
                SkillCommand cmd;
                string? target = null;
                string? label = button.ReadString("UI.Text");
                switch (button.ReadString("UI.Action")?.ToUpperInvariant())
                {
                    case "OPENSET":
                        cmd = SkillCommand.OpenSet;
                        target = button.ReadString("UI.CommandSet");
                        if (target == null || _ini.GetSection(target) == null) return;
                        break;
                    case "BACK": case "CANCEL":
                        if (page == null) return;
                        cmd = string.Equals(button.ReadString("UI.Action"),"Back",StringComparison.OrdinalIgnoreCase)
                            ? SkillCommand.Back : SkillCommand.Cancel;
                        break;
                    case "NOTHING": case "CHANNELTOGGLEPAUSE": case "CHANNELCANCEL":
                        cmd = SkillCommand.Nothing;
                        break;
                    default:
                        if (button.ReadString("UI.Skill") is not string skill || !skills.Contains(skill)) return;
                        var def = _ini.GetSection(skill);
                        if (def?.ReadString("Skill.Name") is not string title ||
                            !Enum.TryParse(def.ReadString("Skill.Command"),true,out cmd) ||
                            !Enum.IsDefined(cmd) || cmd >= SkillCommand.Produce) return;
                        label = title;
                        break;
                }
                label ??= name;
                string hotkey = button.ReadString("UI.Hotkey")?.ToUpperInvariant() ?? "";
                int vk = hotkey == "SPACE" ? 32 : hotkey.Length == 1 && hotkey[0] is >= 'A' and <= 'Z' ? hotkey[0] : 0;
                if (vk is 'A' or 'S' or 'G' || cmd == SkillCommand.Nothing) vk = 0;
                if (!Enum.TryParse<SkillCommand>(button.ReadString("UI.Icon"),true,out var icon) || !Enum.IsDefined(icon))
                    icon = cmd;
                string tip = button.ReadString("UI.Description") ?? button.ReadString("UI.Text") ?? label;
                list.Add(new(cmd,label,tip,vk,icon) { Id=button.Name, Set=set, Slot=slot, Destination=target });
            }
        }
        return _cache[key] = list.ToArray();
    }

    public static bool Supports(Unit u, SkillCommand cmd) => cmd switch
    {
        SkillCommand.MotionSkill => u.HasMotionSkill,
        SkillCommand.Move => true,
        SkillCommand.Stop => !u.IsAircraft,
        SkillCommand.Attack => (u.Type != ProductCatalog.HarvesterType || u.AttackDamage > 0) &&
            (u.HasStrikeGroup || u.AttackDamage > 0 || u.HasC4 || u.IsMindController || u.HasAntiAirWeapon),
        SkillCommand.Deploy => u.IsHelicopter || u.CanDeploy,
        SkillCommand.Unload => u.CargoCapacity > 0,
        SkillCommand.Dive => u.IsSubmarine,
        SkillCommand.Disguise => u.CanDisguiseAsTree,
        SkillCommand.Loadout or SkillCommand.Cycle => u.IsAircraft &&
            (u.HasAmmoReadout || u.GroundAmmoMax > 0 && u.AirAmmoMax > 0),
        SkillCommand.Deck => GameWorld.IsCarrier(u),
        SkillCommand.Harvest => u.Type == ProductCatalog.HarvesterType,
        SkillCommand.Capture => u.Type == ProductCatalog.EngineerType,
        SkillCommand.Infiltrate => u.IsInfiltrator,
        _ => false
    };

    public static bool Factory(Structure s) => ProductCatalog.ForFactory(BuildingCatalog.FactoryKind(s.Type)).Length > 0;
    public static bool Supports(Structure s, SkillCommand cmd) => cmd switch
    {
        SkillCommand.Repair or SkillCommand.Sell => true,
        SkillCommand.Build or SkillCommand.Defense or SkillCommand.Pack => BuildingCatalog.IsConstructionYard(s.Type),
        SkillCommand.Rally => Factory(s),
        SkillCommand.Launch => GameWorld.IsSuperWeaponStructure(s.Type),
        _ => false
    };

    public static bool Eligible(Unit u, int owner) => u.Owner == owner && u.Selectable && !u.IsLoaded && !u.IsCrashing;

    public static string? Blocked(Unit u, SkillCommand cmd)
    {
        if (u.InMotion) return "位移中";
        if (u.IsDeployTransactional) return "正在展开或收起";
        return cmd switch
        {
            SkillCommand.MotionSkill when u.IsDeployed || u.IsFlipped => "当前姿态无法位移",
            SkillCommand.Move when u.IsDeployed => "请先收起部署",
            SkillCommand.Deploy when u.IsHelicopter && u.IsLanding => "正在降落",
            SkillCommand.Unload when u.Cargo.Count == 0 => "没有乘员",
            SkillCommand.Unload when u.IsUnloading => "正在卸载",
            SkillCommand.Unload when u.IsHelicopter && (u.IsAirborne || u.IsLanding) => "请先着陆",
            SkillCommand.Loadout when u.IsAirborne || u.ParkedPadIndex < 0 => "请先停靠机位",
            _ => null
        };
    }

    public bool CanExecute(Unit u, int owner, SkillCommand cmd, string? page = null)
    {
        if (!Eligible(u, owner) || !Supports(u, cmd) || Blocked(u, cmd) != null) return false;
        foreach (var button in For(u.Type,false,page))
            if (button.Command == cmd) return true;
        return false;
    }
}
#endif
