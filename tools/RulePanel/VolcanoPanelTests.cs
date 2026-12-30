using System.Globalization;
using System.Text;
using System.Windows.Controls;
using Nex.Core;

namespace Nex.Tools;

static class VolcanoPanelTests
{
    internal static void RoundTrip(string root,StringBuilder log)
    {
        static void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidDataException("火山互动 · "+label);
        }
        // The self-test operates in the disposable settings copy prepared by Program.Tests.
        var folder=Path.Combine(root,"Nex.Game","Assets","Volcanic");
        var atlas=Path.Combine(folder,Guid.NewGuid().ToString("N")+".256.json");
        Store data;
        try
        {
            var png=Path.GetFileNameWithoutExtension(atlas)+".png";
            File.WriteAllText(atlas,$$"""{"file":"{{png}}","sourceSize":[256,256],"frames":[{"i":0}]}""");
            data=new Store(root);
            Check(!data.Files.Any(f=>f.PathName==atlas),"不把火山动画帧当成规则");
            File.WriteAllText(atlas,"""{"eruption":{"frames":30}}""");
            Check(!VolcanoPanel.IsAtlas(atlas),"保留普通 JSON 配置");
        }
        finally{File.Delete(atlas);}
        var file=data.Files.Single(f=>f.Name==VolcanoTuning.FileName);
        var pages=data.Pages.Where(p=>p.Module=="Rules" && p.Group=="地形与火山" && p.SourceName==file.Name).ToArray();
        Check(pages.Length==6 && pages.All(p=>Catalog.Chinese(p.Display)),"六个中文入口");
        var values=new Dictionary<(string,string),string>();
        foreach(var s in VolcanoTuning.Settings)
        {
            var f=pages.Single(p=>p.Code==s.Section).Fields.Single(x=>x.Key==s.Key);
            Check(f.Caption==s.Label && f.Tunable && f.Whole==s.Whole && f.Minimum==s.Min &&
                f.Maximum==s.Max && f.DefaultText==s.Initial,f.Address);
            void Reject(string value)
            {
                try{f.Check(value);}catch(ArgumentException){return;}
                throw new InvalidDataException(f.Address+" 未拦截 "+value);
            }
            string Text(double n)=>n.ToString("0.######",CultureInfo.InvariantCulture);
            Reject(Text(s.Min-1));Reject(Text(s.Max+1));Reject("NaN");
            if(s.Whole)Reject(Text(s.Min+.5));
            string changed=f.Original==Text(s.Min)?Text(s.Max):Text(s.Min);
            values[(s.Section,s.Key)]=f.Value=f.Check(changed);
        }
        int edits=data.Changes.Count();
        Check(edits==VolcanoTuning.Settings.Count,"逐项输入");
        string history=Path.Combine(root,"volcano-history");
        string backup=data.Save(history);
        var reload=new Store(root);
        var fields=reload.Files.Single(f=>f.Name==file.Name).Fields.Where(f=>f.Tunable).ToList();
        Check(fields.Count==edits && fields.All(f=>f.Value==values[(f.Section,f.Key)]),"保存重读");
        var settings=new VolcanoTuning(fields.GroupBy(f=>f.Section).ToDictionary(
            g=>g.Key,g=>g.ToDictionary(f=>f.Key,f=>f.Value,Store.Eq),Store.Eq));
        Check(settings.Damage.UnitDps.ToString(CultureInfo.InvariantCulture)==values[("LavaDamage","UnitDps")] &&
              settings.Flow.SamplesPerTile.ToString(CultureInfo.InvariantCulture)==values[("LavaFlow","SamplesPerTile")],
            "共用读取器");
        Check(reload.RestorePreview(backup)==edits,"恢复预览");
        reload.Save(history);
        Check(file.Bytes.SequenceEqual(File.ReadAllBytes(file.PathName)),"逐字节恢复配置");
        log.AppendLine($"PASS  火山互动 · {pages.Length} 个页面、{edits} 个参数、范围校验、保存、重读及恢复");
    }
}

internal partial class Editor
{
    void TestVolcanoUi(Action<string,int,int> shot)
    {
        ClearStudio();Switch("Rules");
        Groups.SelectedItem="地形与火山";
        foreach(var group in VolcanoTuning.Settings.GroupBy(s=>s.Section))
        {
            var p=data.Index.Get("地形与火山",group.Key,"Rules")!;
            Objects.SelectedItem=p;
            if(!ReferenceEquals(Objects.SelectedItem,p) || !p.Fields.All(f=>editors.GetValueOrDefault(f) is TextBox))
                throw new InvalidDataException("火山调试项未显示 "+group.Key);
            foreach(var s in group)
            {
                var f=p.Fields.Single(x=>x.Key==s.Key);
                var box=(TextBox)editors[f];
                string old=box.Text;
                string next=old==s.Initial?s.Max.ToString(CultureInfo.InvariantCulture):s.Initial;
                box.Text=next;
                if(f.Value!=next)throw new InvalidDataException("火山调试项无法输入 "+s.Key);
                box.Text=old;
            }
            ExplainField(p.Fields.First());
            shot("volcano-"+group.Key,1500,Math.Max(910,480+group.Count()*64));
        }
        if(data.Changes.Any())throw new InvalidDataException("火山界面编辑未还原");
        ClearStudio();Switch("Rules");
    }
}
