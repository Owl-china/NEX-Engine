#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class HotkeyTests
{
    internal static void Run(TestRunner t)
    {
        string folder=Directory.CreateTempSubdirectory("NexBindings").FullName;
        string path=Path.Combine(folder,"test.ini");
        try
        {
            var keys=KeyBindings.Load(path);
            string FileText(string name)=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"rules",name));
            var original=IniFile.ParseText(FileText("keyboardmd.ini")).GetSection("Hotkey")!;
            t.Equal(110,original.Values.Count,"原版 YR 键位数");
            foreach(var (id,value) in original.Values)
            {
                int code=int.Parse(value);
                t.Equal(code,keys[id],"原版默认 "+id);
                t.Equal(id,keys.Resolve(code)?.Id,"反查 "+id);
            }
            foreach(var item in keys.Items)
                t.Check(KeyBindings.Allowed(item.Default) && item.Name!=item.Id,"可显示、可保存 "+item.Id);
            t.Equal("View2",keys.Resolve(113)?.Id,"F2 仍跳转到第二视图");
            t.Equal("NexOceanCompare",keys.Resolve(256+113)?.Id,"Shift+F2 对照综合试验场海面");
            t.Equal("NexInland",keys.Resolve(256+114)?.Id,"Shift+F3 巡览河流与湖泊");
            t.Equal("View3",keys.Resolve(114)?.Id,"F3 仍跳转第三视图");
            var oceanTap=new InputState();
            oceanTap.RecordButton(BattleButton.Hotkey,0,0,256+113);
            t.Check(keys.Pressed(oceanTap,"NexOceanCompare") && !keys.Pressed(oceanTap,"View2"),
                "海洋对照与原视图键独立");
            t.Equal("StopObject",keys.Resolve(Key.S)?.Id,"停止");
            t.Equal("CenterOnRadarEvent",keys.Resolve(Key.Space)?.Id,"空格不抢停止");
            t.Equal("ScreenCapture",keys.Resolve(256+'S')?.Id,"Shift+S");
            t.Equal("TeamCreate_10",keys.Resolve(512+'0')?.Id,"第十组");
            t.Equal("TeamCenter_1",keys.Resolve(1024+'1')?.Id,"Alt+1");
            t.Equal("TeamAddSelect_1",keys.Resolve(256+'1')?.Id,"Shift+1");
            t.Check(!KeyBindings.Allowed(1024+115),"保留系统 Alt+F4");
            t.Check(keys.Resolve(512+'W')?.Reserved==true && keys.Resolve(116)?.Reserved==true,"调试和联机隔离");
            var changed=new KeyBindings(FileText("keyboardmd.ini"),FileText("KeyCommands.ini")
                .Replace("ScatterCells=3","ScatterCells=7").Replace("NexRally=1104","NexRally=0"));
            t.Check(changed.ScatterCells==7 && changed["NexRally"]==0,"INI 覆盖时生效");
            var addOnly=new KeyBindings(FileText("keyboardmd.ini"),FileText("KeyCommands.ini")
                .Replace("ShiftToggleBox=yes","ShiftToggleBox=no")
                .Replace("KeepSelectionShift=yes","KeepSelectionShift=no"));
            t.Check(addOnly.Selection(true,false,true,false)==SelectionChange.Add &&
                addOnly.Selection(true,true,false,false)==SelectionChange.Replace &&
                addOnly.Selection(false,true,true,false)==SelectionChange.Toggle,
                "反选、追加和按下时修饰键可独立配置");
            var draft=keys.Copy();
            draft["StopObject"]='X';
            t.Check(!keys.Save(draft,path) && keys["StopObject"]=='S',"保存拒绝未处理冲突");
            draft["ScatterObject"]=0;
            t.Check(keys.Save(draft,path),"覆盖原键且清除占用");
            t.Equal(3,File.ReadAllLines(path).Length,"仅写差异");
            keys=KeyBindings.Load(path);
            t.Check(keys["ScatterObject"]==0 && keys.Resolve('X')?.Id=="StopObject" && keys.Resolve('S')==null,"读取、清空及旧键释放");
            t.Check(keys.Save(keys.Defaults(),path) && keys.Resolve('S')?.Id=="StopObject","还原默认");
            var editor=new KeyboardEditor(keys,path);
            bool Event(int code=0,int x=0,int y=0)
            {
                var input=new InputState();
                if(code!=0)input.RecordButton(BattleButton.Hotkey,0,0,code);
                else input.RecordButton(BattleButton.LeftDown,169+x,55+y);
                return editor.Update(new OpsCanvas(input,1440,810),input);
            }
            Event(0,660,126+3*43+10);
            Event('X');
            t.Check(keys["StopObject"]=='S',"修改未保存时隔离");
            Event(13);
            t.Check(Event(0,900,634) && KeyBindings.Load(path)["StopObject"]=='X' && keys["ScatterObject"]=='S',"客户端冲突确认、交换并保存");
            editor=new KeyboardEditor(keys,path);
            Event(0,45,633);
            t.Check(Event(27) && keys["StopObject"]=='X',"放弃草稿");
            editor=new KeyboardEditor(keys,path);
            Event(0,45,633);
            t.Check(Event(0,900,635) && keys["StopObject"]=='S' && File.ReadAllLines(path).Length==1,"客户端恢复全部默认");
            File.WriteAllText(path,"[Hotkey]\nOptions=0\nStopObject=88\n");
            keys=KeyBindings.Load(path);
            t.Check(keys["Options"]==27 && keys["StopObject"]=='S' && keys.Warning!="","无效配置回退");
            var tap=new InputState();
            tap.RecordButton(BattleButton.Hotkey,0,0,2085);
            tap.RecordButton(BattleButton.KeyRelease,0,0,2085);
            t.Equal(2085,tap.PressedChord,"同帧按下松开仍可录入");
            int count=0;
            tap.DispatchBattleButtons(b=>{if(b==BattleButton.Hotkey && keys.Resolve(tap.EventChord)?.Id=="SidebarPageUp")count++;});
            t.Check(count==1 && tap.PressedChord==0,"事件只消费一次");
        }
        finally { if(File.Exists(path)) File.Delete(path);Directory.Delete(folder); }
        var w=new GameWorld(36,36);
        var u=w.Spawn("gtnk",0,4.5f,4.5f,0);
        w.Select(u);
        w.AssignControlGroup(10);
        t.Equal(10,w.ControlGroupIndexOf(u),"编队 0 徽记");
        w.OrderRoute(new[]{u},new[]{(9.5f,4.5f),(9.5f,10.5f)},false);
        for(int i=0;i<900;i++)w.Update(BattleClock.Step);
        t.Check(!w.HasTacticalOrder(u) && Math.Abs(u.Y-10.5f)<1,"规划路点依次完成");
        w.OrderGuard(u,null,3);
        t.Check(w.HasTacticalOrder(u),"警戒");
        w.OrderMove(u,19,19);
        t.Check(!w.HasTacticalOrder(u),"新命令打断警戒");
        w.OrderRoute(new[]{u},new[]{(15f,15f)},true);
        w.OrderStop(u);
        t.Check(!w.HasTacticalOrder(u) && u.State==UnitState.Idle,"停止能取消攻击移动");
    }
}
#endif
