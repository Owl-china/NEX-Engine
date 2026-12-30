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

internal sealed record KeyEntry(string Id, string Category, string Name, int Default, int Number)
{
    internal bool Reserved => Category is "联机专用" or "地图编辑" or "开发调试";
}

internal enum SelectionChange { Replace, Add, Toggle }

internal sealed class KeyBindings
{
    private static readonly string UserPath = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "NexEngine", "Beta", "keyboardmd.ini");
    internal static KeyBindings Current { get; } = Load(UserPath);
    internal static KeyBindings Load(string path)
    {
        string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",file));
        // 设置界面可能早于首局打开。沿用引擎的 INI 解析器和本地覆盖顺序。
        var av = new AvionicsRules();
        var drawer = new DrawerRules();
        foreach (string name in new[]{"rulesmd.ini","rulesmd.beta.ini"})
        {
            var file=Path.Combine(AppContext.BaseDirectory,"rules",name);
            if (!File.Exists(file)) continue;
            var sections=UnitRules.ParseSections(File.ReadAllText(file));
            av=av.Apply(sections);
            drawer=drawer.Apply(sections);
        }
        var keys = new KeyBindings(Read("keyboardmd.ini"), Read("KeyCommands.ini"), av, drawer);
        try { if (File.Exists(path)) keys.Restore(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { keys.Warning = "无法读取个人配置，已使用默认键位"; }
        return keys;
    }

    internal readonly List<KeyEntry> Items = new();
    private readonly Dictionary<string,int> codes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int,KeyEntry> actions = new();
    internal readonly IniSection Battle;
    internal readonly float TapTime, ScatterCells, EscortCells;
    internal readonly int RouteLimit;
    private readonly bool toggleBox, toggleClick, keepShift;

    internal SelectionChange Selection(bool box, bool beganWithShift, bool shift, bool control)
    {
        if (shift || keepShift && beganWithShift)
            return (box ? toggleBox : toggleClick) ? SelectionChange.Toggle : SelectionChange.Add;
        // Ctrl 强制攻击和路径命令由原来的按下事件优先消费。
        return !control ? SelectionChange.Replace : box ? SelectionChange.Add : SelectionChange.Toggle;
    }
    internal string Warning { get; private set; } = "";
    internal readonly bool PageAtSidebar, RecentOrderDragGuard, ProtectEmptyTeam;
    internal KeyBindings(string original,string config,AvionicsRules? av=null,DrawerRules? drawer=null)
    {
        var extras = IniFile.ParseText(config);
        Battle = extras.GetSection("Battle")!;
        TapTime = Math.Clamp(float.TryParse(Battle.ReadString("DoubleTapSeconds"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float seconds) && float.IsFinite(seconds)?seconds:.4f,.05f,2);
        ScatterCells = Math.Clamp(Battle.ReadInt("ScatterCells",3),1,32);
        EscortCells = Math.Clamp(Battle.ReadInt("EscortCells",3),1,32);
        RouteLimit = Math.Clamp(Battle.ReadInt("RouteLimit",64),1,256);
        toggleBox = Battle.ReadBool("ShiftToggleBox",true);
        toggleClick = Battle.ReadBool("ShiftToggleClick",true);
        keepShift = Battle.ReadBool("KeepSelectionShift",true);
        var labels = extras.GetSection("Labels")!;
        foreach (var section in new[]{IniFile.ParseText(original).GetSection("Hotkey")!,extras.GetSection("Extra")!})
            foreach (var id in section.Values.Keys)
            {
                var stem = id.TrimEnd("0123456789".ToCharArray());
                int.TryParse(id[stem.Length..],out var n);
                var label = labels.ReadString(stem.TrimEnd('_'),"开发调试|"+id)!.Split('|');
                Items.Add(new(id,label[0],label[1]+(n==0?"":" "+(n==10 && id.StartsWith("Team")?0:n)),section.ReadInt(id),n));
            }
        PageAtSidebar=Battle.ReadBool("PageAtSidebar",true);
        RecentOrderDragGuard=Battle.ReadBool("RecentOrderDragGuard",false);
        ProtectEmptyTeam=Battle.ReadBool("ProtectEmptyTeam",true);
        av??=new();
        drawer??=new();
        var used=Items.Where(i=>i.Default!=0).Select(i=>i.Default).ToHashSet();
        var modifiers=Battle.ReadString("AvFallbackModifiers","256,512,1024,1536")!.Split(',')
            .Select(s=>int.TryParse(s,out int n)?n:0).Where(n=>n is 256 or 512 or 1024 or 768 or 1280 or 1536 or 1792).Prepend(0).ToArray();
        void AddAv(string action,int key)
        {
            string id="NexAv"+action;
            var label=labels.ReadString(id,"盟军航电|"+action)!.Split('|');
            int code=key==0 ? 0 : modifiers.Select(mask=>key|mask).FirstOrDefault(v=>Allowed(v)&&!used.Contains(v));
            if (code!=0) used.Add(code);
            Items.Add(new(id,label[0],label[1],code,0));
        }
        AddAv("Menu", av.KeyMenu);
        AddAv("Radar", av.KeyRadar);
        AddAv("Jam", av.KeyJam);
        AddAv("Hide", av.KeyHide);
        AddAv("Pause", av.KeyPause);
        AddAv("Overlay", av.KeyOverlay);
        AddAv("Mark", av.KeyMark);
        AddAv("Comms", av.KeyComms);
        AddAv("Queue", av.KeyQueue);
        AddAv("Weather", av.KeyWeather);
        AddAv("Weapon", av.KeyWeapon);
        AddAv("Storm", av.KeyStorm);
        AddAv("Chrono", av.KeyChrono);
        AddAv("Drawer", drawer.KeyDrawer);
        Apply(Defaults());
    }

    internal Dictionary<string,int> Defaults() => Items.ToDictionary(i=>i.Id,i=>i.Default,StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,int> Copy() => new(codes,StringComparer.OrdinalIgnoreCase);
    internal int this[string id] => codes.GetValueOrDefault(id);
    internal string Label(string id) => Format(this[id]);
    internal KeyEntry? Resolve(int code) => actions.GetValueOrDefault(code);
    internal bool Pressed(InputState input,string id) => this[id]!=0 && input.PressedChord==this[id];

    // 供既有航电 HUD 和按键处理共用。换局重读规则或保存个人改键后再生成一次。
    private AvionicsRules? avSource, avMapped;
    internal AvionicsRules Avionics(AvionicsRules source)
    {
        if (ReferenceEquals(avSource,source) && avMapped!=null) return avMapped;
        avSource=source;
        return avMapped=source with
        {
            KeyMenu=this["NexAvMenu"],
            KeyRadar=this["NexAvRadar"],
            KeyJam=this["NexAvJam"],
            KeyHide=this["NexAvHide"],
            KeyPause=this["NexAvPause"],
            KeyOverlay=this["NexAvOverlay"],
            KeyMark=this["NexAvMark"],
            KeyComms=this["NexAvComms"],
            KeyQueue=this["NexAvQueue"],
            KeyWeather=this["NexAvWeather"],
            KeyWeapon=this["NexAvWeapon"],
            KeyStorm=this["NexAvStorm"],
            KeyChrono=this["NexAvChrono"],
        };
    }
    internal bool PageKeyEnabled(int chord,bool overScrollableBar) =>
        !PageAtSidebar || (chord&255) is not (Key.Left or Key.Right or Key.Up or Key.Down) || overScrollableBar;
    internal bool BlocksPan(int chord,bool overScrollableBar) =>
        Resolve(chord) is {} entry && (entry.Id is not ("SidebarPageUp" or "SidebarPageDown") ||
            PageKeyEnabled(chord,overScrollableBar));
    internal bool CanStoreTeam(int selectedCount) => !ProtectEmptyTeam || selectedCount>0;

    private void Apply(Dictionary<string,int> draft)
    {
        avSource=avMapped=null;
        codes.Clear();
        actions.Clear();
        foreach (var item in Items)
        {
            int value = draft[item.Id];
            codes.Add(item.Id,value);
            if (value!=0) actions.Add(value,item);
        }
    }

    private void Restore(string text)
    {
        var section = IniFile.ParseText(text).GetSection("Hotkey");
        if (section==null) return;
        var draft = Defaults();
        foreach (var item in Items)
            if (section.ReadString(item.Id) is {} value && int.TryParse(value,out int code) &&
                Allowed(code) && (code!=0 || item.Id!="Options")) draft[item.Id]=code;
        // 新增动作不能让已保存的个人键位整表失效。旧存档占用的新默认键仅解绑新动作。
        foreach(var item in Items)
            if ((item.Id.StartsWith("NexAv",StringComparison.Ordinal) || item.Id.StartsWith("TeamClear_",StringComparison.Ordinal)) &&
                item.Default!=0 && section.ReadString(item.Id)==null &&
                Items.Any(i=>i!=item && draft[i.Id]==item.Default && section.ReadString(i.Id)!=null))
                draft[item.Id]=0;
        if (Unique(draft)) Apply(draft);
        else Warning = "个人配置中有重复绑定，已加载默认键位";
    }

    private static bool Unique(Dictionary<string,int> draft) =>
        draft.Values.Where(k=>k!=0).GroupBy(k=>k).All(g=>g.Count()==1);
    internal bool Save(Dictionary<string,int> draft, string? path=null)
    {
        if (draft.GetValueOrDefault("Options")==0 || !Unique(draft) ||
            Items.Any(i=>!draft.TryGetValue(i.Id,out var v) || !Allowed(v))) return false;
        path ??= UserPath;
        string temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var lines = new StringBuilder("[Hotkey]\n");
            foreach (var item in Items)
                if (draft[item.Id]!=item.Default) lines.AppendLine($"{item.Id}={draft[item.Id]}");
            File.WriteAllText(temp,lines.ToString());
            File.Move(temp,path,true);
            Apply(draft);
            Warning="";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally { try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {} }
    }

    internal static bool Allowed(int code)
    {
        int vk=code&255;
        if(code==0) return true;
        if(code is <0 or >4095 || vk is <8 or 16 or 17 or 18 or 91 or 92 or 93 or 255 ||
            (code&2048)!=0 && vk is not (13 or >=37 and <=40)) return false;
        return !((code&1024)!=0 && vk is 9 or 27 or 32 or 115 ||
                 (code&512)!=0 && vk==27 || (code&1536)==1536 && vk==46);
    }

    internal static string Format(int code)
    {
        if (code==0) return "未绑定";
        int vk=code&255;
        string name=vk switch
        {
            >=48 and <=57 or >=65 and <=90 => ((char)vk).ToString(),
            >=112 and <=135 => "F"+(vk-111), >=96 and <=105 => "Num "+(vk-96),
            8=>"Backspace",9=>"Tab",12=>"Num 5（清除）",13=>(code&2048)!=0?"Num Enter":"Enter",
            19=>"Pause",20=>"Caps Lock",27=>"Esc",32=>"空格",33=>"Page Up",34=>"Page Down",
            35=>"End",36=>"Home",37=>"←",38=>"↑",39=>"→",40=>"↓",45=>"Insert",46=>"Delete",
            106=>"Num *",107=>"Num +",109=>"Num -",110=>"Num .",111=>"Num /",144=>"Num Lock",
            145=>"Scroll Lock",186=>";",187=>"=",188=>",",189=>"-",190=>".",191=>"/",
            192=>"~",219=>"[",220=>"\\",221=>"]",222=>"'",_=>"VK "+vk
        };
        if(vk is >=37 and <=40 && (code&2048)==0) name="Num "+name;
        return ((code&512)!=0?"Ctrl+":"")+((code&1024)!=0?"Alt+":"")+((code&256)!=0?"Shift+":"")+name;
    }
}
#endif
