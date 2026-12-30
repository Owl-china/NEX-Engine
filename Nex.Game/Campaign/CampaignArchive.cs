#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Linq;
using Nex.Engine;
using static Nex.App.OpsCanvas;

namespace Nex.App;

internal sealed class CampaignArchive(CampaignLibrary library):IDisposable
{
    private sealed record Row(string Name,string Body,string Detail="",CampaignVoice? Voice=null,CampaignFilm? Film=null);
    private static readonly string[] Tabs=["任务简报","关卡文本","本关影片","本关语音","副官语音","对白库","影片库","文本库"];
    private const int Page=8;
    private const int Lines=13;
    private readonly CampaignPlayer player=new(library);
    private CampaignMission? current;
    private bool deploying;
    private Row[] rows=[],all=[];
    private int tab,selected,offset;
    private string query="";
    private string[] body=[];
    internal bool Active=>current!=null;
    private Row? Selected=>rows.Length==0 ? null : rows[selected];

    internal void Open(CampaignMission entry)
    {
        current=entry;
        Show(0);
    }

    internal bool Deploy(CampaignMission entry)
    {
        if(!library.PlayOpening || entry.Reels.FirstOrDefault(r=>r.Opening) is not {} opening)return false;
        current=entry;
        deploying=true;
        player.Play(opening.Film);
        return true;
    }

    private void Show(int next)
    {
        var m=current!;
        var edition=m.Edition;
        tab=(next+Tabs.Length)%Tabs.Length;
        query="";
        Row Audio(CampaignVoice v)
        {
            string side=v.Side switch{"Allied"=>"盟军","Russian"=>"苏军","Yuri"=>"尤里",_=>"对白"};
            string caption=edition.Caption(v)??"";
            return new(caption.Length>0?caption.Split('\n')[0]:v.Event,
                string.Join("\n\n",new[]{caption,v.Event,v.File}.Where(s=>s.Length>0)),
                side+"   /   "+v.File,v);
        }
        static Row Video(CampaignReel reel)
        {
            var f=reel.Film;
            string info=$"{f.Width} × {f.Height}     /     {TimeSpan.FromSeconds(f.Duration):mm\\:ss}";
            return new(reel.Role+"   /   "+f.Name,info+"\n\n按回车或点击播放，空格结束播放。",info,Film:f);
        }
        static Row TextEntry(KeyValuePair<string,string> p)=>new(p.Value.Split('\n')[0],p.Value,p.Key);
        all=tab switch
        {
            0=>new[]{new Row("行动简报",m.Briefing,"Briefing"),new Row("任务目标",m.Objectives,"LSLoadBriefing"),
                new Row("任务地点",m.Heading,"LSLoadMessage"),new Row("战役说明",m.Description,"Description")}
                .Where(r=>r.Body.Length>0).ToArray(),
            1=>m.Messages.Select(TextEntry).ToArray(),
            2=>m.Reels.Select(Video).ToArray(),
            3=>m.Voices.Select(Audio).ToArray(),
            4=>edition.Voices.Advisors.Select(Audio).ToArray(),
            5=>edition.Voices.Dialogues.Select(Audio).ToArray(),
            6=>edition.Gallery.Select(Video).ToArray(),
            _=>edition.Texts.Select(TextEntry).ToArray()
        };
        Filter();
    }

    private void Filter()
    {
        bool Contains(string value)=>value.Contains(query,StringComparison.OrdinalIgnoreCase);
        rows=query.Length==0?all:all.Where(r=>Contains(r.Name)||Contains(r.Body)||Contains(r.Detail)).ToArray();
        Select(0);
    }
    private void Select(int next)
    {
        player.Stop();
        selected=Math.Clamp(next,0,Math.Max(0,rows.Length-1));
        offset=0;
        body=Wrap(Selected?.Body??"").ToArray();
    }
    private static IEnumerable<string> Wrap(string text)
    {
        // Conservative column width in the fixed 642-unit reading pane. Keep CSF line breaks.
        foreach(var line in text.Replace("\r","").Split('\n'))
        {
            int start=0,units=0,space=-1;
            for(int i=0;i<line.Length;i++)
            {
                int width=line[i]<128 ? 3 : 4;
                if(units+width>120)
                {
                    int split=space>start+12?space+1:i;
                    yield return line[start..split].TrimEnd();
                    start=split;i=split-1;units=0;space=-1;
                    continue;
                }
                if(line[i]==' ')space=i;
                units+=width;
            }
            yield return line[start..];
        }
    }

