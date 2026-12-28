#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

// The lab owns only the day/night phase. Never seek the simulation or the weather timeline.
public sealed class WeatherLabClock
{
    private double _minutes = 720;
    public bool Locked { get; private set; }
    public int Minute => (int)_minutes;
    public float Phase => DayNightCycle.PhaseOfHour((float)(_minutes/60));
    private static double Wrap(double value) => value-1440*Math.Floor(value/1440);

    public void Reset(float? fixedHour)
    {
        Locked = fixedHour.HasValue;
        _minutes = Wrap((fixedHour??12)*60d);
    }

    public void Advance(float seconds)
    {
        if (!Locked) _minutes = Wrap(_minutes+seconds*1440d/DayNightCycle.DayLengthSeconds);
    }

    public void Toggle() => Locked = !Locked;
    public void Set(int minutes)
    {
        _minutes = Wrap(minutes);
        Locked = true;
    }
    public void Step(int minutes) => Set(Minute+minutes);
    public void Seek(float fraction) => Set(Math.Min(287,(int)MathF.Round(Math.Clamp(fraction,0,1)*288))*5);
}

public sealed partial class Ra2Game
{
    private readonly WeatherLabClock _labClock = new();
    private bool _timeDragging, _timeKey, _prevHourKey, _nextHourKey;
    private static readonly (int Minute,string Label)[] LabHours =
        [(0,"00:00"),(330,"05:30"),(420,"07:00"),(720,"12:00"),(1020,"17:00"),(1110,"18:30"),(1320,"22:00")];
    private float TimeTop => LabDirPanelTop+LabDirPanelHeight+10;
    private const float TimeHeight=112, TimeX=LabPanelLeft+14, TimeWidth=LabPanelWidth-28;
    private const float HourStep=(TimeWidth+8)/7;
    private bool OverTime => _weatherLab && !_labHidden &&
        IsInButton(LabPanelLeft,TimeTop,LabPanelLeft+LabPanelWidth,TimeTop+TimeHeight);
    private float LightingPhase => InPowerLab ? DayNightCycle.PhaseOfHour(_fixedHour??13f) :
        _weatherLab ? _labClock.Phase :
        _fixedHour is float h ? DayNightCycle.PhaseOfHour(h) : DayNightCycle.Phase(_elapsed);

    private void ResetLabTime()
    {
        _labClock.Reset(_fixedHour);
        _timeDragging=_timeKey=_prevHourKey=_nextHourKey=false;
    }

    private void UpdateLabTime()
    {
        bool Pressed(string code,ref bool wasDown)
        {
            bool down=Bindings.Pressed(Input,code);
            bool hit=down && !wasDown;
            wasDown=down;
            return hit;
        }
        if(Pressed("NexClock",ref _timeKey)) _labClock.Toggle();
        if(Pressed("NexEarlier",ref _prevHourKey)) _labClock.Step(-60);
        if(Pressed("NexLater",ref _nextHourKey)) _labClock.Step(60);
        if(_labHidden) _timeDragging=false;
        if(_timeDragging && Input.LeftDown) SeekLabTime();
    }

    private void SeekLabTime() => _labClock.Seek((Input.MouseX-TimeX)/TimeWidth);
    private bool OverTimeButton(float x,float y,float w) => IsInButton(x,TimeTop+y,x+w,TimeTop+y+32);

    private bool HandleLabTime()
    {
        if(!OverTime) return false;
        if(OverTimeButton(TimeX+422,7,130)) _labClock.Toggle();
        else if(OverTimeButton(TimeX+224,7,91)) _labClock.Step(-60);
        else if(OverTimeButton(TimeX+323,7,91)) _labClock.Step(60);
        else if(Input.MouseY>=TimeTop+40 && Input.MouseY<TimeTop+67)
        {
            _timeDragging=true;
            SeekLabTime();
        }
        else for(int i=0;i<LabHours.Length;i++)
            if(OverTimeButton(TimeX+i*HourStep,69,HourStep-8)) _labClock.Set(LabHours[i].Minute);
        return true;
    }

    private int _shownMinute=-1;
    private string _shownTime="";
    private void DrawLabTime()
    {
        float t=TimeTop;
        bool locked=_labClock.Locked;
        int minute=_labClock.Minute;
        if(minute!=_shownMinute)
        {
            _shownMinute=minute;
            _shownTime=$"{minute/60:00}:{minute%60:00}";
        }
        Renderer.Fill(LabPanelLeft,t,LabPanelWidth,TimeHeight,.03f,.05f,.05f,.87f);
        Renderer.Fill(LabPanelLeft,t,LabPanelWidth,2,.55f,.72f,.62f,.9f);
        Renderer.Fill(LabPanelLeft,t+TimeHeight-2,LabPanelWidth,2,.55f,.72f,.62f,.9f);
        UiText.Draw(Renderer,"时间",TimeX,t+11,18,(225,228,210));
        UiText.Draw(Renderer,_shownTime,TimeX+48,t+7,24,(253,212,148));
        UiText.Draw(Renderer,locked?"已锁定":"自动",TimeX+135,t+12,16,(152,225,195));
        void Button(float x,float y,float w,string label,bool active=false)
        {
            bool hot=OverTimeButton(x,y,w);
            Renderer.Fill(x,t+y,w,32,.48f,.80f,.69f,active?1f:hot?.89f:.38f);
            Renderer.Fill(x+1,t+y+1,w-2,30,active?.12f:.065f,active?.31f:hot?.22f:.105f,active?.25f:hot?.19f:.11f,1);
            UiText.Draw(Renderer,label,x+(w-UiText.Measure(label,16).Width)/2,t+y+5,16,
                active?((byte)255,(byte)243,(byte)214):((byte)219,(byte)228,(byte)220));
        }
        Button(TimeX+224,7,91,"-1 小时");
        Button(TimeX+323,7,91,"+1 小时");
        Button(TimeX+422,7,130,locked?"继续走时":"锁定时间",locked);
        float pos=TimeX+TimeWidth*(minute/1440f);
        Renderer.Fill(TimeX,t+51,TimeWidth,4,.34f,.42f,.46f,1);
        Renderer.Fill(TimeX,t+51,pos-TimeX,4,.44f,.79f,.68f,1);
        for(int k=0;k<=24;k++)
        {
            float x=TimeX+TimeWidth*k/24;
            Renderer.Fill(x,t+(k%6==0?47:50),1,k%6==0?12:6,.78f,.85f,.79f,.78f);
        }
        Renderer.Fill(pos-5,t+45,10,16,.05f,.10f,.11f,1);
        Renderer.Fill(pos-4,t+46,8,14,.99f,.83f,.56f,1);
        for(int i=0;i<LabHours.Length;i++)
            Button(TimeX+i*HourStep,69,HourStep-8,LabHours[i].Label,locked && minute==LabHours[i].Minute);
    }
}
#endif
