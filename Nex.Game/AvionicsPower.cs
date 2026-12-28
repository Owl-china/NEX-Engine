#if NEX_BETA
using System;
using Nex.Core;
using static Nex.App.OpsCanvas;
using Ink=(byte R,byte G,byte B);

namespace Nex.App;

public sealed partial class Ra2Game
{
    private AlliedPowerMeter _powerMeter=new();

    private void UpdateAvPower(float dt)
    {
        bool cutoff=_world.BlackoutDrill||_world.InBlackout(PlayerOwner);
        var grid=new GridReading(_world.PowerOutputFor(PlayerOwner),_world.PowerUsageFor(PlayerOwner),
            _radarPower.IsPowered||_world.HasPower(PlayerOwner),cutoff);
        _powerMeter.Step(grid,dt,PowerMeterRules.Active,DeckLayers>0);
    }

    private static readonly Ink[] MeterFallback={ (30,39,46),(71,228,91),(250,213,54),(244,61,46),(216,226,236) };
    private void DrawAvPower(OpsCanvas g,float x,float top,float span)
    {
        var bar=_powerMeter;
        var grid=bar.Grid;
        int layers=DeckLayers;
        float s=g.S;
        // Snap each original two-row cell to the physical pixel grid at fractional UI scales.
        float px=MathF.Round((x+PowerRailLeft)*s),width=MathF.Round(PowerRailCellWidth*s);
        float bottom=MathF.Floor((top+span)*s);
        int step=Math.Max(2,(int)MathF.Round(PowerRailCellHeight*s));
        int n=Math.Max(1,(int)MathF.Floor((bottom-top*s)/step));
        float height=step*n,baseY=bottom/s,range=bar.Range;
        float screenTop=(bottom-height)/s;
        bool over=DeckHit()==5;
        int Level(float value)=>Math.Clamp((int)MathF.Round(n*value/range),0,n);
        int output=Level(bar.Output),used=Level(bar.Demand);
        int reservePct=AlliedRadarRules.Active.ReservePct;
        int buffer=Level(bar.Demand+bar.Output*reservePct*.01f);
        bool warning=!grid.Powered;
        bool near=AlliedRadarRules.Active.InReserve(grid.Supply,grid.Load);
        var light=warning?Red:near?Amber:Online;
        float pulse=AlliedPowerMeter.Pulse(_elapsed,PowerMeterRules.Active.WarningMs,layers);
        float left=px/s,right=(px+width)/s;
        g.Box(x+3,top-4,16,span+8,Night);
        g.Line(x+3,top-4,x+3,baseY+4,AvRim,.72f);
        g.Line(x+18,top-4,x+18,baseY+4,AvRim,.52f);
        g.Box(left,screenTop-3,width/s,1.5f,grid.Supply==0&&grid.Load==0&&!warning?Steel:light,
            warning||near?.64f+.36f*pulse:.88f);

        void Cell(int row,int frame,float alpha=1)
        {
            float y=bottom-(row+1)*step;
            if(frame<_powerCells.Length)Renderer.Draw(_powerCells[frame],px,y,width,step,alpha);
            else g.Box(left,y/s,width/s,(step-.5f)/s,MeterFallback[frame],alpha);
        }

        // Only actual generation is solid. Unserved demand is a striped red gap.
        for(int i=0;i<n;i++)
        {
            int frame=AlliedPowerMeter.Cell(i,output,used,buffer);
            if(i>=output&&i<used)
            {
                if(i%3!=0)Cell(i,3,.46f+.35f*pulse);
                continue;
            }
            Cell(i,frame,frame==0?.68f:1);
        }
        // Batch the dark intervals after the red strip to avoid a texture switch per stripe.
        for(int i=(output+2)/3*3;i<used;i+=3)Cell(i,0);
        if(warning)
        {
            g.Line(x+3,screenTop,x+3,baseY,Red,.43f+.46f*pulse);
            g.Line(x+18,screenTop,x+18,baseY,Red,.43f+.46f*pulse);
        }
        for(int i=0;i<=10;i++)
        {
            float y=baseY-i*height/(10*s);
            g.Line(x+1,y,x+(i%5==0?5:3),y,over?Frost:AvRim,i%5==0?.9f:.56f);
        }
        if(layers>=3)g.Box(left+2,screenTop,layers==4?2:1,height/s,Snow,.06f);
        if(layers>=2&&bar.Trail>0)
        {
            void Wake(float old,float value,Ink ink)
            {
                float a=baseY-old*height/s,b=baseY-value/range*height/s;
                if(Math.Abs(a-b)<1)return;
                g.Box(left,Math.Min(a,b),width/s,Math.Abs(a-b),ink,.2f*bar.Trail);
                g.Line(left,a,right,a,ink,.86f*bar.Trail);
            }
            Wake(bar.PreviousOutput,bar.Output,Ice);
            Wake(bar.PreviousDemand,bar.Demand,Amber);
        }

        if(output>0)
        {
            float head=(bottom-output*step)/s;
            Cell(output-1,4,bar.Moving?.95f:.52f);
            if(layers>=2&&bar.Moving)g.Glow(x+11,head,7,Frost,.51f);
        }
        if(used>0)
        {
            float y=(bottom-used*step)/s;
            g.Line(left-1,y+1,right,y+1,Night,.94f,1.5f);
            g.Line(left-1,y,right,y,Snow,1,1.35f);
            Renderer.FillTriangle((x+14)*s,y*s,(x+20)*s,(y-3)*s,(x+20)*s,(y+3)*s,1,.99f,.89f,1);
            if(layers>=2&&bar.Moving)g.Glow(x+16,y,5,Snow,.46f);
        }
        if(over)g.Corners(x+2,screenTop-4,17,height/s+8,light,4);
        DrawProjectedLoad(g,x,screenTop,height/s,range,grid.Supply,grid.Load);
    }

    private void DrawPowerReadout(OpsCanvas g)
    {
        var grid=_powerMeter.Grid;
        float x=AvRight-267-(HasDrawer?16:0),y=Math.Clamp(g.Y-52,80,g.H-124);
        Glass(g,x,y,267,108);
        string status=grid.Balance<0?"缺电":"余量";
        var tint=!grid.Powered?Red:AlliedRadarRules.Active.InReserve(grid.Supply,grid.Load)?Amber:Online;
        g.Text("基地电网",x+13,y+9,15,Snow);
        g.Text(grid.Blackout?$"停电   额定 {grid.Production} MW":$"{status}   {Math.Abs(grid.Balance)} MW",
            x+253,y+9,14,tint,1,1,165);
        g.Line(x+13,y+33,x+253,y+33,AvRim,.62f);
        g.Box(x+14,y+47,6,11,Red);
        g.Text($"负载  {grid.Load}",x+26,y+43,13,Snow,1,0,102);
        g.Box(x+138,y+47,6,11,Online);
        g.Text($"发电  {grid.Supply}",x+150,y+43,13,Snow,1,0,104);
        g.Line(x+13,y+70,x+253,y+70,AvRim,.42f);
        g.Text(HasDrawer?"短按配电   按住查负载   双击定位":AvRules.AllowDrill?"按住查负载   双击定位   短按演练":"按住查负载    双击定位",
            x+13,y+80,12,AvPale,1,0,241);
    }
}
#endif
