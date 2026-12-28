#if NEX_BETA
using System;
using System.IO;
using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private PowerTrial? _trial;
    private bool _trialFromMenu,_trialLeaving;
    private bool InPowerLab => _trialFromMenu || _launchMode=="superpowers";
    private bool _trialPaused,_trialFree,_trialTour,_trialVisible=true,_trialSlow;
    private bool? _powerLook;
    private bool _trialPair,_requestPair;
    private Texture? _trialLeft,_trialRight;
    private int _trialFirst=-1,_trialTicks;
    private float _trialPan;
    private readonly BattleClock _trialClock=new();
    private Action<BattleButton>? _trialControls;
    private string? _powerMovie;
    private bool TrialCapture => _powerMovie!=null || _shotPath!=null;
    private bool _trialRecordDone;
    private bool _trialNext;

    internal void ConfigurePowers(string? style,string? weapon,string? capture)
    {
        _powerLook=style?.ToUpperInvariant() switch {"A"=>false,"B"=>true,_=>null};
        _requestPair=string.Equals(style,"AB",StringComparison.OrdinalIgnoreCase);
        if(int.TryParse(weapon,out int k))_trialFirst=Math.Clamp(k-1,0,3);
        if(InPowerLab && !string.IsNullOrWhiteSpace(capture))_powerMovie=Path.GetFullPath(capture);
    }

    private void EnterPowerLab()
    {
        _pendingMap=null;
        _flatPerf=false;
        _trialFromMenu=true;
        _trialSlow=_trialNext=_trialLeaving=false;
        EnterTestMode();
        if(_mode==GameMode.Test){ FrameTrial(); return; }
        // EnterTestMode reports asset/INI errors to the existing menu.
        _trialFromMenu=false;
        _trial=null;
        ReleasePowers();
        ResetBattleWorld();
    }

    private void LeavePowerLab()
    {
        if(!_trialFromMenu){ Window.Close(); return; }
        if(_menu!=null)_playerFaction=_menu.SelectedFaction;
        _trialFromMenu=false;
        _trial=null;
        _trialLeaving=_trialNext=false;
        ReturnToMenu(escapeHeld:true);
        ResetBattleWorld();
    }

    private void MakeTrial(int? pick=null,bool? style=null)
    {
        BattleRules rules=BattleRules.Active??throw new InvalidDataException("超武试玩需要 Beta 作战规则");
        var lab=rules.Row("SuperPowerLab");
        if(!lab.Has("Enabled",true))throw new InvalidOperationException("SuperPowerLab is disabled.");
        if(pick==null)
        {
            _trialTour=lab.Has("Tour",true) && !TrialCapture;
            var order=PowerTrial.Order(lab);
            for(int i=0;i<4;i++)
            {
                int power=order[i].ToLowerInvariant() switch {"storm"=>0,"chrono"=>1,"nuke"=>2,_=>3};
                _trialLabels[i]=$"{i+1}   {PowerTrial.Names[power]}";
            }
            _trialVisible=lab.Has("ShowPanel",true);
            _trialPair=_powerMovie!=null || _requestPair || (_powerLook==null && lab.Has("Pair",true));
            _trialPan=lab.Value("PanSpeed",640,50,2400);
        }
        else
        {
            StopBattleAudio();
            StopWeatherBeds();
            _radarHp.Clear();
            _world=new GameWorld(_mapSize,_mapSize);
            _decals.Clear();_craterCells.Clear();_structureSnapshots.Clear();
            _lastWeatherStrikeVersion=0;_lastSeenEffectId=0;
            _weatherDarkness=0;_weatherFlashLeft=0;_wasStormActive=false;
            _siteAudio.Clear();_superState.Clear();_siteStart.Clear();
            _portals.Clear();
        }
        int scene=pick??(_trialFirst>=0?_trialFirst:lab.Int("Start",1,1,4)-1);
        _trial=new PowerTrial(_world,rules,scene);
        if(_playerFaction!=_world.PlayerFaction)_sound?.LoadAnnouncer(_world.PlayerFaction==Faction.Soviet);
        _playerFaction=_world.PlayerFaction;
        _elapsed=0;_trialTicks=0;_trialFree=false;_trialPaused=false;
        _trialClock.Reset();_battleClock.Reset();
        BindPowers(_powerMovie!=null?false:style??_powerLook);
        if(TrialCapture)
            Console.WriteLine($"PowerLab {_trial.Name} {(_power!.B?"B":"A")} enabled={PowerOn} quality={_power.Quality.Level} world={_world.Width} subjects={_trial.Team.Count} sites={_world.Structures.Count}");
        FrameTrial();
    }

    private void FrameTrial()
    {
        if(_trialFree || _trial is not {} trial)return;
        float t=trial.PilotTime;
        float change=Gate(t,trial.PanFrom,trial.PanTo);
        float k=change*change*change*(change*(change*6-15)+10);
        var site=trial.Source;
        var from=new Vector2(site.CenterX,site.CenterY);
        var dest=Vector2.Lerp(trial.Origin,trial.Target,.45f+.12f*Gate(t,trial.Fire,trial.Fire+1.48f));
        if(trial.Number==3 && trial.Team.Count>0)
        {
            Vector2 p=default;
            foreach(var u in trial.Team)p+=new Vector2(u.X,u.Y);
            p/=trial.Team.Count;
            dest=Vector2.Lerp(trial.Origin,p,Gate(t,trial.Fire+.48f,trial.Fire+2.09f)*.76f);
        }
        var point=Vector2.Lerp(from,dest,k);
        float size=MathF.Min(Width/1856f,Height/1024f);
        float pull=Gate(t,trial.PullAt,trial.PullEnd);
        float zoom=float.Lerp(trial.SiteZoom,float.Lerp(trial.Zoom,trial.EndZoom,pull),change);
        if(_trialPair)zoom*=float.Lerp(.86f,trial.PairScale,change);
        float arch=MathF.Sin(change*MathF.PI);
        _zoom=Math.Clamp(size*zoom*(1-.31f*arch),.26f,5f);
        float lift=float.Lerp(trial.SiteLift,float.Lerp(trial.FocusLift,trial.EndLift,pull),change);
        var at=PowerPoint(point.X,point.Y,lift);
        _cameraX+=at.X-Width*.5f;
        _cameraY+=at.Y-Height*.493f;
    }

    private void ChooseTrial(int index)
    {
        _trialTour=false;
        MakeTrial(index,ClassicPower);
    }

    private void TrialAction(int command)
    {
        switch(command)
        {
            case >=0 and <=3:ChooseTrial(command);break;
            case 4:case 5:_trialPair=false;_power!.B=command==5;FrameTrial();break;
            case 12:_trialPair=!_trialPair;FrameTrial();break;
            case 6:_trialPaused=!_trialPaused;break;
            case 7:MakeTrial(_trial!.Index,ClassicPower);break;
            case 8:_trialTour=!_trialTour;break;
            case 9:_trialFree=false;FrameTrial();break;
            case 10:_trialSlow=!_trialSlow;break;
            case 11:_trialVisible=!_trialVisible;break;
        }
    }

    private void HandleTrialButton(BattleButton button)
    {
        if(button==BattleButton.Hotkey)
        {
            int key=Input.EventKey&255;
            if(key==Key.Escape){_trialLeaving=true;return;}
            if(ChangePowerStyle(Input.EventChord)){_trialPair=false;FrameTrial();return;}
            int op=key switch {
                >=49 and <=52 => key-49, 9=>ClassicPower?4:5,
                Key.A=>4,Key.B=>5,Key.Space=>6,Key.R=>7,84=>8,
                Key.C=>9,86=>10,72=>11,68=>12,_=>-1};
            if(op>=0)TrialAction(op);
        }
        if(button==BattleButton.LeftDown && _trialVisible)
        {
            int hit=TrialPanel(false);
            if(hit>=0)TrialAction(hit);
        }
        if(button==BattleButton.RightDown)TrialAction(9);
    }

    private void UpdateTrial(float delta)
    {
        if(_trial==null || _trialRecordDone) return;
        if(_trialNext)
        {
            _trialNext=false;
            bool b=ClassicPower;
            MakeTrial((b || _trialPair) && _trialTour ? (_trial.Index+1)%4:_trial.Index,
                _trialTour && !_trialPair?!b:b);
        }
        if(!TrialCapture)
        {
            _trialControls??=HandleTrialButton;
            Input.DispatchBattleButtons(_trialControls);
            if(_trialLeaving){LeavePowerLab();return;}
            if(Input.WheelDelta!=0)
            {
                _trialFree=true;
                float old=Zoom;
                _zoom=Math.Clamp(_zoom*MathF.Pow(ZoomStep,Input.WheelDelta/120f),.5f,5f);
                float mx=Input.MouseX;
                if(_trialPair)mx+=mx<Width*.5f?Width*.25f:-Width*.25f;
                _cameraX=_viewOriginX+(_cameraX+mx-_viewOriginX)*(Zoom/old)-mx;
                _cameraY=_viewOriginY+(_cameraY+Input.MouseY-_viewOriginY)*(Zoom/old)-Input.MouseY;
            }
            int dx=(Input.IsKeyDown(Key.Right)?1:0)-(Input.IsKeyDown(Key.Left)?1:0);
            int dy=(Input.IsKeyDown(Key.Down)?1:0)-(Input.IsKeyDown(Key.Up)?1:0);
            if(dx!=0||dy!=0)
            {
                _trialFree=true;
                _cameraX+=dx*_trialPan*delta*Zoom;
                _cameraY+=dy*_trialPan*delta*Zoom;
                ClampCamera();
            }
            if(_trialPaused)return;
        }
        int n=TrialCapture?1:_trialClock.Advance(_trialSlow?delta*.25f:delta);
        for(int j=0;j<n;j++)
        {
            float t=(++_trialTicks)*BattleClock.Step;
            _elapsed=t;
            bool fire=_trial.Fired;
            _trial.BeforeStep(t);
            FrameTrial();
            UpdateSimulation(BattleClock.Step);
            if(TrialCapture && (!fire && _trial.Fired || _trialTicks%60==0))
                Console.WriteLine($"#{_trialTicks} {_trial.Stage} launch={_trial.Fired} clock={_world.MatchSeconds:0.00} strikes={_world.WeatherStrikeVersion} fields={_power!.Events.Count} coats={_power.Protected.Count}");
            if(!TrialCapture && _trialTicks>=MathF.Round(_trial.Length*60))
            {
                _trialNext=true;
                break;
            }
        }
    }

    private void CopyTrial(ref Texture? scene)
    {
        if(scene==null || scene.Width!=Width || scene.Height!=Height)
        {
            scene?.Dispose();
            scene=Texture.CaptureScreen(Width,Height);
        }
        else scene.RecaptureScreen();
    }

    private void DrawTrialPair()
    {
        bool previous=ClassicPower;
        try
        {
            _power!.B=false;
            DrawFrameContent();
            CopyTrial(ref _trialLeft);
            _power.B=true;
            DrawFrameContent();
            CopyTrial(ref _trialRight);
        }
        finally { _power!.B=previous; }
        int left=Width/2;
        // Screen copies are top-down, in contrast to tiled sprite uploads.
        Renderer.DrawRegion(_trialLeft!, (Width-left)/2,0,left,Height,0,0,left,Height,flipV:true);
        Renderer.DrawRegion(_trialRight!, (Width-left)/2,0,Width-left,Height,left,0,Width-left,Height,flipV:true);
        TrialRect(left-1,0,2,Height,TrialInk);
    }

    private void DrawTrial()
    {
        if(_trial==null || _trialRecordDone)return;
        if(_trial.SkipFade>.05f && MathF.Abs(_trial.PilotTime-_trial.SkipAt)<_trial.SkipFade)
        {
            float u=1-Gate(MathF.Abs(_trial.PilotTime-_trial.SkipAt),.05f,_trial.SkipFade);
            TrialRect(0,0,Width,Height,TrialInk,.94f*u);
            if(_trialVisible && u>.2f)
            {
                var label="快进至铁幕解除";
                var size=UiText.Measure(label,22,true);
                UiText.Draw(Renderer,label,(Width-size.Width)/2,(Height-size.Height)/2,22,TrialWhite,u,true);
            }
        }
        if(_powerMovie!=null)
        {
            if(_trialVisible){TrialSlate(false);TrialSlate(true);}
            RecordPowerFrame();
        }
        else if(_trialVisible)TrialPanel(true);
    }
}
#endif
