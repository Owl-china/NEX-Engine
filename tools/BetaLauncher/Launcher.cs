using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;

sealed class Launcher : Form {
    static readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string game = Path.Combine(root, "Game");
    static readonly string reports = Path.Combine(root, "测试报告");
    static readonly string[] modes = {"provingground", "perf", "menu"};
    static readonly string[] titles = {"综合试验场","坦克压测","主菜单"};
    static readonly string[] levels = {"Auto","VeryLow","Low","Medium","High","Ultra"};
    static readonly string[] names = {"自动推荐","极低","低","中","高","超高"};
    readonly ComboBox quality = new ComboBox();
    readonly Label status;
    bool busy;
    static Color ink = Color.FromArgb(16,29,39), mint=Color.FromArgb(98,230,196), muted=Color.FromArgb(171,196,209);
    Label Caption(string text, int x,int y,int w,int h,int size,Color color) {
        Label l = new Label {Text=text, Bounds=new Rectangle(x,y,w,h), Font=new Font("Microsoft YaHei UI",size,FontStyle.Regular,GraphicsUnit.Pixel),ForeColor=color, TextAlign=ContentAlignment.MiddleLeft};
        Controls.Add(l); return l;
    }
    Button ActionButton(string text,int x,int y,int w,bool primary) {
        var b=new Button {Text=text, Bounds=new Rectangle(x,y,w,46),FlatStyle=FlatStyle.Flat,BackColor=primary?mint:Color.FromArgb(37,58,73),ForeColor=primary?ink:Color.White,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;Controls.Add(b);return b;
    }
    Launcher() {
        Text="NEX Engine   /   Beta  2026.12.24";
        Font=new Font("Microsoft YaHei UI",15,FontStyle.Regular,GraphicsUnit.Pixel);
        BackColor=ink; ClientSize=new Size(566,408);StartPosition=FormStartPosition.CenterScreen;
        MaximizeBox=false; FormBorderStyle=FormBorderStyle.FixedSingle;
        Caption("NEX    /    BETA     •     WIN 64",26,17,350,25,14,mint);
        Caption("性能测试",24,44,300,48,30,Color.White);
        Caption("画质",337,55,52,30,15,muted);
        quality.DropDownStyle=ComboBoxStyle.DropDownList;
        quality.Bounds=new Rectangle(390,55,148,32);quality.Items.AddRange(names);quality.SelectedIndex=0; Controls.Add(quality);
        string[] desc={"先测这项。移动镜头、缩放并观察海岸。","双方各 2,000 辆坦克同时交火。","自由体验，画质以游戏内设置为准。"};
        for(int i=0;i<3;i++) {
            int choice=i;
            ActionButton(titles[i],26,110+i*62,145,i==0).Click+=delegate{Run(choice);};
            Caption(desc[i],188,110+i*62,368,46,15,Color.White);
        }
        Caption("建议每项测试 60 秒。F9 显隐面板，Alt + F4 退出并生成本地报告。",26,290,525,36,14,muted);
        status=Caption("报告仅保存在本机，可自行发给开发者。",26,336,357,54,14,mint);
        ActionButton("打开测试报告",393,340,145,false).Click+=delegate{
            try {Directory.CreateDirectory(reports); Process.Start("explorer.exe", "\""+reports+"\"");}
            catch(Exception ex){MessageBox.Show(ex.Message);}
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
    }
    async void Run(int mode) {
        if(busy)return;
        busy=true;
        int q=quality.SelectedIndex;
        foreach(Control c in Controls)if(!(c is Label))c.Enabled=false;
        status.Text="正在运行"+titles[mode]+"，退出游戏后显示结果。";
        try {status.Text=await Task.Run(()=>Measure(mode,q));}
        catch(Exception ex){status.Text="未能完成测试，请检查解压目录和写入权限。";MessageBox.Show(ex.Message,"NEX Beta");}
        finally {busy=false;foreach(Control c in Controls)c.Enabled=true;Activate();}
    }
    internal static string Measure(int mode,int q) {
        Directory.CreateDirectory(reports);
        foreach(string f in new[]{"Nex.exe","coreclr.dll","Assets/YR/ra2.mix","Assets/YR/ra2md.mix","rules/Skills.ini"})
            if(!File.Exists(Path.Combine(game,f)))throw new IOException("缺少 Game/"+f+"，请完整解压压缩包后重试。");
        string log=Path.Combine(game,"battle-perf.log"),crash=Path.Combine(game,"crash.log");
        var last=File.GetLastWriteTimeUtc(crash);
        var start=DateTime.Now;
        string report=Path.Combine(reports,start.ToString("yyyyMMdd-HHmmss-fff")+"-"+titles[mode]+".txt");
        var info=new ProcessStartInfo(Path.Combine(game,"Nex.exe"),"--mode "+modes[mode]) {WorkingDirectory=game,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        var env=info.EnvironmentVariables;
        env["RA2_DIR"]=Path.Combine(game,"Assets","YR");env["NEX_PERF"]="1";env["NEX_PERF_HUD"]="1";env["NEX_FPS"]="160";env["NEX_STRESS"]="2000";
        if(mode==2)env.Remove("NEX_QUALITY");else env["NEX_QUALITY"]=levels[q];
        var result=new StringBuilder();
        result.AppendLine("NEX Engine  /  Beta 2026.12.24  /  Windows x64");
        result.AppendLine(titles[mode]+"    "+(mode==2?"游戏内设置":names[q])+"    "+start.ToString("yyyy-MM-dd HH:mm:ss")+"    初始帧率上限 160");
        try {result.AppendLine("CPU  "+Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",""));}catch{}
        int pid,code;
        string stdout;
        using(var p=Process.Start(info)){
            pid=p.Id;stdout=p.StandardOutput.ReadToEnd();p.WaitForExit();code=p.ExitCode;
        }
        foreach(string line in stdout.Split('\n'))if(line.StartsWith("D3D12 |")||line.StartsWith("Quality "))result.AppendLine(line.Trim());
        bool failed=code!=0||last!=File.GetLastWriteTimeUtc(crash);
        if(failed){
            result.AppendLine("异常退出或场景加载失败。退出码 "+code);
            if(last!=File.GetLastWriteTimeUtc(crash) && File.Exists(crash))result.AppendLine("错误类型 "+File.ReadLines(crash).FirstOrDefault().Split(':')[0].Split(' ')[0]);
        }
        var lines=File.Exists(log)?File.ReadLines(log).Where(x=>x.Contains(" pid="+pid+" ")).Where(x=>{DateTime t;return DateTime.TryParse(x.Split(' ')[0],out t)&&t>=start.AddSeconds(-1);}).ToArray():new string[0];
        var fps=lines.Select(x=>Regex.Match(x,@"(\d+) FPS")).Where(m=>m.Success).Select(m=>int.Parse(m.Groups[1].Value)).ToArray();
        string summary=fps.Length==0?"未记录到战场帧率":string.Format("共 {0} 次采样，平均 {1:F1} FPS，最低 {2} FPS",fps.Length,fps.Average(),fps.Min());
        result.AppendLine(summary).AppendLine("统计使用每个采样时段的平均 FPS。最低值为最低时段均值。").AppendLine();
        foreach(string line in lines)result.AppendLine(line.Substring(line.IndexOf("load=")>=0?line.IndexOf("load="):0));
        File.WriteAllText(report,result.ToString(),Encoding.UTF8);
        return failed?"发生异常，请查看报告及 Game\\crash.log。":summary+"\r\n已保存报告。";
    }
    [STAThread] static void Main(){
        bool first;
        using(var mutex=new System.Threading.Mutex(true,"Local\\NEXTest20261224",out first)){
            if(!first){MessageBox.Show("测试启动器已在运行。");return;}
            Application.EnableVisualStyles(); Application.Run(new Launcher());
        }
    }
}
