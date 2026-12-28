#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

internal sealed class KeyboardEditor
{
    private const int Rows=9;
    private readonly KeyBindings map;
    private readonly string? path;
    private Dictionary<string,int> draft;
    private readonly string[] categories;
    private KeyEntry[] rows=Array.Empty<KeyEntry>();
    private int category,first,index,pending;
    private bool listening;
    private KeyEntry? conflict;
    private string message;
    private KeyEntry Selected => rows[index];
    internal KeyboardEditor(KeyBindings map,string? path=null)
    {
        this.path=path;
        this.map=map;
        draft=map.Copy();
        message=map.Warning;
        categories=map.Items.Select(i=>i.Category).Distinct().OrderBy(s=>s switch {
            "作战指令"=>0,"部队选择"=>1,"部队编队"=>2,"界面与镜头"=>3,"生产侧栏"=>4,
            "NEX 技能"=>5,"NEX 工具"=>6,"联机专用"=>7,"地图编辑"=>8,_=>9 }).ToArray();
        Switch(0);
    }
    private void Switch(int n)
    {
        category=(n+categories.Length)%categories.Length;
        rows=map.Items.Where(i=>i.Category==categories[category]).ToArray();
        first=index=0;
    }
    private void Choose(int code)
    {
        if(!KeyBindings.Allowed(code)){message="系统保留组合键，请重新按键";return;}
        if(code==0 && Selected.Id=="Options"){message="游戏选项必须保留一个按键";return;}
        listening=false;
        pending=code;
        conflict=code==0?null:map.Items.Find(i=>i!=Selected && draft[i.Id]==code);
        if(conflict==null) draft[Selected.Id]=code;
        else if(conflict.Id=="Options" && draft[Selected.Id]==0)
        { conflict=null; message="请先为游戏选项分配其他按键"; }
    }

    internal bool Update(OpsCanvas g,InputState input)
    {
        float x=g.W/2-551,y=g.H/2-350;
        bool Click(float a,float b,float w,float h=42)=>input.LeftPressed && g.Hit(x+a,y+b,w,h);
        int key=input.PressedChord;
        if(conflict!=null)
        {
            if(Click(554,374,196)||key==13)
            {
                draft[conflict.Id]=draft[Selected.Id];
                draft[Selected.Id]=pending;
                conflict=null;
            }
            else if(Click(352,374,188)||key==27||input.RightPressed) conflict=null;
            return false;
        }
        if(listening)
        {
            if(input.RightPressed || Click(872,523,195)) {listening=false;message="";}
            else if(key!=0) {message=""; Choose(key);}
            return false;
        }
        if(key==27 || Click(716,620,145,54)) return true;
        if(Click(875,620,192,54))
        {
            if(map.Save(draft,path))return true;
            message="无法保存，请检查配置目录权限";
            return false;
        }
        if(Click(32,620,192,54)){draft=map.Defaults();message="";return false;}
        if(key is 37 or 2085 or 39 or 2087)Switch(category+((key&255)==37?-1:1));
        for(int i=0;i<categories.Length;i++)
            if(Click(32,103+i*47,192)){Switch(i);message="";return false;}
        int step=(key==34?Rows:key==33?-Rows:(key&255)==38?-1:(key&255)==40?1:0)-Math.Sign(input.WheelDelta)*3;
        if(Click(970,86,42,32))step=-Rows;
        if(Click(1020,86,42,32))step=Rows;
        if(step!=0)
        {
            index=Math.Clamp(index+step,0,rows.Length-1);
            first=Math.Clamp(first+step,0,Math.Max(0,rows.Length-Rows));
            first=Math.Clamp(first,Math.Max(0,index-Rows+1),index);
        }
        for(int i=0;i<Rows && first+i<rows.Length;i++)
            if(Click(252,126+i*43,812,41))
            {
                index=first+i;
                listening=Click(566,126+i*43,235,41);
                message="";
                return false;
            }
        if(key==13 || Click(872,523,195)){listening=true;message="";}
        if(key==46 || Click(726,523,132)){message="";Choose(0);}
        if(Click(560,523,152)){message="";Choose(Selected.Default);}
        return false;
    }

