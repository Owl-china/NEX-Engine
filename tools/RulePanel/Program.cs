using System.Text;
using System.Text.RegularExpressions;
namespace Nex.Tools;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool test=args.Contains("--self-test");
        try
        {
            string root=Path.GetFullPath(args.Length>0?args[0]:Environment.CurrentDirectory);
            if(args.Length==0)
                for(var d=new DirectoryInfo(AppContext.BaseDirectory);d!=null;d=d.Parent)
                    if(File.Exists(Path.Combine(d.FullName,"rules","OriginalUnits.beta.ini"))){root=d.FullName;break;}
            if(!test && !File.Exists(Path.Combine(root,"rules","OriginalUnits.beta.ini")))
            {
                string desktop=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"NEX Engine");
                if(File.Exists(Path.Combine(desktop,"rules","OriginalUnits.beta.ini")))root=desktop;
                else
                {
                    using var pick=new FolderBrowserDialog{Description="选择 NEX Engine 工程根目录",ShowNewFolderButton=false};
                    if(pick.ShowDialog()!=DialogResult.OK)return 0;
                    root=pick.SelectedPath;
                }
            }
            if(!File.Exists(Path.Combine(root,"rules","OriginalUnits.beta.ini")))throw new DirectoryNotFoundException("请选择 NEX Engine 工程目录。");
            var store=new Store(root);
            if(test)
            {
                string log=args[2];
                File.WriteAllText(log,Tests(store,Path.GetDirectoryName(Path.GetFullPath(log))!));
                return 0;
            }
            Application.Run(new Editor(store));
            return 0;
        }
        catch(Exception e)
        {
            if(test)File.WriteAllText(args[2],e.ToString());
            else MessageBox.Show(e.Message,"规则面板",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
    static string Tests(Store store,string temp)
    {
        var log=new StringBuilder();
        void Test(bool ok,string name)
        { if(!ok)throw new Exception(name);log.AppendLine("PASS  "+name); }
        log.AppendLine($"sources={store.Files.Count} pages={store.Pages.Count} fields={store.Files.Sum(f=>f.Fields.Count)}");
        Test(store.Files.SelectMany(s=>s.Fields).ToHashSet().SetEquals(store.Pages.SelectMany(p=>p.Fields)),"每个源字段都有面板入口");
        foreach(var group in store.Pages.GroupBy(p=>p.Group))log.AppendLine($"{group.Key} {group.Count()}");
        var dir=Directory.CreateDirectory(Path.Combine(temp,"panel-"+Guid.NewGuid().ToString("N"))).FullName;
        foreach(var file in store.Files)
        {
            var path=Path.Combine(dir,Path.GetRelativePath(store.Root,file.PathName));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.Copy(file.PathName,path);
        }
        var sidebar=Path.Combine(store.Root,@"Nex.Game\CommandSidebar.cs");
        if(File.Exists(sidebar))File.Copy(sidebar,Path.Combine(dir,@"Nex.Game\CommandSidebar.cs"));
        var copy=new Store(dir);
        var tank=copy.Pages.Single(p=>p.Module=="Rules" && p.Code=="MTNK" && p.Group=="载具");
        Field Tank(string k)=>tank.Fields.Single(f=>f.Key==k);
        Test(tank.Title.Contains("灰熊") && copy.Pages.Any(p=>p.Code=="APOC" && p.Title.Contains("天启")),"灰熊与天启映射");
        Test(Tank("FireRecovery").Section=="GTNK" && Tank("Strength").Section=="MTNK","属性来源合并");
        Test(copy.Related(Tank("Primary"))?.Fields.Any(f=>f.Key=="Damage")==true && copy.Options(Tank("Primary")).Length>10,"武器关联与下拉框");
        bool invalid=false;
        try{Tank("Strength").Check("-1");}catch(ArgumentException){invalid=true;}
        Test(invalid,"无效生命值拦截");
        using(var form=new Editor(copy))
        {
            form.CreateControl();
            Test(form.TestSelection(),"中文搜索及属性表显示");
        }
        Test(Tank("Strength").Value=="487","表格输入通过校验并进入保存队列");
        Tank("FireRecovery").Value=Tank("FireRecovery").Check("0.23");
        var ai=copy.Pages.Single(p=>p.Code=="Nightmare" && p.Group=="AI 指挥").Fields.Single(f=>f.Key=="OpeningSeconds");
        ai.Value=ai.Check("53");
        var walk=copy.Files.Single(s=>s.Name=="artmd.ini").Fields.Single(f=>f.Section=="GISequence" && f.Key=="Walk");
        walk.Value=walk.Check("8,5,6");
        string snapshot=copy.Export(dir);
        Test(Store.Modules.All(m=>File.Exists(Path.Combine(snapshot,m+".ini"))) &&
          File.ReadAllText(Path.Combine(snapshot,"Rules.ini")).Contains("Strength=487") &&
          File.ReadAllText(Path.Combine(snapshot,"Art.ini")).Contains("Walk=8,5,6") &&
          File.ReadAllText(Path.Combine(snapshot,"AI.ini")).Contains("OpeningSeconds=53"),"三份 INI 快照与所选值一致");
        var json=copy.Files.First(s=>s.Name=="FlightCrash.json").Fields.First(f=>f.Key=="Rear");
        json.Value=json.Check("0.367");
        string backup=copy.Save(Path.Combine(dir,"history"));
        string export=Path.Combine(temp,"trial-config","rules");
        Directory.CreateDirectory(export);
        foreach(var source in copy.Files.Where(f=>f.Fields.Any(k=>k.Changed)))
            File.Copy(source.PathName,Path.Combine(export,source.Name),true);
        var after=new Store(dir);
        Test(after.Files.SelectMany(f=>f.Fields).Count(f=>f.Section=="MTNK" && f.Key=="Strength" && f.Value=="487")==1,"重新读取单位属性");
        Test(after.RestorePreview(backup)==5,"跨表恢复预览");
        after.Save(Path.Combine(dir,"history"));
        Test(copy.Files.All(f=>f.Bytes.SequenceEqual(File.ReadAllBytes(f.PathName))),"注释、编码与未改数据逐字节还原");
        File.AppendAllText(ai.File.PathName,"\n; external\n");
        bool blocked=false;
        try{copy.Save(Path.Combine(dir,"history"));}catch(IOException){blocked=true;}
        Test(blocked && File.ReadAllBytes(Tank("Strength").File.PathName).SequenceEqual(Tank("Strength").File.Bytes),"冲突中止多文件保存");
        return log.ToString();
    }
}

sealed class Editor:Form
{
    static readonly Color Ink=Color.FromArgb(26,43,61),Sea=Color.FromArgb(0,105,99),Faint=Color.FromArgb(241,245,248);
    static readonly Dictionary<string,string> Labels=new(Store.Eq)
    {
        ["Strength"]="生命值",["Armor"]="装甲",["Primary"]="主武器",["Secondary"]="副武器",["ElitePrimary"]="精英主武器",
        ["EliteSecondary"]="精英副武器",["Cost"]="造价",["Power"]="电力",["Speed"]="移动速度",["Sight"]="视野",
        ["ROT"]="转向速度",["Damage"]="伤害",["ROF"]="射击间隔",["Range"]="射程",["MinimumRange"]="最小射程",
        ["Projectile"]="弹体",["Warhead"]="弹头",["Burst"]="连射数量",["Ammo"]="弹药",["Passengers"]="载员",
        ["Prerequisite"]="建造前置",["BuildLimit"]="建造上限",["BuildTimeMultiplier"]="生产时间倍率",
        ["TechLevel"]="科技等级",["Owner"]="所属国家",["Turret"]="炮塔",["Crusher"]="碾压",["Trainable"]="可晋升",
        ["FireRecovery"]="开火后摇",["FireWindup"]="开火前摇",["RollingTurnDegrees"]="移动转向角",
        ["Name"]="名称",["Targets"]="攻击目标",["SpeedType"]="移动类型",["CellSpread"]="爆炸半径",["Verses"]="装甲伤害倍率",
        ["ThinkSeconds"]="决策间隔（秒）",["WaveSeconds"]="出击间隔（秒）",["OpeningSeconds"]="首波下限（秒）",
        ["ForceLimit"]="兵力上限",["Omniscient"]="全图情报",["ConcurrentTeams"]="并行进攻队",
        ["Squads"]="作战小队",["IncomePercent"]="采矿收益百分数",["WaveMin"]="出击门槛",["WaveMax"]="队伍上限",
        ["RefineryLimit"]="矿厂上限",["WarLimit"]="重工上限",["Personality"]="指挥风格",["SquadPlans"]="可用编组",
        ["StrategySeconds"]="战略评估间隔",["GuardMiners"]="护矿",["AdaptiveStrategy"]="动态战略",
        ["UseInfiltration"]="间谍渗透",["UseCapture"]="工程师占领",["UseRaidTransport"]="运输突袭",
        ["UseLanding"]="两栖登陆",["CombinedArms"]="联合行动",["LearnRoutes"]="战局学习",
        ["HarvestersPerRefinery"]="每矿厂矿车数",["SquadReformRatio"]="重组比例",["HomeGuard"]="留守兵力",
        ["RetreatBelow"]="撤退血量",["ConcurrentRepairs"]="维修并发数",["Enabled"]="启用"
    };
    static string LabelFor(Field f)=>Labels.GetValueOrDefault(f.Key)??(f.Key.Split('.')[0] switch
    {"SquadCore"=>"核心成员","Weight"=>"生产权重","Cap"=>"数量上限","Target"=>"目标价值","Need"=>"需求条件","Plan"=>"战术权重",
     "SquadSupport"=>"支援成员","SquadSize"=>"编制人数",_=>""});
    static string[] Groups=["全部对象","载具","步兵","飞机","海军","建筑","武器","弹头","弹体","超级武器","AI 指挥","技能",
        "世界与系统","地形与火山","生态","坠毁与死亡","美术与动画","操作与键位","共用规则","基础索引"];
    Store data;
    readonly string backups;
    readonly ComboBox groups=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly TextBox search=new(){PlaceholderText="搜索名称、代号或属性"}, filter=new(){PlaceholderText="筛选属性，如 伤害 / Speed"};
    readonly ListBox list=new(){IntegralHeight=false,BorderStyle=BorderStyle.None,ItemHeight=31,HorizontalScrollbar=true};
    readonly DataGridView grid=new(){AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,
        RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.CellSelect,EditMode=DataGridViewEditMode.EditOnEnter,
        BackgroundColor=Color.White,BorderStyle=BorderStyle.None,GridColor=Color.FromArgb(229,235,240),EnableHeadersVisualStyles=false};
    readonly Label title=new(),info=new(),status=new(),count=new();
    string module="Rules";
    readonly Dictionary<string,Button> tabs=new();
    readonly TextBox script=new(){ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Both,WordWrap=false,
        BackColor=Color.FromArgb(28,44,62),ForeColor=Color.FromArgb(220,241,237),Font=new Font("Consolas",10),BorderStyle=BorderStyle.FixedSingle};
    readonly Button review=new(),apply=new();
    bool loading,preview;
    readonly HashSet<Field> refreshLinks=new();
    public Editor(Store store)
    {
        data=store;
        backups=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NexEngine","RulePanel","History",
            data.Root.Replace(':','_').Replace(Path.DirectorySeparatorChar,'_'));
        Text="NEX Studio   ·   调试台     —     "+data.Root;StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        Font=new Font("Microsoft YaHei UI",10);BackColor=Faint;ForeColor=Ink;
        MinimumSize=new Size(970,670);ClientSize=new Size(1240,835);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=4,Padding=new Padding(16)};
        layout.ColumnStyles.Add(new(SizeType.Absolute,270));layout.ColumnStyles.Add(new(SizeType.Percent,100));
        layout.RowStyles.Add(new(SizeType.Absolute,60));layout.RowStyles.Add(new(SizeType.Absolute,56));layout.RowStyles.Add(new(SizeType.Percent,100));layout.RowStyles.Add(new(SizeType.Absolute,48));
        Controls.Add(layout);
        var head=new Panel{Dock=DockStyle.Fill};layout.Controls.Add(head,0,0);layout.SetColumnSpan(head,2);
        head.Controls.Add(new Label{Text="NEX Studio    调试台",Font=new Font(Font.FontFamily,16,FontStyle.Bold),AutoSize=true,Location=new Point(0,10)});
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Right,Width=668,FlowDirection=FlowDirection.RightToLeft};head.Controls.Add(buttons);
        void ActionButton(Button b,string text,Action act,bool accent=false)
        {
            b.Text=text;b.Size=new Size(126,39);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
            b.BackColor=accent?Sea:Color.White;b.ForeColor=accent?Color.White:Ink;
            b.Click+=(_,_)=>Run(act);buttons.Controls.Add(b);
        }
        ActionButton(apply,"输出到 NEX",Save,true);ActionButton(review,"查看改动",Preview);
        ActionButton(new(),"恢复备份",Restore);ActionButton(new(),"重新载入",()=>Reload(true));
        ActionButton(new(),"导出三份 INI",Export);
        var nav=new TableLayoutPanel{ColumnCount=3,RowCount=1,Dock=DockStyle.Fill,Padding=Padding.Empty,Margin=Padding.Empty};
        layout.Controls.Add(nav,0,1);layout.SetColumnSpan(nav,2);
        foreach(var (key,caption) in new[]{("Rules","Rules   ·   规则"),("Art","Art   ·   图像"),("AI","AI   ·   行为")})
        {
            nav.ColumnStyles.Add(new(SizeType.Percent,100f/3));
            var tab=new Button{Text=caption,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,11,FontStyle.Bold),
                Margin=new Padding(0,0,4,8)};
            tab.FlatAppearance.BorderSize=0;nav.Controls.Add(tab);tabs[key]=tab;
            tab.Click+=(_,_)=>Run(()=>Switch(key));
        }
        var left=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),BackColor=Color.White,RowCount=4,ColumnCount=1,Margin=new Padding(0,0,10,0)};
        layout.Controls.Add(left,0,2);
        foreach(int h in new[]{40,41,32,0})left.RowStyles.Add(h==0?new(SizeType.Percent,100):new(SizeType.Absolute,h));
        void Add(TableLayoutPanel p,Control c,int row){c.Dock=DockStyle.Fill;p.Controls.Add(c,0,row);}
        Add(left,groups,0);Add(left,search,1);Add(left,count,2);Add(left,list,3);
        list.ForeColor=Ink;
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),BackColor=Color.White,ColumnCount=1,RowCount=5,Margin=Padding.Empty};
        layout.Controls.Add(body,1,2);
        foreach(int h in new[]{42,40,0,63,131})body.RowStyles.Add(h==0?new(SizeType.Percent,100):new(SizeType.Absolute,h));
        title.Font=new Font(Font.FontFamily,14,FontStyle.Bold);title.AutoEllipsis=true;info.AutoEllipsis=true;info.ForeColor=Sea;info.Padding=new Padding(0,8,0,0);
        Add(body,title,0);Add(body,filter,1);Add(body,grid,2);Add(body,info,3);Add(body,script,4);
        var foot=new Panel{Dock=DockStyle.Fill};layout.Controls.Add(foot,0,3);layout.SetColumnSpan(foot,2);
        var reset=new Button{Text="还原选中项",Dock=DockStyle.Right,Width=145,FlatStyle=FlatStyle.Flat};reset.FlatAppearance.BorderSize=0;
        status.Dock=DockStyle.Fill;status.TextAlign=ContentAlignment.MiddleLeft;foot.Controls.Add(status);foot.Controls.Add(reset);
        reset.Click+=(_,_)=>{if(Current is {} f){grid.CancelEdit();f.Value=f.Original;Render();}};
        grid.ColumnHeadersHeight=36;grid.ColumnHeadersDefaultCellStyle.BackColor=Faint;grid.ColumnHeadersDefaultCellStyle.ForeColor=Ink;
        grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(211,240,234);grid.DefaultCellStyle.SelectionForeColor=Ink;
        grid.RowTemplate.Height=34;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        foreach(var (key,caption,width) in new[]{("prop","属性",31),("value","当前值",27),("original","保存前",18),("source","作用对象",24)})
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name=key,HeaderText=caption,FillWeight=width,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,
                ReadOnly=key!="value",SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.CellValidating+=(_,e)=>{
            if(loading || e.ColumnIndex!=1 || e.RowIndex<0 || grid.Rows[e.RowIndex].Tag is not Field f)return;
            try{
                var next=f.Check(e.FormattedValue?.ToString()??"");
                if(f.Value!=next && Store.Link(f.Key)!=null)refreshLinks.Add(f);
                f.Value=next;PaintChange(grid.Rows[e.RowIndex],f);Summary();Explain();}
            catch(Exception ex){e.Cancel=true;info.Text=ex.Message+"  按 Esc 取消输入。";}};
        grid.CellValueChanged+=(_,e)=>{
            if(loading || e.RowIndex<0 || e.ColumnIndex!=1 || grid.Rows[e.RowIndex].Tag is not Field f)return;
            try
            {
                var next=f.Check(grid.Rows[e.RowIndex].Cells[1].Value?.ToString()??"");
                if(f.Value!=next && Store.Link(f.Key)!=null)refreshLinks.Add(f);
                f.Value=next;PaintChange(grid.Rows[e.RowIndex],f);Summary();UpdateScript();
            }
            catch(ArgumentException ex){info.Text=ex.Message;grid.Rows[e.RowIndex].Cells[1].Value=f.Value;}
        };
        grid.CellEndEdit+=(_,e)=>{if(!loading && e.RowIndex>=0 && grid.Rows[e.RowIndex].Tag is Field f)
            {
                grid.Rows[e.RowIndex].Cells[1].Value=f.Value;
                if(refreshLinks.Remove(f) && IsHandleCreated)BeginInvoke(Render);
            }};
        grid.CurrentCellDirtyStateChanged+=(_,_)=>{if(!loading && grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewComboBoxCell)grid.EndEdit();};
        grid.SelectionChanged+=(_,_)=>Explain();
        grid.DataError+=(_,e)=>{e.ThrowException=false;info.Text=e.Exception?.Message;};
        groups.SelectedIndexChanged+=(_,_)=>Browse();search.TextChanged+=(_,_)=>Browse();
        list.SelectedIndexChanged+=(_,_)=>{if(!loading){preview=false;filter.Clear();Render();}};
        filter.TextChanged+=(_,_)=>Render();
        FormClosing+=(_,e)=>{if(!grid.EndEdit()||!Discard())e.Cancel=true;};
        KeyPreview=true;
        KeyDown+=(_,e)=>{if(e.Control && e.KeyCode==Keys.S){e.SuppressKeyPress=true;Run(Save);}
            if(e.Control && e.KeyCode==Keys.F){e.SuppressKeyPress=true;search.Focus();search.SelectAll();}};
        Switch("Rules");
    }

    void Switch(string key)
    {
        loading=true;module=key;preview=false;
        foreach(var (id,b) in tabs)
        {b.BackColor=id==key?Ink:Color.White;b.ForeColor=id==key?Color.White:Ink;}
        search.Clear();filter.Clear();groups.Items.Clear();
        groups.Items.AddRange(Groups.Where(g=>g==Groups[0]||data.Pages.Any(p=>p.Module==module && p.Group==g)).ToArray());
        groups.SelectedIndex=0;loading=false;
        Browse(key switch{"Rules"=>"MTNK","Art"=>"GI",_=>"Nightmare"});
    }
    void Export()
    {
        using var dialog=new FolderBrowserDialog{Description="选择导出目录。将新建一个文件夹，写入三份包含当前改动的 INI 快照。"};
        if(dialog.ShowDialog()!=DialogResult.OK)return;
        var folder=data.Export(dialog.SelectedPath);
        MessageBox.Show(this,"已导出 Rules.ini、Art.ini、AI.ini。\n"+folder+"\n\n要让游戏使用改动，请点击“输出到 NEX”。","NEX Studio");
    }
    void UpdateScript()
    {
        var fields=grid.Rows.Cast<DataGridViewRow>().Select(r=>r.Tag).OfType<Field>().ToList();
        script.Text=Store.Script(fields);
        if(Current is {} f)
        {
            int ix=script.Text.IndexOf("["+f.Section+"]",StringComparison.Ordinal);
            if(ix>=0)
            {
                int k=script.Text.IndexOf("\n"+f.Key+"=",ix,StringComparison.Ordinal);
                script.Select(k>=0?k+1:ix,0);script.ScrollToCaret();
            }
        }
    }
    Field? Current=>grid.CurrentRow?.Tag as Field;
    void Explain()
    {
        if(loading || Current is not {} f)return;
        string tag=f.File.Name=="rulesmd.ini"?"共用基础层，Beta 可能被覆盖":f.File.Name=="DeathTypes.json"?"回退配置，优先使用 DeathTypes.ini":
            f.File.Name=="keyboardmd.ini"?"默认键位，个人键位优先":f.Hint;
        if(Store.Link(f.Key)!=null)tag="可从下拉框选择引用。关联武器显示在列表下方，修改共享数据会影响所有使用者。";
        else if(f.File.Name=="SkirmishAi.beta.ini" && tag=="")tag="覆盖顺序    全局 → 阵营 → 难度 → 阵营和难度 → 个性。重新开局读取。";
        info.Text=(f.Token==System.Text.Json.JsonTokenType.None?"INI    ":"参数    ")+f.Address+Environment.NewLine+tag;
        UpdateScript();
    }
    static void PaintChange(DataGridViewRow row,Field f)
    {
        row.Cells[1].Style.BackColor=f.Changed?Color.FromArgb(255,238,190):Color.FromArgb(238,249,247);
        row.Cells[1].Style.ForeColor=Sea;
    }
    void Summary()
    {
        int n=data.Changes.Count();
        status.Text=$"{n} 项待保存    ·    {data.Pages.Count} 个对象    ·    Ctrl+S 输出    ·    保存后重新构建并开局";
        apply.Enabled=n>0;review.Text=preview?"返回编辑":$"查看改动  {n}";
    }
    static bool Contains(string text,string term)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
    static bool Match(Field f,string q)=>Contains(f.Key,q)||Contains(LabelFor(f),q)||Contains(f.Section,q)||Contains(f.Value,q)||Contains(f.Hint,q);
    void Browse(string? keep=null)
    {
        if(loading || !grid.EndEdit())return;
        loading=true;preview=false;
        string term=search.Text.Trim();
        var pages=data.Pages.Where(p=>p.Module==module).Where(p=>groups.SelectedIndex==0 || p.Group==groups.Text)
            .Where(p=>Contains(p.Title,term)||Contains(p.Code,term)||p.Fields.Any(f=>Match(f,term)))
            .OrderByDescending(p=>Contains(p.Title,term)).ThenBy(p=>Array.IndexOf(Groups,p.Group)).ThenBy(p=>p.Title).ToArray();
        list.BeginUpdate();list.Items.Clear();list.Items.AddRange(pages);list.EndUpdate();
        if(pages.Length>0)list.SelectedIndex=Math.Max(0,Array.FindIndex(pages,p=>p.Code==keep));
        count.Text=$"匹配 {pages.Length} 个对象";loading=false;Render();
    }
    IEnumerable<(Field F,string Tag)> Rows(Page p)
    {
        foreach(var f in p.Fields.OrderByDescending(f=>Labels.ContainsKey(f.Key)))yield return(f,p.Code);
        if(p.Module=="Art")
        {
            if(p.Fields.LastOrDefault(f=>f.Key=="Sequence") is {} action &&
                data.Pages.FirstOrDefault(link=>link.Module=="Art" && Store.Eq.Equals(link.Code,action.Value)) is {} seq)
                foreach(var f in seq.Fields)yield return(f,action.Value);
            yield break;
        }
        if(p.Group is not ("步兵" or "载具" or "飞机" or "海军" or "建筑" or "武器"))yield break;
        var shown=new HashSet<Page>();
        foreach(var f in p.Fields)
            if(data.Related(f) is {} related && shown.Add(related))
                foreach(var field in related.Fields.Where(x=>x.Module==p.Module).OrderByDescending(x=>Labels.ContainsKey(x.Key)))
                    yield return(field,"共享 · "+related.Code);
    }
    void Render()
    {
        if(loading || !grid.EndEdit())return;
        loading=true;grid.SuspendLayout();grid.Rows.Clear();info.Text="";script.Clear();
        Page? page=list.SelectedItem as Page;
        title.Text=preview?"输出预览    /    全部改动":page==null?"没有匹配的对象":page.Group+"    /    "+page.Title;
        IEnumerable<(Field F,string Tag)> rows=preview?data.Changes.Select(f=>(f,f.Section)):page==null?[]:Rows(page);
        foreach(var (f,tag) in rows)
        {
            if(filter.Text.Length>0 && !Match(f,filter.Text.Trim()))continue;
            string label=LabelFor(f);
            var row=grid.Rows[grid.Rows.Add(label.Length==0?f.Key:label+"  ·  "+f.Key,f.Value,f.Original,tag)];
            row.Tag=f;row.Cells[0].ToolTipText=f.Address+"\n"+f.Hint;
            var options=data.Options(f);
            if(options.Length>0)
            {
                var combo=new DataGridViewComboBoxCell{FlatStyle=FlatStyle.Flat,DisplayStyle=DataGridViewComboBoxDisplayStyle.DropDownButton};
                combo.Items.AddRange(options.Append(f.Value).Distinct().Cast<object>().ToArray());
                row.Cells[1]=combo;combo.Value=f.Value;
            }
            PaintChange(row,f);
        }
        grid.ResumeLayout();loading=false;Summary();UpdateScript();Explain();
    }
    void Run(Action action)
    {
        try{if(grid.EndEdit())action();}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
    bool Discard()=>!data.Changes.Any() || MessageBox.Show(this,"放弃当前未保存的修改？","规则调试台",MessageBoxButtons.YesNo)==DialogResult.Yes;
    void Preview(){preview=!preview;filter.Clear();Render();}
    void Reload(bool ask)
    {
        if(ask&&!Discard())return;
        string? code=(list.SelectedItem as Page)?.Code;
        data=new Store(data.Root);filter.Clear();Browse(code);
    }
    void Save()
    {
        if(!data.Changes.Any())return;
        preview=true;filter.Clear();Render();
        var changes=data.Changes.ToArray();
        string lines=string.Join("\n",changes.Take(9).Select(f=>$"[{f.Section}] {f.Key}    {f.Original}  →  {f.Value}"));
        if(MessageBox.Show(this,$"将向 {data.Root} 输出 {changes.Length} 项，自动备份原数据。共享武器修改会影响所有使用者。\n\n{lines}\n\n确认输出？","输出到 NEX",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        string backup=data.Save(backups);Reload(false);
        status.Text="已输出到 NEX，备份 "+Path.GetFileName(backup)+"。重新构建并开局后生效。";
    }
    void Restore()
    {
        if(data.Changes.Any()){MessageBox.Show("请先保存改动或重新载入。");return;}
        if(!Directory.Exists(backups)){MessageBox.Show("暂无备份。");return;}
        using var dialog=new FolderBrowserDialog{InitialDirectory=backups,Description="选择一个时间戳备份文件夹",ShowNewFolderButton=false};
        if(dialog.ShowDialog()!=DialogResult.OK)return;
        if(!string.Equals(Path.GetDirectoryName(dialog.SelectedPath),backups,StringComparison.OrdinalIgnoreCase))throw new Exception("请选择备份目录中的一个版本。");
        int n=data.RestorePreview(dialog.SelectedPath);
        preview=true;filter.Clear();Render();status.Text=$"载入备份差异 {n} 项。点击“输出到 NEX”后恢复。";
    }
    internal bool TestSelection()
    {
        Switch("Art");
        if(!script.Text.Contains("[GI]") || !script.Text.Contains("[GISequence]"))throw new Exception("Art 关联失败");
        Switch("AI");
        if(!script.Text.Contains("[Nightmare]") || !script.Text.Contains("OpeningSeconds="))throw new Exception("AI 页面缺失");
        Switch("Rules");
        search.Text="灰熊坦克";filter.Text="伤害";
        bool ok=title.Text.Contains("灰熊") && grid.Rows.Cast<DataGridViewRow>().Any(r=>r.Tag is Field{Key:"Damage"});
        filter.Clear();
        var row=grid.Rows.Cast<DataGridViewRow>().First(r=>r.Tag is Field{Key:"Strength"});
        grid.CurrentCell=row.Cells[1];
        grid.BeginEdit(true);
        if(grid.EditingControl is not TextBox box)throw new Exception("未能打开表格编辑器");
        box.Text="487";grid.NotifyCurrentCellDirty(true);
        ok&=grid.EndEdit();
        Preview();
        if(!ok || grid.Rows.Count!=1 || grid.Rows[0].Tag is not Field {Key:"Strength",Value:"487"})
            throw new Exception($"搜索或保存预览异常 ok={ok} rows={grid.Rows.Count} model={((Field)row.Tag!).Value} current={Current?.Key}");
        return true;
    }
}
