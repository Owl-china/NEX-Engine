#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static Nex.App.OpsCanvas;
using static Nex.App.OrbitalArt;
using static System.MathF;
using Ink=(byte R,byte G,byte B);
using Cell=Nex.App.OrbitalConsole.Cell;

namespace Nex.App;

internal sealed partial class MapSelectScene
{
    private Cell OrderCell(DeploymentLayout l,int row)
    {
        float y=l.Narrative.Y+42;
        for(int i=0;i<=row;i++)
        {
            int id=briefing.Page*folds.Length+i;
            if(id>=briefing.Tasks.Count)return default;
            var task=briefing.Tasks[id];
            float h=38+17*(task.Head.Length-1)+folds[i]*(5+18*Min(task.Detail.Length,2));
            if(i==row)return new(l.Right,y,l.Inner,h);
            y+=h;
        }
        return default;
    }
    private void DrawNarrative(OpsCanvas g,DeploymentLayout l,MissionText entry)
    {
        bool live=ReferenceEquals(briefing,entry);
        float t=live?reading:1;
        var area=l.Narrative;
        g.Line(l.Right,area.Y+36,l.Right+l.Inner,area.Y+36,Mist,.25f);
        for(int i=0;i<(entry.HasObjectives?2:1);i++)
        {
            var b=l.Tab(i);
            g.Text(i==0?"战况":"目标",b.Mid,b.Y+7,16,(i==1)==entry.Objectives||b.Hit(g)?Accent:Pale,1,.5f);
        }
        g.Box(l.Right+59*(live?tabOffset:0),area.Y+35,46,2,Accent);
        if(entry.Pages>1)
        {
            var prev=l.TextPage(false);
            var next=l.TextPage(true);
            g.Text($"{entry.Page+1} / {entry.Pages}",(prev.Mid+next.Mid)*.5f,area.Y+8,14,Pale,1,.5f);
            for(int s=-1;s<=1;s+=2)
            {
                var b=s<0?prev:next;
                bool enabled=s<0?entry.Page>0:entry.Page+1<entry.Pages;
                if(enabled&&b.Hit(g))g.Box(b.X,b.Y,b.W,b.H,Accent,.13f);
                for(int k=-1;k<=1;k+=2)
                    g.Line(b.Mid+3*s,b.Y+17,b.Mid-3*s,b.Y+17+k*6,enabled?Accent:Mist,enabled?1:.3f,1.7f);
            }
        }
        else if(entry.Objectives)g.Text($"任务目标   {entry.Tasks.Count:00} 项",l.Right+l.Inner,area.Y+9,13,Mist,1,1);
        if(live&&entry.Objectives){DrawOrders(g,l,t);return;}
        if(live)intelHits.Clear();
        if(entry.Count<=0)return;
        int last=entry.Paragraph(entry.Count-1);
        float gap=Min(9,Max(0,188-entry.Count*20f)/Max(1,last));
        float y=area.Y+45;
        string? hint=null;
        for(int i=0;i<entry.Count;i++)
        {
            int group=entry.Paragraph(i);
            if(i>0&&group!=entry.Paragraph(i-1))y+=gap;
            float a=last==0?Smooth(t):Smooth((t-.41f*group/last)/.59f);
            float x=area.X-6*(1-a);
            var canvas=g with {Opacity=g.Opacity*a};
            bool callout=group==last&&last>1&&entry.Page==entry.Pages-1;
            if(callout)
            {
                canvas.Box(x,y-1,area.W,20,Accent,.07f);
                canvas.Box(x,y-1,2,20,Accent);
                x+=8;
            }
            string line=entry.Line(i);
            float px=13;
            int cursor=0;
            while(cursor<line.Length)
            {
                int start=line.Length;
                string? word=null;
                if(Panel.FieldNotes!=null)
                foreach(var pair in Panel.FieldNotes.Values)
                {
                    if(pair.Key.Length==0)continue;
                    int at=line.IndexOf(pair.Key,cursor,StringComparison.Ordinal);
                    if(at>=0&&at<start){start=at;word=pair.Key;}
                }
                float Width(string s)=>g.Labels==null?UiText.Measure(s,px*g.S,g.FineText).Width/g.S:px*s.Length;
                if(start>cursor)
                {
                    var normal=line[cursor..start];
                    if(i==0&&entry.Page==0&&cursor==0&&normal.IndexOf('！') is >0 and <10)
                    {
                        int stop=normal.IndexOf('！')+1;
                        canvas.Text(normal[..stop],x,y,px,Amber);x+=Width(normal[..stop]);normal=normal[stop..];
                    }
                    canvas.Text(normal,x,y,px,callout||group==0?Snow:Pale);
                    if(word!=null)x+=Width(normal);
                }
                if(word==null)break;
                float w=Width(word);
                canvas.Text(word,x,y,px,Accent);
                var hit=new Cell(x,y,w,20);
                if(live&&g.Labels==null)
                {
                    intelHits.Add((hit,word));
                    if(hit.Hit(g))hint=word;
                }
                canvas.Box(x,y+17,w,1,Accent,hit.Hit(g)?.9f:.42f);
                x+=w;cursor=start+word.Length;
            }
            y+=20;
        }
        if(hint!=null&&pinned==null)DrawNote(g,l,hint);
    }
    private void DrawNote(OpsCanvas g,DeploymentLayout l,string key)
    {
        if(Panel.FieldNotes?.ReadString(key) is not {} note)return;
        if(!noteLines.TryGetValue(key,out var lines))
            noteLines[key]=lines=MissionText.Wrap(note,22);
        float h=43+20*lines.Count,x=l.Right,y=l.Narrative.Y-h-6;
        g.Box(x,y,l.Inner,h,(12,32,47),.99f);
        g.Box(x,y,2,h,Accent);
        g.Text(key,x+12,y+7,15,Accent);
        for(int i=0;i<lines.Count;i++)g.Text(lines[i],x+12,y+31+i*20,13,Snow);
    }
    private void DrawOrders(OpsCanvas g,DeploymentLayout l,float t)
    {
        var canvas=g with {Opacity=g.Opacity*Smooth(t)};
        for(int j=0;j<folds.Length;j++)
        {
            int i=briefing.Page*folds.Length+j;
            if(i>=briefing.Tasks.Count)break;
            var task=briefing.Tasks[i];
            var row=OrderCell(l,j);
            float x=row.X+8+8*(1-t),y=row.Y+19,open=folds[j];
            bool on=i==expanded,hot=row.Hit(g);
            var ink=on||hot?Accent:Pale;
            canvas.Box(row.X,row.Y,row.W,row.H,Accent,.105f*open+(hot?.045f:0));
            canvas.Box(row.X,row.Y,2,row.H,Accent,open);
            canvas.Box(row.X,row.Y+row.H-1,row.W,1,Mist,.22f);
            canvas.Box(x,y-11,24,22,on?Accent:Steel);
            canvas.Text((i+1).ToString("00"),x+12,y-9,13,on?Night:Pale,1,.5f);
            float u=x+40;
            if(task.Kind=="protect")
            {
                for(int sign=-1;sign<=1;sign+=2)
                {
                    canvas.Line(u,y-7,u+6*sign,y-4,ink);
                    canvas.Line(u+6*sign,y-4,u+5*sign,y+2,ink);
                    canvas.Line(u+5*sign,y+2,u,y+7,ink);
                }
            }
            else if(task.Kind=="contact")CampaignPictures.Diamond(canvas,u,y,6,ink,1,false);
            else if(task.Kind=="secondary")canvas.Ring(u,y,5,5,ink,1,16);
            else
            {
                canvas.Ring(u,y,5,5,ink,1,20);
                canvas.Line(u-8,y,u+8,y,ink);canvas.Line(u,y-8,u,y+8,ink);
            }
            for(int k=0;k<task.Head.Length;k++)
                canvas.Text(task.Head[k],x+55+(hot?2:0),y-10+17*k,14,ink);
            float end=row.X+row.W-15;
            canvas.Line(end-6,y,end+6,y,ink,1,1.5f);
            canvas.Line(end,y-6*(1-open),end,y+6*(1-open),ink,1-open,1.5f);
            for(int k=0;k<Min(task.Detail.Length,2);k++)
                canvas.Text(task.Detail[k],x+34,y+17*task.Head.Length+18*k,13,Pale,Smooth((open-.76f)*4.167f),max:row.W-56);
        }
    }
}
#endif
