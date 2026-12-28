#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static readonly (byte R,byte G,byte B) TrialIce=(104,229,255),TrialSun=(255,184,100),
        TrialWhite=(242,248,251),TrialMuted=(166,190,201),TrialInk=(11,23,32);

    private void TrialText(string msg,float mid,float y,float px,(byte R,byte G,byte B) color)
    {
        var size=UiText.Measure(msg,px,true);
        UiText.Draw(Renderer,msg,mid-size.Width*.5f,y-size.Height*.5f,px,color,1,true);
    }

    private void TrialRect(float x,float y,float w,float h,(byte R,byte G,byte B) col,float a=1) =>
        Renderer.Fill(MathF.Round(x),MathF.Round(y),MathF.Round(w),MathF.Round(h),
            col.R/255f,col.G/255f,col.B/255f,a);

    // One layout, for drawing and hit testing. The HUD is never part of the world state.
    private int TrialPanel(bool draw)
    {
        var lab=_trial!;
        bool b=ClassicPower;
        var accent=_trialPair?TrialIce:b?TrialSun:TrialIce;
        var look=_trialPair?"双版同步":b?PowerTrial.LookB[lab.Number]:PowerTrial.LookA[lab.Number];
        float ratio=MathF.Min(Width/1340f,Height/820f);
        float u=Math.Clamp(ratio,.44f,1.12f);
        float left=(Width-1150*u)*.5f;
        float top=21*u, bottom=Height-82*u;
        float fraction=Math.Clamp(lab.PilotTime/lab.Length,0,1);
        int hit=-1;
        void Box(float x,float y,float w,float h,(byte,byte,byte) col,float alpha=1)=>
            TrialRect(left+x*u,y,w*u,h*u,col,alpha);
        void Text(string value,float x,float y,float size,(byte,byte,byte) col)=>
            TrialText(value,left+x*u,y,size*u,col);
        void Item(int id,float x,float y,float w,string msg,bool active=false)
        {
            float l=left+x*u, wide=w*u, high=40*u;
            bool over=Input.MouseX>=l && Input.MouseX<l+wide && Input.MouseY>=y && Input.MouseY<y+high;
            if(over)hit=id;
            if(!draw)return;
            var color=id==4?TrialIce:id==5?TrialSun:accent;
            if(active || over)Box(x,y,w,40,color,active?.18f:.11f);
            if(active)Box(x,y+38*u,w,2,color);
            Text(msg,x+w*.5f,y+20*u,id<6?17:16,active?color:over?TrialWhite:TrialMuted);
        }
        if(draw)
        {
            if(_trialPair)
            {
                float y=top+68*u;
                float c=Width*.5f;
                TrialRect(c-211*u,y,202*u,36*u,TrialInk,.88f);
                TrialRect(c+9*u,y,202*u,36*u,TrialInk,.88f);
                TrialText("A",c-189*u,y+18*u,18*u,TrialIce);
                TrialText(PowerTrial.LookA[lab.Number],c-101*u,y+18*u,16*u,TrialWhite);
                TrialText("B",c+32*u,y+18*u,18*u,TrialSun);
                TrialText(PowerTrial.LookB[lab.Number],c+124*u,y+18*u,16*u,TrialWhite);
            }
            Box(0,top,1150,56,TrialInk,.95f);
            Box(0,top,4,56,accent);
            Text("NEX",46,top+27*u,21,TrialWhite);
            Text("超武试放",121,top+28*u,16,TrialMuted);
            Box(177,top+14*u,1,28,TrialMuted,.29f);
            Box(768,top+14*u,1,28,TrialMuted,.29f);
            Box(0,bottom,1150,62,TrialInk,.95f);
            Box(0,bottom,1150,3,TrialMuted,.19f);
            Box(0,bottom,1150*fraction,3,accent);
            Text(look,75,bottom+33*u,16,accent);
            Box(148,bottom+21*u,1,25,TrialMuted,.4f);
            Text(PowerOn?lab.Stage:"基础效果",211,bottom+33*u,16,TrialWhite);
        }
        for(int i=0;i<4;i++)
        {
            var name=_trialLabels[i];
            Item(i,191+142*i,top+8*u,140,name,i==lab.Index);
        }
        Item(4,777,top+8*u,116,"A  独立设计",!_trialPair && !b);
        Item(5,897,top+8*u,148,"B  原版时序增强",!_trialPair && b);
        Item(12,1048,top+8*u,94,"D  并排",_trialPair);
        Item(6,278,bottom+13*u,146,_trialPaused?"空格   继续":"空格   暂停",_trialPaused);
        Item(7,429,bottom+13*u,116,"R   重放");
        Item(8,550,bottom+13*u,160,_trialTour?"T   双版轮播":"T   单段循环",_trialTour);
        Item(10,715,bottom+13*u,132,_trialSlow?"V   ¼ 倍速":"V   慢放",_trialSlow);
        Item(9,852,bottom+13*u,149,"C   镜头复位",_trialFree);
        Item(11,1006,bottom+13*u,132,"H   隐藏");
        return hit;
    }

    private readonly string[] _trialLabels=new string[4];

    // A small title bar fits each half of the recorded comparison even at windowed sizes.
    private void TrialSlate(bool b)
    {
        var lab=_trial!;
        var accent=b?TrialSun:TrialIce;
        float w=PowerFrameWidth;
        float u=w/960f, x=Width/2-(b?0:w);
        float y=(Height-PowerFrameHeight)*.5f;
        TrialRect(x,y,w,66*u,TrialInk,.95f);
        TrialRect(x+23*u,y+14*u,38*u,38*u,accent);
        TrialText(b?"B":"A",x+42*u,y+32*u,22*u,TrialInk);
        void Label(string text,int ofs,float size,(byte,byte,byte) color)
        {
            var measure=UiText.Measure(text,size*u,true);
            UiText.Draw(Renderer,text,x+ofs*u,y+33*u-measure.Height*.5f,size*u,color,1,true);
        }
        Label(b?"原版时序增强":"独立设计",79,21,TrialWhite);
        Label(b?PowerTrial.LookB[lab.Number]:PowerTrial.LookA[lab.Number],245,18,accent);
        Label("NEX",571,18,TrialMuted);
        Label(lab.Name,639,20,TrialWhite);
        Label(lab.Stage,814,18,TrialMuted);
        TrialRect(x,y+64*u,w*Math.Clamp(lab.PilotTime/lab.Length,0,1),2*u,accent);
        TrialRect(x+(b?0:w-1),y,1,PowerFrameHeight,TrialInk);
    }
}
#endif
