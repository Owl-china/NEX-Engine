#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using Spot=Nex.App.LunarArt.Form;
using Pt=System.Numerics.Vector2;
namespace Nex.App;

public sealed partial class Ra2Game
{
    private void Landmark(Spot form,Pt pos,float scale)
    {
        var (x,y)=LunarPoint(pos.X,pos.Y);
        float k=scale*Zoom;
        if(x< -560*k||x>Width+560*k||y< -220*k||y>Height+240*k)return;
        if(!_pieces.TryGetValue((form,_lunarLight),out var pic))
            _pieces.Add((form,_lunarLight),pic=new LunarArt().Make(form,_lunarLight));
        Renderer.Draw(pic.Tex,x+pic.Left*k,y+pic.Top*k,pic.Width*k,pic.Height*k);
    }
    private void DrawExpeditionWorld(Unit u,bool front)
    {
        float z=Zoom;
        if(!front && _bridge)for(int i=0;i<28;i++)Landmark(Spot.Bridge,Cell(0,65+17*i),1.04f);
        float plane=u.X+u.Y;
        if(!front)_ruins.Sort((a,b)=>(a.At.X+a.At.Y).CompareTo(b.At.X+b.At.Y));
        foreach(var s in _ruins)
        {
            if((s.At.X+s.At.Y>plane)!=front)continue;
            Landmark(s.Type,s.At,s.Scale);
        }
        if(!front)return;
        if(_machineTime>0)Landmark(Spot.Machine,_machinePos,1.1f);
        if(_night>.001f)Renderer.ScreenMultiply(1-.76f*_night,1-.665f*_night,1-.45f*_night,Width,Height);
        Renderer.BeginAdditive();
        float pulse=.5f+.5f*Sin(3*_expTime);
        foreach(var s in _ruins)
        {
            var (x,y)=LunarPoint(s.At.X,s.At.Y);
            float k=s.Scale*z;
            if(x< -300*k||x>Width+300*k||y< -140*k||y>Height+320*k)continue;
            void Light(float dx,float dy,float w,float h,float alpha)=>Renderer.FillGlow(x+dx*k,y+dy*k,w*k,h*k,.09f,.94f,1,alpha);
            switch(s.Type)
            {
                case Spot.Gate:
                    Light(0,-92,82,76,s.Done?.64f+.18f*pulse:.18f+.09f*pulse);
                    for(int i=0;i<36;i++){
                        float t=i*Tau/36+_expTime*.23f;
                        Light(72*Cos(t),-92-11*Cos(t)-65*Sin(t),10,10,.17f);
                    }
                    if(s.Done)
                    {
                        for(int j=1;j<=4;j++){
                            float r=12*j+(_expTime*16)%12;
                            for(int i=0;i<72;i++){
                                float t=i*Tau/72+_expTime*.82f;
                                Light(r*Cos(t),-92-r*(.15f*Cos(t)+.866f*Sin(t)),2,2,.45f);
                            }
                        }
                        Light(0,-92,4,88,.84f);Light(0,-92,40,3,.89f);
                    }
                    break;
                case Spot.Archive:
                    Light(0,-110,43,108,.31f+.19f*pulse);
                    for(int i=0;i<16;i++){
                        float t=i*Tau/16+_expTime*.28f;
                        Light(72*Cos(t),-111+24*Sin(t)+14*Cos(t),4,4,.9f);
                    }
                    break;
                case Spot.Ark:Light(-24,-58,162,48,.14f+.13f*pulse);break;
                case Spot.Ice:Light(0,-8,94,49,s.Done?.1f:.39f);break;
                case Spot.Beacon:case Spot.Base:case Spot.Dish:case Spot.Hatch:case Spot.Mouth:
                    Renderer.FillGlow(x,y-6*k,106*k,50*k,1,.65f,.26f,.12f+.48f*_night);break;
            }
        }
        var (tx,ty)=LunarPoint(u.X,u.Y);
        if(_night>.01f)
        {
            var (si,co)=SinCos(u.BodyAngle);
            for(int i=0;i<12;i++){
                float d=.4f+i*.21f;
                var (x,y)=LunarPoint(u.X+d*co,u.Y+d*si);
                Renderer.FillGlow(x,y,(13+3*i)*z,(9+i*2)*z,1,.91f,.62f,.19f*_night);
            }
            Renderer.FillGlow(tx,ty,42*z,31*z,.59f,.84f,1,.4f*_night);
        }
        foreach(var s in _shells){
            (float X,float Y) At(float t){
                var p=s.Pos(t);var c=LunarPoint(p.X,p.Y);
                return(c.X,c.Y-(s.Z(t)-Alt(p))*z*15);
            }
            var a=At(s.Time);var b=At(Max(0,s.Time-.068f));
            Renderer.DrawLine(a.X,a.Y,b.X,b.Y,3*z,1,.62f,.23f,.95f);
            Renderer.FillGlow(a.X,a.Y,16*z,16*z,1,.83f,.36f,.93f);
        }
        foreach(var f in _fragments)if(f.Type==2)
        {
            var (x,y)=LunarPoint(f.P.X,f.P.Y);
            float life=1-f.Age/.29f,r=z*f.Size*(1.3f-life*.53f);
            Renderer.FillGlow(x,y-f.H*z,r*1.4f,r,1,.55f,.18f,life*1.65f);
            Renderer.FillGlow(x,y-f.H*z,r,r*.48f,1,.94f,.81f,life*1.8f);
        }
        Renderer.EndAdditive();
        foreach(var f in _fragments)if(f.Type!=2)
        {
            var (x,y)=LunarPoint(f.P.X,f.P.Y);float r=z*f.Size;
            if(f.Type==1){
                Renderer.FillDiamond(x,y,r*1.4f,r*.5f,0,0,0,.56f);
                Renderer.FillDiamond(x,y-f.H*z,r,r,.18f,.2f,.23f,.99f);
                Renderer.FillDiamond(x-r*.34f,y-f.H*z-r*.45f,r*.64f,r*.52f,.56f,.53f,.49f,.92f);
            }else Renderer.FillDiamond(x,y-f.H*z,r*.6f,r*.6f,.86f,.83f,.76f,.76f);
        }
    }
    private static readonly string[] LunarTools=["驾驶","直射","曲射","工程回填","陨石","月震","建造前哨"];
    private void ExpeditionHud(Unit u,LunarGround g)
    {
        var over=SelectRelic();
        if(_instrument!=0)
        {
            Pt p=Pointed(g);
            if(p.X>0 && p.Y>0)
            {
                var center=LunarPoint(p.X,p.Y);
                bool blocked=_instrument==1 && !Visible(u,p) && Pt.Distance(Driver(u),p)<SightRange(u);
                float r=Zoom*(_instrument switch{1=>42,2=>56,3=>96,4=>62,5=>83,_=>52});
                for(int i=0;i<40;i++){
                    float a=Tau*i/40,b=a+.113f;
                    Renderer.DrawLine(center.X+Cos(a)*r,center.Y+Sin(a)*r*.5f,center.X+Cos(b)*r,center.Y+Sin(b)*r*.5f,2,
                        blocked?1:.3f,blocked?.38f:.98f,blocked?.19f:.83f,.94f);
                }
            }
        }
        foreach(var s in _ruins)
        {
            if(s.Name.Length==0 || (s!=over && s!=_goingTo && (!_scanner || (!_radio && !Visible(u,s.At)))))continue;
            var (x,y)=LunarPoint(s.At.X,s.At.Y);y+=26*Zoom;
            if(x<65 || x>Width-65 || y<20 || y>Height-32)continue;
            string name=(s.Done?"◆ ":"◇ ")+s.Name;
            float w=20+name.Length*15;
            Renderer.Fill(x-w/2,y,w,28,.018f,.044f,.079f,.9f);
            UiText.Draw(Renderer,name,x-w/2+9,y+4,15,(151,241,221));
        }
        int count=BitOperations.PopCount((uint)_signals);
        Renderer.Fill(22,21,464,78,.023f,.043f,.073f,.91f);
        Renderer.Fill(22,21,3,78,.31f,.91f,.84f,1);
        UiText.Draw(Renderer,$"月面远征    /    遗迹  {count} / 3      金属  {_ore}      水冰  {_water}",39,31,17,(160,241,227));
        string action=_instrument>0?LunarTools[_instrument]+"  ·  左键选点    右键取消":_goingTo!=null?"前往 "+_goingTo.Name:
            _signals==7?"遗迹网络在线  ·  调查可折跃":_scanner?(_radio?"全域雷达":"地形视野扫描"):"调查  /  "+(!FindLandmark(Spot.Gate).Done?"苍穹环门":!FindLandmark(Spot.Archive).Done?"星图碑阵":"方舟遗骸");
        UiText.Draw(Renderer,action,39,65,16,(231,235,244));
        if(_notificationTime>0 && Width>1000){
            float w=_lunarNotice.Length*17+44;
            Renderer.Fill(Width-w-22,21,w,40,.023f,.043f,.073f,.89f);
            UiText.Draw(Renderer,_lunarNotice,Width-w-5,30,16,(236,231,201));
        }
        if(_manualPage)
        {
            string[] lines=["月面远征     /     操作说明","左键   驾驶，点击设施自动调查      E   使用附近设施",
              "8   跟随车辆      9   环门      Tab   切换区域      7   全图",
              "右键拖动   平移       滚轮   缩放       空格   原版对照",
              "F   直射      G   曲射      V   回填      C   建造前哨",
              "M   陨石      Q   月震      以上操作按键后左键选点",
              "B   主裂谷架桥      J   跃起      I   视野扫描",
              "N   夜景      T   自动日照      L   切换太阳方位",
              "R   穿越环形山      X   停车      P   暂停      H   隐藏界面",
              "调查环门、碑阵、方舟后，再次调查任一遗迹即可折跃。"];
            float x=Width/2-285,y=Height/2-211;
            Renderer.Fill(x,y,570,422,.017f,.029f,.051f,.97f);
            for(int i=0;i<lines.Length;i++)UiText.Draw(Renderer,lines[i],x+24,y+19+i*39,i==0?21:16,i==0?(byte.MaxValue,(byte)207,(byte)135):((byte)205,(byte)233,(byte)242));
        }
    }
    private Relic FindLandmark(Spot f)=>_ruins.Find(s=>s.Type==f)!;
}
#endif
