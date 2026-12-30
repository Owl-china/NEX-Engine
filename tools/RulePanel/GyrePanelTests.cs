using System.Text;
using System.Windows.Controls;
using Nex.Core;

namespace Nex.Tools;

static class GyrePanelTests
{
    public static void RoundTrip(string root,StringBuilder log)
    {
        var panel=new Store(root);
        var file=panel.Files.Single(x=>x.Name=="rulesmd.beta.ini");
        Field Row(string section,string key)=>file.Fields.Single(x=>x.Section==section && x.Key==key);
        static void Require(bool b,string m){if(!b)throw new InvalidDataException("漩涡调试台 · "+m);}
        void Reject(Action act,string label)
        {
            try{act();}catch(ArgumentException){return;}
            throw new InvalidDataException("应拦截无效的"+label);
        }
        const string spawn=GyreSpawnRules.Section, drift=GyreDriftRules.Section;
        const string audio=GyreAudioRules.Section;
        Reject(()=>Row(audio,"Master").Check("1.2"),"漩涡总音量");
        Reject(()=>Row(audio,"MaxShots").Check("2.5"),"短音并发数");
        var seed=Row(spawn,"Seed");
        Reject(()=>seed.Check("1.5"),"刷新种子");
        Reject(()=>Row(drift,"Bend").Check("61"),"最大偏角");
        Reject(()=>Row(drift,"Attempts").Check("0"),"路线数");
        Reject(()=>Row(spawn,"Enabled").Check("maybe"),"开关");
        foreach(var (section,prefix) in new[]{(spawn,"Life"),(spawn,"Gap"),(drift,"Hold"),(drift,"Distance"),(drift,"Speed")})
        {
            var lo=Row(section,prefix+"Min");var hi=Row(section,prefix+"Max");
            lo.Value="2.25"; hi.Value="1";
            Reject(()=>Tuning.Validate(file),prefix);
            lo.Value=lo.Original;hi.Value=hi.Original;
        }
        void Set(string section,string key,string value)
        {
            var f=Row(section,key);
            f.Value=f.Check(value);
        }
        string next=seed.Original=="84935"?"84936":"84935";
        Set(spawn,"Seed",next);
        Set(spawn,"LifeMin","25");
        Set(spawn,"LifeMax","30");
        Set(drift,"HoldMin","1.25");
        Set(drift,"HoldMax","3.5");
        Set(drift,"SpeedMin",".45");
        Set(drift,"SpeedMax","1.25");
        Set(drift,"Chance","83");
        Set(drift,"Enabled","yes");
        Set(audio,"Master",".37");
        Set(audio,"MaxShots","2");
        Set(audio,"StrainLarge",".46");
        int count=panel.Changes.Count();
        string history=Path.Combine(root,"gyre-history");
        string backup=panel.Save(history);
        var saved=new Store(root);
        var keys=saved.Files.Single(x=>x.Name==file.Name).Fields.Where(f=>f.Present&&f.Naval!=null)
            .GroupBy(f=>f.Section).ToDictionary(g=>g.Key,g=>g.ToDictionary(f=>f.Key,f=>f.Value,Store.Eq),Store.Eq);
        var model=new NavalRules();
        model.Apply(keys);
        Require(model.Spawn.Seed==int.Parse(next) && model.Spawn is {LifeMin:25,LifeMax:30} &&
            model.Drift is {Enabled:true,Chance:83,HoldMin:1.25f,HoldMax:3.5f,SpeedMin:.45f,SpeedMax:1.25f},
            "使用游戏读取器回读刷新和漂移设置");
        Require(model.Audio is {Master:.37f,MaxShots:2,StrainLarge:.46f},"实时音效参数回读");
        log.AppendLine($"PASS  漩涡音效 · {GyreAudioRules.Settings.Length} 项、总音量、船型分层和并发限制");
        Require(saved.RestorePreview(backup)==count,"恢复变动数");
        saved.Save(history);
        Require(file.Bytes.SequenceEqual(File.ReadAllBytes(file.PathName)),"保留编码、换行和注释");
        log.AppendLine($"PASS  海洋与舰船 · 漩涡刷新 18 项、漂移 11 项、校验、保存、游戏读取、逐字节恢复，写入 {count} 项");
    }
}

internal partial class Editor
{
    void TestGyreUi(Action<string,int,int> shot)
    {
        static void Check(bool b,string m){if(!b)throw new InvalidDataException("漩涡界面 · "+m);}
        ClearStudio();Switch("Rules");
        Groups.SelectedItem=NavalTuning.Category;
        Check(Objects.SelectedItem is Page {Code:GyreSpawnRules.Section} && Objects.Items.Count>=4,"优先显示随机刷新");
        var spawn=(Page)Objects.SelectedItem;
        Check(spawn.Fields.Count(f=>f.Tunable)==GyreSpawnRules.Settings.Length,"刷新参数数量");
        var input=(TextBox)editors[spawn.Fields.Single(f=>f.Key=="Seed")];
        var original=input.Text;
        input.Text="561826";
        Check(spawn.Fields.Single(f=>f.Key=="Seed").Value=="561826","种子输入");
        input.Text=original;
        ExplainField(spawn.Fields.Single(f=>f.Key=="Randomize"));
        Check(spawn.Fields.All(SupportsTrial),"实时刷新字段");
        shot("gyre-spawn",1510,1460);
        Search.Text="漂移半径";
        Check(Objects.SelectedItem is Page {Code:GyreDriftRules.Section},"按中文字段查找漂移");
        Search.Clear();
        var drift=data.Index.Get(NavalTuning.Category,GyreDriftRules.Section)!;
        Objects.SelectedItem=drift;
        Check(drift.Fields.Count(f=>f.Tunable)==GyreDriftRules.Settings.Length &&
              editors[drift.Fields.Single(f=>f.Key=="Enabled")] is ComboBox,"漂移开关和参数数量");
        Check(drift.Fields.All(SupportsTrial),"实时漂移字段");
        ExplainField(drift.Fields.Single(f=>f.Key=="Chance"));
        shot("gyre-drift",1510,1120);
        var audio=data.Index.Get(NavalTuning.Category,GyreAudioRules.Section)!;
        Objects.SelectedItem=audio;
        Check(audio.Fields.Count(f=>f.Tunable)==GyreAudioRules.Settings.Length &&
            audio.Fields.All(SupportsTrial),"实时调音字段");
        while(moreRows!=null)moreRows.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
        Check(audio.Fields.Where(f=>f.Tunable).All(editors.ContainsKey),"全部漩涡音效输入框均已加载");
        var cap=audio.Fields.Single(f=>f.Key=="MaxShots");
        var channels=(TextBox)editors[cap];
        string initial=channels.Text;
        string replacement=initial=="3"?"2":"3";
        channels.Text=replacement;
        Check(cap.Value==replacement,"音效并发限制输入");
        channels.Text=initial;
        ExplainField(audio.Fields.Single(f=>f.Key=="StrainLarge"));
        shot("gyre-audio",1510,1940);
        Objects.SelectedItem=data.Index.Get(NavalTuning.Category,"SeaGyre")!;
        shot("gyre-force",1510,1000);
        Check(!data.Changes.Any(),"界面测试已还原");
        ClearStudio();Switch("Rules");
    }
}