    internal void Draw(OpsCanvas g)
    {
        float x=g.W/2-551,y=g.H/2-350;
        g.Box(0,0,g.W,g.H,Night,.8f);
        g.Box(x,y,1102,700,Night,.99f);
        g.Corners(x,y,1102,700,Ice,20);
        g.Text("自定义快捷键",x+32,y+20,31,Snow);
        int changed=map.Items.Count(i=>draft[i.Id]!=i.Default);
        g.Text($"原版默认    /    已修改 {changed} 项",x+1066,y+33,16,changed==0?Mist:Amber,1,1);
        g.Line(x+32,y+76,x+1067,y+76,Mist,.35f);
        for(int i=0;i<categories.Length;i++)
            g.Option(categories[i],x+32,y+103+i*47,192,42,category==i,Ice,18);
        g.Text("指令",x+268,y+90,16,Mist);
        g.Text("当前按键",x+680,y+90,16,Ice,1,.5f);
        g.Text("默认按键",x+888,y+90,16,Mist,1,.5f);
        g.Option("↑",x+970,y+86,42,32,false,Ice);
        g.Option("↓",x+1020,y+86,42,32,false,Ice);
        for(int i=0;i<Rows && i+first<rows.Length;i++)
        {
            float t=y+126+i*43;
            var item=rows[first+i];
            int code=draft[item.Id];
            bool sel=first+i==index,hot=g.Hit(x+252,t,812,41);
            g.Box(x+252,t,812,41,sel?Ice:Steel,sel?.14f:hot?.91f:.43f);
            if(sel)g.Box(x+252,t,3,41,Ice);
            g.Text(item.Name,x+268,t+8,18,sel?Snow:Mist,1,0,284);
            g.Box(x+566,t+4,235,33,Night,.69f);
            g.Text(sel && listening?"请按下新键…":KeyBindings.Format(code),x+680,t+9,17,
                sel && listening || code!=item.Default?Amber:Ice,1,.5f,226);
            g.Text(KeyBindings.Format(item.Default),x+888,t+9,16,Mist,1,.5f,161);
        }
        g.Text($"{index+1}  /  {rows.Length}     {Selected.Id}",x+258,y+534,15,Mist,1,0,286);
        g.Option("恢复此项",x+560,y+523,152,42,false,Ice);
        g.Option("清除",x+726,y+523,132,42,false,Ice);
        g.Option(listening?"取消录入":"修改按键",x+872,y+523,195,42,true,Ice);
        string hint=message!=""?message:listening?"按下新组合键，可使用 Ctrl、Alt、Shift。右键取消录入。":
            Selected.Reserved?"此分类仅保存绑定，当前单机对战不执行这些指令。":"点击当前按键修改，滚轮浏览。按 Enter 录入，Delete 清除，Esc 放弃更改。";
        g.Text(hint,x+256,y+575,16,message!=""?Red:listening||Selected.Reserved?Amber:Mist,1,0,816);
        g.Option("全部恢复默认",x+32,y+620,192,54,false,Amber,17);
        g.Option("取消",x+716,y+620,145,54,false,Ice,18);
        g.Primary("保存并返回",x+875,y+620,192,Ice);
        if(conflict is {} other)
        {
            g.Box(x,y,1102,700,Night,.85f);
            g.Box(x+244,y+233,614,218,Steel);
            g.Corners(x+244,y+233,614,218,Amber);
            g.Text("按键已占用",x+551,y+252,25,Amber,1,.5f);
            g.Text($"{KeyBindings.Format(pending)} 已分配给「{other.Name}」",x+551,y+299,18,Snow,1,.5f,574);
            g.Text($"确认后「{other.Name}」将改为 {KeyBindings.Format(draft[Selected.Id])}",x+551,y+329,16,Mist,1,.5f,574);
            g.Option("取消",x+352,y+374,188,42,false,Ice);
            g.Option("确认换键",x+554,y+374,196,42,true,Amber);
        }
    }
}
#endif