    private void Activate()
    {
        if(Selected?.Film is {} film)player.Play(film);
        else if(Selected?.Voice is {} voice)player.Play(voice);
    }
    internal MapSelectAction Update(OpsCanvas g,InputState input,OpsKeys keys)
    {
        bool click=input.LeftPressed;
        if(player.Playing || deploying)
        {
            bool cancel=keys[Key.Escape] || click&&g.Hit(24,g.H-60,220,56);
            bool skip=keys[32]||keys[13]||click&&g.Hit(g.W-247,g.H-55,215,44);
            if(cancel || skip || player.Ended || !player.Playing)
            {
                if(deploying)
                {
                    Dispose();
                    return cancel?MapSelectAction.None:MapSelectAction.Start;
                }
                player.Stop();
            }
            return MapSelectAction.None;
        }
        float x=g.W/2-605,y=g.H/2-302;
        if(keys[Key.Escape] && query.Length>0){query="";Filter();return MapSelectAction.None;}
        if(keys[Key.Escape] || click&&g.Hit(x+1010,y,200,45))
        {Dispose();return MapSelectAction.None;}
        if(keys[Key.Left])Show(tab-1);
        if(keys[Key.Right] || keys[9])Show(tab+1);
        if(click)for(int i=0;i<Tabs.Length;i++)
            if(g.Hit(x+i*152,y+68,146,42)){Show(i);return MapSelectAction.None;}
        string old=query;
        for(int i=48;i<=90 && query.Length<24;i++)if((i<=57||i>=65)&&keys[i])query+=(char)i;
        if(keys[8] && query.Length>0)query=query[..^1];
        if(query!=old)Filter();
        int step=-Math.Sign(input.WheelDelta);
        if(g.X>=x+501)
        {
            offset=Math.Clamp(offset+step*2,0,Math.Max(0,body.Length-Lines));
            step=0;
        }
        if(keys[Key.Up])step=-1;
        if(keys[Key.Down])step=1;
        if(keys[33] || click&&g.Hit(x,y+557,107,42))step=-Page;
        if(keys[34] || click&&g.Hit(x+372,y+557,107,42))step=Page;
        if(step!=0)Select(selected+step);
        if(click)
        {
            for(int i=0;i<Page;i++)
            {
                int j=selected/Page*Page+i;
                if(j<rows.Length && g.Hit(x,y+145+i*50,479,50))
                {
                    if(j==selected && (Selected?.Film!=null || Selected?.Voice!=null))Activate();
                    else Select(j);
                    return MapSelectAction.None;
                }
            }
            if(g.Hit(x+1100,y+498,48,36))offset=Math.Max(0,offset-Lines);
            if(g.Hit(x+1156,y+498,48,36))offset=Math.Min(Math.Max(0,body.Length-Lines),offset+Lines);
            if(g.Hit(x+858,y+557,118,42))player.Stop();
        }
        if(keys[13]||keys[32]||click&&g.Hit(x+990,y+557,220,42))Activate();
        return MapSelectAction.None;
    }

    internal void Draw(OpsCanvas g)
    {
        if(player.Playing || deploying){player.Draw(g,deploying);return;}
        var mission=current!;
        var accent=mission.Scenario[0]=='S'?Red:Ice;
        g.Box(0,0,g.W,g.H,Night);
        g.Frame("战役档案",mission.Group,accent);
        float x=g.W/2-605,y=g.H/2-302;
        g.Text(mission.Title,x,y,29,Snow,max:622);
        g.Text(mission.Location,x+652,y+8,18,Mist,max:337);
        g.Option("返回选关    ESC",x+1010,y,200,45,false,accent);
        for(int i=0;i<Tabs.Length;i++)g.Option(Tabs[i],x+i*152,y+68,146,42,tab==i,accent,17);
        g.Text(query.Length==0?"键入英文或编号筛选":"查找   "+query,x,y+116,14,Mist,max:370);
        g.Text($"{rows.Length} 条",x+471,y+116,14,accent,1,1);
        for(int i=0;i<Page;i++)
        {
            int j=selected/Page*Page+i;
            if(j>=rows.Length)break;
            var row=rows[j];
            float top=y+145+i*50;
            bool active=selected==j;
            if(active || g.Hit(x,top,479,50))g.Box(x,top,479,50,accent,active?.15f:.07f);
            if(active)g.Box(x,top,3,50,accent);
            g.Text(row.Name,x+14,top+2,17,active?Snow:Mist,max:449);
            g.Text(row.Detail,x+14,top+27,13,active?accent:Mist,max:449);
        }
        g.Option("上一页",x,y+557,107,42,false,accent);
        g.Option("下一页",x+372,y+557,107,42,false,accent);
        g.Text($"{(rows.Length==0?0:selected+1)}  /  {rows.Length}",x+238,y+567,15,Mist,1,.5f);
        g.Box(x+501,y+145,709,400,Steel,.57f);
        g.Corners(x+501,y+145,709,400,accent);
        if(Selected is {} item)
        {
            g.Text(tab is 0 or 2 or 6?item.Name:item.Detail,x+529,y+161,18,accent,max:645);
            for(int i=0;i<Lines && i+offset<body.Length;i++)
                g.Text(body[i+offset],x+529,y+201+i*25,18,Snow);
            if(body.Length>Lines)
            {
                g.Option("↑",x+1100,y+498,48,36,false,accent);
                g.Option("↓",x+1156,y+498,48,36,false,accent);
            }
            if(item.Film!=null || item.Voice!=null)
            {
                g.Option("播放    ENTER",x+990,y+557,220,42,true,accent);
                if(item.Voice!=null)g.Option("停止",x+858,y+557,118,42,false,accent);
                if(player.Progress is >0 and <1)g.Box(x+501,y+543,709*player.Progress,2,accent);
                g.Text(player.Progress>=1?"播放完毕":player.Status,x+501,y+568,15,Mist,max:345);
            }
        }
        else g.Text(query.Length>0?"没有匹配条目":tab is 2 or 6?"没有可用影片，请检查本地影片包":"本项没有资料",
            x+855,y+319,18,Mist,1,.5f);
        g.Text("← →  切换栏目       ↑ ↓  选择条目       PgUp / PgDn  翻页       滚轮  滚动正文",
            g.W/2,g.H-72,15,Mist,1,.5f);
    }

    public void Dispose()
    {
        player.Dispose();
        current=null;deploying=false;all=[];rows=[];body=[];
    }
}
#endif
