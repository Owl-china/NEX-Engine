#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static readonly string[] CameraKinds={"全部","步兵","车辆","飞机","舰船","建筑","动物"};
    private readonly List<object> _subjects=new();
    private readonly HashSet<int> _cameraHeld=new();
    private bool _observing,_cleanView,_freeze,_slow,_oldCursor;
    private (float X,float Y,float Z) _returnView;
    private object? _subject;
    private int _filter,_panX,_panY;
    private string _caption="",_notice="";
    private float _noticeTime;
    private BattleRecorder? _recorder;
    private Task<string>? _saving;

    private bool CameraKey(int key)
    {
        if(Input.IsKeyDown(key))return _cameraHeld.Add(key);
        _cameraHeld.Remove(key);
        return false;
    }
    private void LeaveObserver()
    {
        if(!_observing)return;
        StopRecording();
        _noticeTime=0;
        _observing=false;
        (_cameraX,_cameraY,_zoom)=_returnView;
        Window.CursorVisible=_oldCursor;
        _subject=null;
        _subjects.Clear();
        ClampCamera();
    }
    private void StopRecording()
    {
        if(_recorder==null)return;
        _saving=_recorder.Finish();
        _recorder=null;
    }
    private void Notice(string message){_notice=message;_noticeTime=4;}
    private void ToggleRecording()
    {
        if(_recorder!=null){StopRecording();return;}
        if(_saving!=null)return;
        try{_recorder=new(Width,Height);_noticeTime=0;}
        catch(Exception e){Console.WriteLine(e);Notice("无法开始录像，请检查 ThirdParty / Media 和磁盘权限");}
    }
    private static int Kind(Unit u)=>u.IsAircraft?3:u.IsNaval?4:UnitCatalog.IsInfantry(u.Type)?1:2;
    private bool Trackable(Unit u)=>!u.IsDead&&!u.IsLoaded&&!u.IsDockedOnCarrier&&!IsHiddenFromPlayer(u);
    private bool Trackable(Structure s)=>!s.IsDead&&!IsHiddenFromPlayer(s);

    // Build the list only for a keypress. Keep the actual object, never its transient list index.
    private void Cycle(int step)
    {
        _subjects.Clear();
        if(_filter<=4)
            foreach(var u in _world.Units)
                if((_filter==0||_filter==Kind(u))&&Trackable(u))_subjects.Add(u);
        if(_filter is 0 or 5)
            foreach(var s in _world.Structures)if(Trackable(s))_subjects.Add(s);
        if(_filter is 0 or 6)_wildlife?.Subjects(_subjects);
        if(_subjects.Count==0){_subject=null;Notice("当前视野内没有可观察的"+CameraKinds[_filter]);return;}
        int i=_subject==null?-1:_subjects.IndexOf(_subject);
        _subject=_subjects[i<0?(step>0?0:_subjects.Count-1):(i+step+_subjects.Count)%_subjects.Count];
        _subjects.Clear();
        _noticeTime=0;
    }

    private void Follow()
    {
        Vector2 p;
        switch(_subject)
        {
            case Unit u when Trackable(u):
                var f=FeetPosition(u);
                p=new(f.X,f.Y-AircraftHoverLift(u)-10*Zoom);
                _caption=$"{CameraKinds[Kind(u)]}   {u.Type}   #{u.Id}";
                break;
            case Structure s when Trackable(s):
                var b=TileToScreen(s.CenterX,s.CenterY);
                p=new(b.X+30*Zoom,b.Y-GroundLift(s.CenterX,s.CenterY)-38*Zoom);
                _caption=$"建筑   {s.Type}   #{s.Id}";
                break;
            default:
                if(_wildlife==null||!_wildlife.Locate(_subject,out p,out _caption))
                {_subject=null;return;}
                p.Y-=Wildlife.CenterHeight(_subject)*Zoom;
                break;
        }
        _cameraX+=p.X-Width*.5f;
        _cameraY+=p.Y-Height*.5f;
    }

    private bool UpdateObserver(ref float delta)
    {
        if(_saving is {IsCompleted:true}){Notice(_saving.Result);_saving=null;}
        _noticeTime-=delta;
        bool toggle=CameraKey(0x7A);
        if(_observing&&(toggle||Input.IsKeyDown(Key.Escape)))
        {
            _waitEscape=Input.IsKeyDown(Key.Escape);
            LeaveObserver();
            _wildlife?.Advance(0);
            return true;
        }
        if(!_observing)
        {
            if(!toggle||_matchOver||_overview||TerrainPreview)return false;
            HandleBattleButton(BattleButton.Cancel);
            _returnView=(_cameraX,_cameraY,_zoom);
            _oldCursor=Window.CursorVisible;
            Window.CursorVisible=true;
            _observing=true;
            _cleanView=_freeze=_slow=false;
            _filter=0;
            foreach(var u in _world.SelectedUnits)if(Trackable(u)){_subject=u;break;}
            if(_subject==null && _world.SelectedStructure is {} s && Trackable(s))_subject=s;
            _panX=Input.MouseX;_panY=Input.MouseY;
        }
        if(CameraKey(Key.R))ToggleRecording();
        if(CameraKey('H'))_cleanView=!_cleanView;
        if(CameraKey(Key.Space))_freeze=!_freeze;
        if(CameraKey('V'))_slow=!_slow;
        if(CameraKey(9))Cycle(Input.IsKeyDown(Key.Shift)?-1:1);
        for(int i=0;i<CameraKinds.Length;i++)
            if(CameraKey('0'+i))
            {
                if(i==6&&_filter==6&&_wildlife?.NextSpecies(_subject) is {} next)
                    _subject=next;
                else {_filter=i;_subject=null;Cycle(1);}
            }
        int x=Input.MouseX,y=Input.MouseY;
        if(Input.LeftPressed)
        {
            var tile=ScreenToTile(x,y);
            _subject=(object?)PickUnitAtScreen(x,y)??_wildlife?.Pick(x,y)??PickStructureAtScreen(x,y,tile.X,tile.Y);
            _filter=0;
        }
        float dx=0,dy=0,speed=delta*(Input.IsKeyDown(Key.Shift)?1700:730);
        if(Input.IsKeyDown(Key.W)||Input.IsKeyDown(Key.Up))dy-=speed;
        if(Input.IsKeyDown(Key.S)||Input.IsKeyDown(Key.Down))dy+=speed;
        if(Input.IsKeyDown(Key.A)||Input.IsKeyDown(Key.Left))dx-=speed;
        if(Input.IsKeyDown(Key.D)||Input.IsKeyDown(Key.Right))dx+=speed;
        if(Input.RightDown&&!Input.RightPressed){dx+=_panX-x;dy+=_panY-y;}
        _panX=x;_panY=y;
        if(dx!=0||dy!=0||Input.RightPressed){_subject=null;_cameraX+=dx;_cameraY+=dy;}
        if(Input.WheelDelta!=0)
        {
            float old=Zoom;
            _zoom=Math.Clamp(old*MathF.Pow(1.17f,Input.WheelDelta/120f),MinimumViewZoom(),14f);
            _cameraX=_viewOriginX+(_cameraX+x-_viewOriginX)*(Zoom/old)-x;
            _cameraY=_viewOriginY+(_cameraY+y-_viewOriginY)*(Zoom/old)-y;
        }
        if(_subject!=null)Follow();
        if(_freeze){ClampCamera();_wildlife?.Advance(0);return true;}
        if(_slow)delta*=.25f;
        return false;
    }

    private void DrawObserver()
    {
        if(_recorder!=null&&!_recorder.Capture(Width,Height))
        {StopRecording();Notice("录像已停止，窗口尺寸改变或编码器退出");}
        if(_cleanView)return;
        float x=Math.Max(12,(Width-820)*.5f),y=Height-106;
        Renderer.Fill(x,y,820,86,.022f,.054f,.066f,.9f);
        Renderer.Fill(x,y,4,86,.4f,.83f,.71f,1);
        UiText.Draw(Renderer,_subject==null?"自由镜头":_caption,x+18,y+10,19,(226,242,237));
        string speed=_freeze?"已暂停":_slow?"慢放 ¼":"正常";
        UiText.Draw(Renderer,$"{Zoom:0.0}×    {speed}    /    {CameraKinds[_filter]}",x+272,y+11,17,(142,218,197));
        bool rec=_recorder!=null;
        int sec=_recorder?.Seconds??0;
        string state=rec?$"●  {sec/60:00}:{sec%60:00}   R 停止":_saving!=null?"正在保存…":"R  开始录像";
        UiText.Draw(Renderer,state,x+642,y+10,18,rec?((byte)255,(byte)125,(byte)108):((byte)229,(byte)232,(byte)222));
        Renderer.Fill(x+18,y+42,782,1,.31f,.51f,.48f,.5f);
        UiText.Draw(Renderer,"左键跟拍   右拖平移   滚轮缩放   Tab 切换   空格暂停   V 慢放   H 隐藏   F11 退出",x+18,y+53,17,(182,204,203));
        string hint=_noticeTime>0?_notice:"0 全部    1 步兵    2 车辆    3 飞机    4 舰船    5 建筑    6 动物 / 换物种";
        float w=UiText.Measure(hint,16).Width+30;
        Renderer.Fill((Width-w)/2,y-39,w,34,.022f,.054f,.066f,.86f);
        UiText.Draw(Renderer,hint,(Width-w)/2+15,y-33,16,(188,225,210));
    }
}
#endif
