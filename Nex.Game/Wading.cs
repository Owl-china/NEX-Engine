#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    // 不在单位原图上画水线，按插值后的落脚点裁掉水下部分。
    private float Immersion(Unit unit)
    {
        if(unit.IsNaval || (unit.IsHovering && !BattleMedia.Has("SwimTypes",unit.Type)) || unit.IsAircraft || unit.IsDead || _world.Sea==null) return 0;
        var (x,y)=unit.RenderPosition(_battleClock.Fraction);
        if(_world.OnBridge(unit,x,y)) return 0;
        return ImmersionAt(x,y);
    }

    private float ImmersionAt(float x,float y)
    {
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        if(!_world.IsBeach(i,j))return 0;
        float u=x-i,v=y-j;
        var tile=_waterDepth[i,j];
        if(tile.Pond)
        {
            var bank=_shoreline?.Patch(i,j) is {} coast ? Shoreline.Sample(coast,u,v) : default;
            return WaterDepthMap.PondImmersion(OceanMesh.BankDistance(tile,bank,tile.Depth(u,v)));
        }
        float height=_waterDepth.WadingDepth(x,y);
        if(_shoreline?.Patch(i,j) is {} patch)
        {
            var edge=Shoreline.Sample(patch,u,v);
            var swash=_sea.ShoreAt(x,y,edge.Distance,edge.Weight,edge.Exposure,_sea.HeightAt(x,y));
            float baseline=_waterDepth[i,j].OnBank ? 0f : 1f;
            height*=float.Lerp(baseline,swash.Immersion,swash.Coverage);
        }
        if(_waterDepth[i,j].Bed==Seabed.Sandbar)height*=.92f;
        return height;
    }

    private float FootWaterline(Unit unit,float y,float wet)
        => y-Zoom*wet*(.85f+MathF.Sin(3.5f*_sea.Time+unit.Id)*.44f+.55f*_sea.Tide);

    // 同一条水线切分水上、折射和没入水下的部分。水下只留几行随深度衰减的轮廓。
    private void DrawFootSoldier(Unit unit,Texture tex,float sx,float sy,float sw,ref float sh,
        float left,ref float top,float width,ref float height,float feetX,float feetY,float bodyPixels)
    {
        if(unit.ExternallyLifted)
        {
            float pivotY = feetY-Zoom*Math.Clamp(bodyPixels*.42f,3f,13f);
            _unitPicks.Anchor(unit,feetX,pivotY);
            Renderer.DrawLitUnit(tex,sx,sy,sw,sh,left,top,width,height,LightAtUnit(unit),
                unit.VortexTumble,feetX,pivotY);
            _unitPicks.Sprite(unit,tex.Coverage,left,top,width,height,sx,sy,sw,sh,unit.VortexTumble,feetX,pivotY);
            return;
        }
        if(unit.IsNaval && _fleet.TryGetValue(unit,out var track) && track.Swimmer is {} swimmer)
        {
            var bounds=tex.OpaqueBounds;
            _unitPicks.Anchor(unit,feetX,top+(bounds.Top+bounds.Bottom)*.5f*Zoom);
            Renderer.DrawLitUnit(tex,sx,sy,sw,sh,left,top,width,height,LightAtUnit(unit),
                waterCover:swimmer.Wake.Cover);
            _unitPicks.Sprite(unit,tex.Coverage,left,top,width,height,sx,sy,sw,sh);
            return;
        }
        if(unit.Swimming)
        {
            float wave=MathF.Sin(_sea.Time*3.15f+unit.Id)*.65f;
            top+=wave*Zoom;
            _unitPicks.Anchor(unit,feetX,feetY+(wave-bodyPixels*.5f)*Zoom);
            Renderer.DrawLitUnit(tex,sx,sy,sw,sh,left,top,width,height,LightAtUnit(unit));
            _unitPicks.Sprite(unit,tex.Coverage,left,top,width,height,sx,sy,sw,sh);
            if(!unit.IsDead)StepInWater(unit,feetX,feetY+(wave-BattleMedia.Number("SwimLift",4))*Zoom,1);
            return;
        }
        float wet=Immersion(unit);
        float waterline=FootWaterline(unit,feetY,wet);
        float baseTop=top;
        if(wet>.01f)
        {
            float anchor=(feetY-top)/Zoom;
            // SHP 的靴底和投影可能占到下方七八行像素，先没过这段再逐渐升至腰部。
            float sink=Math.Clamp(bodyPixels*.54f,6f,17f)*wet*(1.84f-.84f*wet);
            float above=Math.Clamp(anchor-sink,1f,sh);
            float below=Math.Min(sh-above,Math.Min(sink,3.5f));
            if(below>.01f)
            {
                float offset=Zoom*.52f*MathF.Sin(_sea.Time*5+unit.Id);
                Renderer.DrawRegionShaded(tex,sx,sy+above,sw,below,left+offset,waterline,
                    width,below*Zoom*.78f,.26f,.26f,0,0);
            }
            sh=above;
            height=above*Zoom;
            top=waterline-height;
        }
        float torso=feetY-bodyPixels*.5f*Zoom+(top-baseTop);
        _unitPicks.Anchor(unit,feetX,wet>.01f?Math.Min(torso,(top+waterline)*.5f):torso);
        Renderer.DrawLitUnit(tex,sx,sy,sw,sh,left,top,width,height,LightAtUnit(unit));
        _unitPicks.Sprite(unit,tex.Coverage,left,top,width,height,sx,sy,sw,sh);
        if(!unit.IsVehicle && wet>.01f) StepInWater(unit,feetX,waterline,wet);
    }

    private readonly record struct Trace(float X,float Y,float Time,bool Mud);
    private readonly List<Trace> _washMarks=new();
    private readonly Dictionary<int,(float X,float Y,float Time)> _lastContact=new();
    private void DrawVehicleWash(Unit unit,float x,float y)
    {
        if(unit.ExternallyLifted || x<0 || x>Width || y<0 || y>Height)return;
        float wet=Immersion(unit);
        var (px,py)=unit.RenderPosition(_battleClock.Fraction);
        if(wet<.02f)
        {
            if(_lastContact.TryGetValue(unit.Id,out var past) && _elapsed-past.Time<.65f &&
                _world.TerrainAt((int)px,(int)py)==TerrainType.Clear &&
                MathF.Abs(px-past.X)+MathF.Abs(py-past.Y)>.29f)
            {
                if(_washMarks.Count<480)_washMarks.Add(new(px,py,_elapsed,true));
                _lastContact[unit.Id]=(px,py,past.Time);
            }
            return;
        }
        if(unit.State==UnitState.Moving && (!_lastContact.TryGetValue(unit.Id,out var mark)
            || _elapsed-mark.Time>.115f && MathF.Abs(px-mark.X)+MathF.Abs(py-mark.Y)>.11f))
        {
            _lastContact[unit.Id]=(px,py,_elapsed);
            if(_washMarks.Count<480)_washMarks.Add(new(px,py,_elapsed,false));
        }
        float radius=Zoom*16;
        // 从车体地面落点向前偏到履带前缘。
        float cy=y+Zoom*6.3f;
        float phase=unit.Id+_elapsed*10;
        bool moving=unit.State==UnitState.Moving;
        for(int i=0;i<10;i++)
        {
            float u=(i-5)*.2f;
            float a=cy+radius*.32f*(1-u*u)+Zoom*.44f*MathF.Sin(phase+3*i);
            float b=a-radius*.12f*u;
            float x0=x+radius*u;
            Renderer.DrawLine(x0,a,x0+radius*.22f,b,Zoom*4.1f,.32f,.46f,.45f,wet*.50f);
            if(!moving || MathF.Sin(phase+i)<-.33f)continue;
            Renderer.DrawLine(x0,a,x0+radius*.17f,b-Zoom,Zoom*.85f,.82f,.9f,.86f,wet*.76f);
            if(i==1 || i==8)
                Renderer.DrawLine(x0,a,x0+u*Zoom*2,a-Zoom*(2+MathF.Sin(phase)),Zoom,.8f,.91f,.9f,wet*.72f);
        }
    }
    // 仅命令行演练模式。使用已生成的真实岸格与普通移动指令，不改变对局地图。
    private void StartLandingDrill()
    {
        float best=float.MaxValue;
        int bx=-1,by=-1,dx=0,dy=0;
        var center=ScreenToTile(SidebarLeft/2,Height/2);
        foreach(var (x,y,_) in _waterCells)
        {
            if(_waterDepth[x,y] is not {Kind:WaterKind.Beach,OnBank:false,Bed:Seabed.Sand})continue;
            foreach(var (a,b) in new[]{(0,1),(0,-1),(1,0),(-1,0)})
            {
                if(!_world.IsBeach(x-b*2,y+a*2)||!_world.IsBeach(x+b*2,y-a*2)
                    || _world.TerrainAt(x+a,y+b)!=TerrainType.Clear
                    || _waterDepth.KindAt(x-5*a,y-5*b)!=WaterKind.Shallow
                    || _waterDepth[x-4*a,y-4*b].BeachRow!=5)continue;
                bool ok=true;
                for(int row=0;row<5;row++)
                {
                    int u=x-a*row,v=y-b*row;
                    if(_waterDepth[u,v].BeachRow!=row+1||_world.HasUnitAt(u,v)||!_world.IsPassable(u,v))ok=false;
                }
                for(int i=-3;i<=3;i++)
                for(int j=0;j<=3;j++)
                {
                    int u=x+a*j+b*i,v=y+b*j-a*i;
                    if(!_world.IsPassable(u,v)||_world.HasUnitAt(u,v)||_world.LevelAt(u,v)!=_world.LevelAt(x,y)
                        ||j==0&&(!_world.IsBeach(u,v)||_waterDepth[u,v].Bed==Seabed.Rock))ok=false;
                }
                if(!ok)continue;
                float dist=(x-center.X)*(x-center.X)+(y-center.Y)*(y-center.Y);
                if(dist>=best)continue;
                best=dist;bx=x;by=y;dx=a;dy=b;
            }
        }
        if(bx<0)return;
        var group=new List<Unit>();
        void Add(string type,int side,int row,int goal)
        {
            float x=bx+.5f+dy*side,y=by+.5f-dx*side;
            var unit=_world.Spawn(type,PlayerOwner,x+dx*row,y+dy*row,2f);
            group.Add(unit);
            if(row!=goal)_world.OrderMove(unit,x+dx*goal,y+dy*goal);
        }
        Add("gtnk",-2,0,0);
        Add("gi",0,-4,-4);
        Add("gi",0,-2,-2);
        Add("gi",0,0,0);
        Add("gi",1,1,-3);
        Add("fv",3,2,0);
        Add("gtnk",-1,3,1);
        Add("gi",-3,3,1);
        _zoom=3.05f;
        CenterCameraOn(group);
        _cameraY-=GroundLift(bx,by);
    }

    // Only the explicit --mode pond test loads a formation. Normal games
    // and the camera-only city preview keep all their original occupants.
    private void StartPondDrill()
    {
        var rules=InlandWater.Config;
        if(_mapOrdinal!=rules.PondDrillMap || !MapPonds || _world.Sea==null)return;
        int count=0,sumX=0,sumY=0;
        foreach(string order in rules.PondDrillUnits.Split('|',StringSplitOptions.RemoveEmptyEntries))
        {
            var p=order.Split(',',StringSplitOptions.TrimEntries);
            if(p.Length!=5 || !int.TryParse(p[1],out int x) || !int.TryParse(p[2],out int y) ||
                !int.TryParse(p[3],out int u) || !int.TryParse(p[4],out int v))continue;
            string type=p[0].ToLowerInvariant();
            var speed=InfantryRules.Get(type)?.Speed ?? UnitRules.Get(type)?.Speed;
            if(!CanRenderMapUnit(type) || speed is not >0 || !_world.IsPassable(x,y) ||
                !_world.IsPassable(u,v) || !_waterDepth[u,v].Pond ||
                _world.HasUnitAt(x,y) || _world.HasUnitAt(u,v))continue;
            var unit=_world.Spawn(type,PlayerOwner,x+.5f,y+.5f,speed.Value);
            _world.OrderMove(unit,u+.5f,v+.5f);
            sumX+=u;sumY+=v;count++;
        }
        Console.WriteLine($"Pond drill: {count} move orders on map {_mapOrdinal}");
        if(count==0)return;
        _zoom=rules.PondDrillZoom;
        FocusPosition((int)MathF.Round((float)sumX/count),(int)MathF.Round((float)sumY/count),SidebarLeft*.5f);
    }

    private const float AbyssSounding=.78f;
    private void DrawDepthHint()
    {
        var p=SurfacePointAt(Input.MouseX,Input.MouseY);
        int x=(int)MathF.Floor(p.X),y=(int)MathF.Floor(p.Y);
        if(_waterDepth.KindAt(x,y)==WaterKind.None || !_weatherLab&&!_world.Fog.IsExplored(x,y))return;
        var tile=_waterDepth[x,y];
        string band=tile.Kind switch {
            WaterKind.Beach=>"浅滩", WaterKind.Shallow=>"浅水区", WaterKind.Coastal=>"中水区",
            _=>"深水区"
        };
        string bed=tile.Bed switch {
            Seabed.Mud=>"泥质", Seabed.Gravel=>"砾石", Seabed.Rock=>"岩石",
            Seabed.Reef=>"暗礁", Seabed.Coral=>"珊瑚礁", Seabed.Grass=>"海草床",
            Seabed.Sandbar=>"沙洲", Seabed.Estuary=>"浑浊水域", Seabed.Sinkhole=>"塌陷坑",
            Seabed.Trench=>"海沟", Seabed.SeaCave=>"海洞",
            _=>tile.Kind switch { WaterKind.Beach=>"可涉水", WaterKind.Ocean or WaterKind.Deep=>"大陆架外",
                WaterKind.Coastal=>"大陆架", _=>"沙底" }
        };
        var freshwater=_oceanMesh.Fresh?.Get(x,y).Sample(p.X-x,p.Y-y) ?? default;
        if(tile.Pond)
        {
            band="池塘";
            bed="可涉水";
        }
        else if(freshwater.W>.05f){
            bool city=_oceanMesh.Fresh!.Urban;
            band=freshwater.W<.96f ? "河口" : freshwater.Z>.7f ? "小溪" :
                freshwater.Z>.18f ? city ? "城市河道" : "河流" : city ? "城市池塘" : "湖泊";
            bed=tile.Kind==WaterKind.Beach ? "浅滩" : city ? "沉积河底" :
                freshwater.Z>.7f ? "卵石" : tile.Depth(p.X-x,p.Y-y)>4 ? "深水" : "砂砾";
        }
        else if(_oceanMesh.Laboratory is {} floor && tile.Kind!=WaterKind.Beach){
            float d=floor.Sounding(x,y,p.X-x,p.Y-y,tile.Depth(p.X-x,p.Y-y));
            band=d switch {<.104f=>"近海",<.29f=>"中海",<AbyssSounding=>"海悬崖",_=>"深海"};
            if(floor.Inland(x,y)){band="内陆湖";if(tile.Bed==Seabed.Sand)bed="湖底沙砾";}
            else if(d>=AbyssSounding)bed="深渊";
            else if(d>=.29f)bed="陆架陡坡";
            else if(d>=.104f && tile.Bed==Seabed.Sand)bed="隐约海床";
        }
        if(InFrontier && !tile.Pond && freshwater.W<=.05f)
        {
            if(tile.Kind!=WaterKind.Beach)band+=$"  {tile.Depth(p.X-x,p.Y-y):F1} 格";
        }
        if (_waterDepth.Gyre is {} eye && eye.TouchesCell(x,y)) bed="漩涡";
        string text=band+"  ·  "+bed;
        if(tile.Kind==WaterKind.Beach && !tile.Pond && freshwater.W<=.05f && bed!="可涉水")text+="  ·  可涉水";
        if(!tile.Pond && freshwater.W<=.05f && tile.Kind is (WaterKind.Beach or WaterKind.Shallow))
        {
            string stage=MathF.Abs(_sea.TideRate)<.006f
                ? (_sea.Tide>0 ? "高潮" : "低潮") : (_sea.TideRate>0 ? "涨潮" : "退潮");
            text+="  ·  "+stage;
        }
        if(_world.SelectedUnits.Count==1 && _world.SelectedUnits[0] is {IsAircraft:false} u)
        {
            float s=_waterDepth.Speed(x,y,GameWorld.AccessOf(u));
            text+=s<=0?"    无法通行":$"    地形速度 {s:P0}";
            if (u.Ship.Class!=ShipClass.None)
            {
                text+=$"    {ClassName(u.Ship.Class)}舰船  重量 {u.Ship.Weight:0.##}";
                if (u.GyreStrength>0) text+="  ·  "+ShipStatus(u);
            }
        }
        float w=UiText.Measure(text,16).Width+24;
        float left=Math.Max(6,Math.Min(Input.MouseX+18,SidebarLeft-w-6));
        float top=Math.Max(8,Input.MouseY-43);
        Renderer.Fill(left,top,w,32,.035f,.09f,.105f,.92f);
        UiText.Draw(Renderer,text,left+12,top+5,16,(209,240,236));
    }

    private void DrawWashMarks(bool mud)
    {
        for(int i=_washMarks.Count-1;i>=0;i--)
        {
            var mark=_washMarks[i];
            if(mark.Mud!=mud)continue;
            float t=(_elapsed-mark.Time)/(mark.Mud?2.8f:1.35f);
            if(t>=1){_washMarks.RemoveAt(i);continue;}
            var p=GroundPointOf(mark.X,mark.Y);
            float cx=p.X,cy=p.Y+4f*Zoom;
            if(cx<-30 || cy<-30 || cx>Width+30 || cy>Height+30)continue;
            float r=Zoom*(14+t*11);
            for(int s=-1;s<=1;s+=2)
                Renderer.DrawLine(cx+s*r*.62f,cy,cx+s*r*.27f,cy+Zoom,Zoom*3.7f,.33f,.26f,.16f,(1-t)*.35f);
            if(mark.Mud)continue;
            for(int j=0;j<12;j++)
            {
                float angle=j*MathF.Tau/12+mark.X;
                var (sa,ca)=MathF.SinCos(angle);
                var (sb,cb)=MathF.SinCos(angle+.41f);
                Renderer.DrawLine(cx+ca*r,cy+sa*r*.45f,cx+cb*r,cy+sb*r*.45f,
                    Math.Max(.68f,Zoom*.84f),.69f,.87f,.84f,.34f*(1-t));
            }
        }
    }
}
#endif


