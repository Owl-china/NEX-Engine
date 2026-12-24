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
        if(unit.IsNaval || unit.IsHovering || unit.IsAircraft || unit.IsDead || _world.Sea==null) return 0;
        var (x,y)=unit.RenderPosition(_battleClock.Fraction);
        int i=(int)MathF.Floor(x),j=(int)MathF.Floor(y);
        if(!_world.IsBeach(i,j))return 0;
        float u=x-i,v=y-j;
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
        float left,ref float top,float width,ref float height,float feetY,float bodyPixels)
    {
        float wet=Immersion(unit);
        if(wet>.01f)
        {
            float anchor=(feetY-top)/Zoom;
            // SHP 的靴底和投影可能占到下方七八行像素，先没过这段再逐渐升至腰部。
            float sink=Math.Clamp(bodyPixels*.54f,6f,17f)*wet*(1.84f-.84f*wet);
            float above=Math.Clamp(anchor-sink,1f,sh);
            float below=Math.Min(sh-above,Math.Min(sink,3.5f));
            float waterline=FootWaterline(unit,feetY,wet);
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
        Renderer.DrawLitUnit(tex,sx,sy,sw,sh,left,top,width,height,LightAtUnit(unit));
    }

    private readonly record struct Trace(float X,float Y,float Time,bool Tracks,bool Mud);
    private readonly List<Trace> _washMarks=new();
    private readonly Dictionary<int,(float X,float Y,float Time)> _lastContact=new();
    private void DrawWadingContact(Unit unit,float x,float y)
    {
        if(x<0 || x>Width || y<0 || y>Height)return;
        float wet=Immersion(unit);
        bool vehicle=unit.IsVehicle;
        var (px,py)=unit.RenderPosition(_battleClock.Fraction);
        if(wet<.02f)
        {
            if(vehicle && _lastContact.TryGetValue(unit.Id,out var past) && _elapsed-past.Time<.65f &&
                _world.TerrainAt((int)px,(int)py)==TerrainType.Clear &&
                MathF.Abs(px-past.X)+MathF.Abs(py-past.Y)>.29f)
            {
                if(_washMarks.Count<480)_washMarks.Add(new(px,py,_elapsed,true,true));
                _lastContact[unit.Id]=(px,py,past.Time);
            }
            return;
        }
        if(unit.State==UnitState.Moving && (!_lastContact.TryGetValue(unit.Id,out var mark)
            || _elapsed-mark.Time>.115f && MathF.Abs(px-mark.X)+MathF.Abs(py-mark.Y)>.11f))
        {
            _lastContact[unit.Id]=(px,py,_elapsed);
            if(_washMarks.Count<480)_washMarks.Add(new(px,py,_elapsed,vehicle,false));
        }
        if(!vehicle)
        {
            DrawLegWash(unit,x,FootWaterline(unit,y,wet),wet);
            return;
        }
        float radius=Zoom*16;
        // VXL 的锚点在格子前角，SHP 的锚点在脚底。贴水边缘分别对齐履带前缘与裁切线。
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
    private void DrawLegWash(Unit unit,float x,float y,float wet)
    {
        bool moving=unit.State==UnitState.Moving;
        float phase=_sea.Time*(moving?12:3)+unit.Id*2.4f;
        float radius=(moving?8.2f:6.3f)*Zoom;
        float strength=Math.Min(1,wet*2.3f);
        for(int j=0;j<18;j++)
        {
            float t=j*MathF.Tau/18;
            var (sa,ca)=MathF.SinCos(t);
            var (sb,cb)=MathF.SinCos(t+.34f);
            float pulse=MathF.Sin(phase+3*t);
            if(sa<-.15f && MathF.Abs(ca)<.76f)continue;
            float r=radius*(1+.1f*pulse+.065f*MathF.Sin(7*t-phase*.82f));
            float ax=x+ca*r,ay=y+sa*r*.33f, bx=x+cb*r,by=y+sb*r*.33f;
            Renderer.DrawLine(ax,ay,bx,by,Zoom*1.3f,.12f,.26f,.28f,.41f*strength);
            if(pulse>(moving?-.45f:.08f))
                Renderer.DrawLine(ax,ay-Zoom*.6f,bx,by-Zoom*.6f,Math.Max(.8f,Zoom*.72f),
                    .76f,.88f,.86f,(moving?.76f:.45f)*strength);
            if(moving && MathF.Abs(ca)>.7f && pulse>.48f)
                Renderer.DrawLine(ax,ay,ax+ca*Zoom*1.8f,ay-pulse*Zoom*2.7f,
                    Zoom*.82f,.87f,.94f,.92f,.66f*strength);
        }
        for(int i=-3;i<3;i++)
        {
            float a=y+Zoom*(.34f*MathF.Sin(phase+i)-.18f);
            Renderer.DrawLine(x+i*1.45f*Zoom,a,x+(i+1)*1.45f*Zoom,y,Zoom*1.12f,
                .39f,.60f,.6f,(.58f+.16f*MathF.Cos(phase+2*i))*strength);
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

    private void DrawDepthHint()
    {
        var p=SurfacePointAt(Input.MouseX,Input.MouseY);
        int x=(int)MathF.Floor(p.X),y=(int)MathF.Floor(p.Y);
        if(_waterDepth.KindAt(x,y)==WaterKind.None || !_weatherLab&&!_world.Fog.IsExplored(x,y))return;
        var tile=_waterDepth[x,y];
        string band=tile.Kind switch {
            WaterKind.Beach=>"滩头", WaterKind.Shallow=>"浅海", WaterKind.Coastal=>"近海",
            WaterKind.Deep=>"深海", _=>"大洋"
        };
        string bed=tile.Bed switch {
            Seabed.Mud=>"泥质", Seabed.Gravel=>"砾石", Seabed.Rock=>"岩石",
            Seabed.Reef=>"暗礁", Seabed.Coral=>"珊瑚礁", Seabed.Grass=>"海草床",
            Seabed.Sandbar=>"沙洲", Seabed.Estuary=>"浑浊水域", Seabed.Sinkhole=>"深海坑洞",
            Seabed.Trench=>"海沟", Seabed.SeaCave=>"海洞",
            _=>tile.Kind==WaterKind.Beach?"沙质":"沙底"
        };
        if(_oceanMesh.Laboratory is {} floor && tile.Kind!=WaterKind.Beach){
            float d=floor.Sounding(x,y,p.X-x,p.Y-y,tile.Depth(p.X-x,p.Y-y));
            band=d switch {<.104f=>"近海",<.29f=>"中海",<.78f=>"海悬崖",_=>"深海"};
            if(floor.Inland(x,y)){band="内陆湖";if(tile.Bed==Seabed.Sand)bed="湖底沙砾";}
            else if(d>=.78f)bed="深渊";
            else if(d>=.29f)bed="陆架陡坡";
            else if(d>=.104f && tile.Bed==Seabed.Sand)bed="隐约海床";
        }
        string text=band+"  ·  "+bed;
        if(tile.Kind is WaterKind.Beach or WaterKind.Shallow)
        {
            string stage=MathF.Abs(_sea.TideRate)<.006f
                ? (_sea.Tide>0 ? "高潮" : "低潮") : (_sea.TideRate>0 ? "涨潮" : "退潮");
            text+="  ·  "+stage;
        }
        if(_world.SelectedUnits.Count==1 && _world.SelectedUnits[0] is {IsAircraft:false} u)
        {
            float s=_waterDepth.Speed(x,y,GameWorld.AccessOf(u));
            text+=s<=0?"    无法通行":$"    地形速度 {s:P0}";
        }
        float w=UiText.Measure(text,16).Width+24;
        float left=Math.Max(6,Math.Min(Input.MouseX+18,SidebarLeft-w-6));
        float top=Math.Max(8,Input.MouseY-43);
        Renderer.Fill(left,top,w,32,.035f,.09f,.105f,.92f);
        UiText.Draw(Renderer,text,left+12,top+5,16,(209,240,236));
    }

    private void DrawWashMarks()
    {
        for(int i=_washMarks.Count-1;i>=0;i--)
        {
            var mark=_washMarks[i];
            float t=(_elapsed-mark.Time)/(mark.Mud?2.8f:mark.Tracks?1.35f:.86f);
            if(t>=1){_washMarks.RemoveAt(i);continue;}
            var p=TileToScreen(mark.X,mark.Y);
            float cx=p.X+30*Zoom,cy=p.Y-GroundLift(mark.X,mark.Y)+(mark.Tracks?19f:-.7f)*Zoom;
            if(cx<-30 || cy<-30 || cx>Width+30 || cy>Height+30)continue;
            float r=Zoom*((mark.Tracks?14:2)+t*11);
            if(mark.Tracks)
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


