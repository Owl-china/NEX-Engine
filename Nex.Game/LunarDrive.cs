#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private LunarGround? _lunarGround;
    private Unit? _testTank;
    private bool _lunarFollow,_manualDrive,_hideDrive,_pauseDrive,_lunarBlocked;
    private float _holdDrive, _goalTime;
    private int _driveLeg;
    private (float X,float Y) _lunarGoal;
    private readonly List<Vector2> _tracks=new();
    private static readonly (float X,float Y)[] Traverse =
        [(52.5f,64.5f),(45.5f,71.5f),(52.5f,64.5f),(59.5f,56.5f)];

    private string? _driveFrames;
    private void StartDrive()
    {
        _testTank=_world.Spawn("gtnk",PlayerOwner,59.5f,56.5f,2.5f);
        _testTank.SetBodyAngle(MathF.Atan2(8,-7));
        _battleClock.Reset();
        _hideDrive=_shotPath!=null && _mapOrdinal!=8 && _mapOrdinal!=16 && Environment.GetEnvironmentVariable("NEX_LUNAR_HUD")!="1";
        _holdDrive=.42f;
        InitExpedition();
        if(_shotPath!=null && Environment.GetEnvironmentVariable("NEX_LUNAR_SEQUENCE")=="1")
            _driveFrames=Directory.CreateDirectory(Path.GetFullPath(_shotPath)+".frames").FullName;
    }

    private void UpdateDrive(float delta)
    {
        if(_testTank is not {} u || _lunarGround is not {} g)return;
        if(_driveFrames!=null && _frames>0)
            CaptureFrame(Path.Combine(_driveFrames,$"frame{_frames:D4}.bmp"));
        if(CameraKey('H')) _hideDrive=!_hideDrive;
        if(CameraKey('P')) _pauseDrive=!_pauseDrive;
        if(CameraKey('R'))
        {
            _world.OrderStop(u);
            _manualDrive=_pauseDrive=_hideDrive=false;
            _goingTo=null;_instrument=0;
            _driveLeg=0;
            _holdDrive=0;
            FocusLunar(8);
        }
        if(Input.IsKeyDown(Key.Space))return;
        bool used=UpdateExpedition(u,g,_shotPath!=null?1f/30:Math.Clamp(delta,0,.09f));
        if(Input.LeftPressed && !used)
        {
            float px=(Input.MouseX+_cameraX-_viewOriginX)/Zoom;
            float py=(Input.MouseY+_cameraY-_viewOriginY)/Zoom-_mapSize*15;
            var (x,y)=g.Pick(px,py);
            _lunarBlocked=!_world.IsPassable(x,y);
            _lunarGoal=(x+.5f,y+.5f);
            _goalTime=1.8f;
            if(!_lunarBlocked)
            {
                _manualDrive=true;
                _pauseDrive=_hideDrive=false;
                _world.OrderMove(u,_lunarGoal.X,_lunarGoal.Y);
                _lunarBlocked=!u.HasRemainingPath && MathF.Abs(u.X-x-.5f)+MathF.Abs(u.Y-y-.5f)>1;
            }
        }
        _goalTime-=delta;
        if(!_pauseDrive && (!_hideDrive || _shotPath==null || _expDemo))
        {
            int steps=_battleClock.Advance(_shotPath!=null?1f/30:delta);
            for(int i=0;i<steps;i++)
            {
                if(!_manualDrive && !u.HasRemainingPath && (_holdDrive-=BattleClock.Step)<=0)
                {
                    var goal=Traverse[_driveLeg];
                    _world.OrderMove(u,goal.X,goal.Y);
                    _driveLeg=(_driveLeg+1)%Traverse.Length;
                    _holdDrive=.36f;
                }
                _world.Update(BattleClock.Step);
                var pos=new Vector2(u.X,u.Y);
                if(_tracks.Count==0 || Vector2.DistanceSquared(pos,_tracks[^1])>.12f*.12f)
                {
                    if(_tracks.Count!=0)StampTrack(_tracks[^1],pos);
                    _tracks.Clear();
                    _tracks.Add(pos);
                }
            }
        }
        if(_lunarFollow)
        {
            var (x,y)=u.RenderPosition(_battleClock.Fraction);
            _cameraX=_viewOriginX+(x-y)*30*Zoom-Width*.5f;
            _cameraY=_viewOriginY+(x+y)*15*Zoom-GroundLift(x,y)-Height*.48f;
        }
    }

    private UnitLight LunarUnitLight(Unit unit)
    {
        float sign=_dynamicSun?-_sunLean*.5f:_lunarLight==1?-1:1;
        float slope=_dynamicSun?_sunPitch:_lunarLight switch {1=>.79f,2=>3.45f,_=>1.22f};
        var sun=Vector3.Normalize(new Vector3(-2*sign-1,2*sign-1,slope*1.414214f));
        float direct=1;
        if(_lunarGround is {} g)
        {
            float z=g.Level(unit.X,unit.Y);
            for(int i=1;i<=30;i++)
                if(g.Level(unit.X+i*sun.X*.35f,unit.Y+i*sun.Y*.35f)>z+.35f*i*sun.Z/.4652f+.22f)
                {direct=.24f;break;}
        }
        return new UnitLight(sun,direct,Vector3.UnitZ,Vector3.Zero);
    }

    private (float X,float Y) LunarPoint(float x,float y)
        => (_viewOriginX+(x-y)*30*Zoom-_cameraX,_viewOriginY+(x+y)*15*Zoom-GroundLift(x,y)-_cameraY);

    private void DrawLunarDrive()
    {
        if(_testTank is not {} u || _lunarGround is not {} g || Input.IsKeyDown(Key.Space))return;
        CastMoonDay();
        foreach(var (a,b) in _imprints.Values)
        {
            if(MathF.Abs((a.X-a.Y)*30*Zoom+_viewOriginX-_cameraX-Width/2)>Width/2+64)continue;
            var side=Vector2.Normalize(new Vector2(a.Y-b.Y,b.X-a.X))*.231f;
            for(int j=-1;j<=1;j+=2)
            {
                var p=a+side*j;var q=b+side*j;
                var pa=LunarPoint(p.X,p.Y);var pb=LunarPoint(q.X,q.Y);
                float offset=10.5f*Zoom;
                float alpha=.245f;
                Renderer.DrawLine(pa.X,pa.Y+offset,pb.X,pb.Y+offset,MathF.Max(1,Zoom*3.25f),.07f,.08f,.11f,alpha);
                if (Zoom>=1.1f)
                {
                    float dx=(side.X-side.Y)*5*Zoom,dy=(side.X+side.Y)*2.5f*Zoom;
                    Renderer.DrawLine(pa.X-dx,pa.Y+offset-dy,pa.X+dx,pa.Y+offset+dy,Zoom,.09f,.09f,.1f,alpha*.95f);
                }
            }
        }
        DrawExpeditionWorld(u,false);
        if(_goalTime>0 && !_hideDrive)
        {
            var p=LunarPoint(_lunarGoal.X,_lunarGoal.Y);
            Renderer.FillDiamond(p.X,p.Y,TileWidth*Zoom/2,TileHeight*Zoom/2,_lunarBlocked?1:.36f,_lunarBlocked?.3f:1,.55f,.45f);
        }
        if(!_hideDrive || _shotPath==null || _expDemo)DrawScene();
        DrawExpeditionWorld(u,true);
        if(_hideDrive)return;
        ExpeditionHud(u,g);
        var (rx,ry)=u.RenderPosition(_battleClock.Fraction);
        var tank=LunarPoint(rx,ry);
        if(Zoom<1.9f && tank.X>10 && tank.X<Width-10 && tank.Y>50 && tank.Y<Height)
        {
            float y=tank.Y-32*Zoom;
            Renderer.DrawLine(tank.X-5,y-5,tank.X,y,2,.55f,1,.87f,.92f);
            Renderer.DrawLine(tank.X+5,y-5,tank.X,y,2,.55f,1,.87f,.92f);
        }
        int grade=(int)MathF.Round(100*g.Grade(u));
        int speed=(int)MathF.Round(g.Speed(u)*100);
        string stage=_pauseDrive?"已暂停":!u.HasRemainingPath?"停车":grade>=5?"上坡":grade<=-5?"下坡":"平地";
        string state=_goalTime>0 && _lunarBlocked?"目标不可达":_manualDrive?"手动驾驶":"环形山穿越";
        float left=22,top=Height-119;
        Renderer.Fill(left,top,448,96,.025f,.044f,.077f,.88f);
        Renderer.Fill(left,top,3,96,.38f,.86f,.80f,1);
        UiText.Draw(Renderer,state,left+17,top+10,17,(144,236,217));
        UiText.Draw(Renderer,stage,left+140,top+10,17,(242,245,248));
        UiText.Draw(Renderer,$"坡度 {grade:+0;-0;0}%",left+211,top+10,17,(236,242,248));
        UiText.Draw(Renderer,$"限速 {speed}%",left+330,top+10,17,(236,242,248));
        // 车体朝向前后各五格的剖面，竖线是履带中心。
        var (sn,cs)=MathF.SinCos(u.BodyAngle);
        float last=0;
        for(int i=-50;i<=50;i++)
        {
            float x=left+228+i*4.12f;
            float y=top+Math.Clamp(64-6*g.Level(rx+.1f*i*cs,ry+.1f*i*sn),39,88);
            if(i>-50)Renderer.DrawLine(x-4.12f,last,x,y,1.8f,.58f,.78f,.84f,.96f);
            if(i==0)
            {
                Renderer.DrawLine(x,top+37,x,top+88,1,.56f,.93f,.82f,.8f);
                Renderer.Fill(x-3,y-3,6,6,.52f,1,.85f,1);
            }
            last=y;
        }
        if(Width>1120)
        {
            float x=Width-545;
            Renderer.Fill(x,Height-59,522,36,.025f,.044f,.077f,.84f);
            UiText.Draw(Renderer,"左键 行驶 / 调查     8 跟车     9 登月区     Tab 巡览     F1 操作说明",x+13,Height-52,15,(222,235,242));
        }
    }
}
#endif
