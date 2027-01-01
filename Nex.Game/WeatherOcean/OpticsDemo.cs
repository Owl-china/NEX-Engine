#if NEX_BETA
using System;

using System.Numerics;
using System.Collections.Generic;
using Nex.Core;
using static System.MathF;
namespace Nex.App;
public readonly record struct MarineShadow(float Scale,float Opacity,float Offset,float Softness)
{
    internal static readonly MarineShadow Contact=new(1,.36f,0,0);
    // The same projected sun axis is used for the existing contact mask
    // in a match and for the laboratory's separate bed projection.
    internal (float U,float V) SunOffset(float low,float east) =>
        (Offset*(.29f+east*(.08f+.2f*low)),Offset*(1+.32f*low));

    internal static MarineShadow OnShelf(float depth,float clarity,float gain=1)
    {
        // Blend into the original wet or dry footprint as the skirt beaches.
        float t=Math.Clamp(clarity,0,1)*OceanRegion.Ease(depth*1.7f);
        if(t<=0)return Contact;
        var bed=At((depth-.72f)*.055f);
        float travel=.11f+.37f*OceanRegion.Ease((depth-1.75f)*.24f);
        return new(float.Lerp(Contact.Scale,bed.Scale,t),
            float.Lerp(Contact.Opacity,bed.Opacity*gain,t),travel*bed.Offset*t,bed.Softness*t);
    }

    // Visual depth, independent of the navigation cost and of the camera zoom.
    public static MarineShadow At(float level)
    {
        float z=Math.Clamp(level,0,1);
        float d=1-MathF.Exp(-3.15f*z);
        return new(1-.79f*d,.63f*MathF.Exp(-3.3f*z)*(1-OceanRegion.Ease((z-.38f)/.37f)),
            1.19f+2.12f*d,.21f+.72f*d);
    }
}

public sealed partial class Ra2Game
{
    private bool _optical=true,_optHeld,_moveHeld,_shelfHeld;
    private int _shelfCamera;
    private readonly Dictionary<int,Unit> _surveyShips=new();
    private float _optFlag;
    private void PrepareOceanLight(OceanMesh.LabFloor lab)
    {
        lab.Optics=_optical;
        lab.Lighting=new(UseSun?_sunDirect:1,_sunLow,_sunDawn*2-1,_sea.WindActivity);
        lab.Ships.Clear();
        if(!_optical)return;
        foreach(var (ship,track) in _fleet)
        {
            if(ship.IsDead || ship.IsLoaded || !track.Present || track.Surface<.1f || IsHiddenFromPlayer(ship))continue;
            AddHull(track.Position+new Vector2(.5f),track.Heading,track.Shape,track.Speed,track.Surface);
        }
        // 气垫运输艇的轨迹已按格心记录。水中与舰船共用海床投影，陆地不参与。
        foreach(var (craft,track) in _hoverTracks)
        {
            if(!craft.IsNaval || craft.DisguiseBlend>=.999f ||
                _waterDepth.DepthAt(track.Position.X,track.Position.Y)<=0)continue;
            AddHull(track.Position,craft.BodyAngle,track.Shape,track.Speed,1-craft.DisguiseBlend);
        }

        // 未启用排水的 SHP 仍登记海床投影。已接入舰船波场的只在上面登记一次。
        foreach(var ship in _activeVehicles)
        {
            if(_fleet.ContainsKey(ship) || SpriteWaterShadow(ship) is not { Z: >0 } water || !VisibleSwimmer(ship))continue;
            var (x,y)=ship.RenderPosition(_battleClock.Fraction);
            var center=new Vector2(x,y)+new Vector2(ship.RenderFootOffset(_battleClock.Fraction));
            AddHull(center,ship.BodyAngle,HullProfile.FromDimensions(water.X,water.Y,ship.Weight),0,1-ship.DisguiseBlend);
        }

        void AddHull(Vector2 center,float heading,HullProfile shape,float speed,float surface)
        {
            var (sn,cs)=SinCos(heading);
            lab.Ships.Add((new(center.X-center.Y,center.X+center.Y-2*WeatherLabMap.Center,cs,sn),
                new(shape.Length,shape.Beam,speed,surface)));
        }
    }
    // Use the same world point for VXL and sprite hulls. ScreenToTile
    // expects the diamond origin; the sprite anchor is half a tile to its right.
    private MarineShadow CoastalContact((float X,float Y) anchor)
    {
        float clarity=OceanOptics.Config.Clarity;
        if(!_oceanMesh.HasMarineLight || _waterDepth==null || clarity<=0 || !_optical)
            return MarineShadow.Contact;
        var (x,y)=ScreenToTile(anchor.X-TileWidth*Zoom*.5f,anchor.Y);
        float d=_waterDepth.DepthAt(x,y);
        if(d<=0 || _waterDepth.Ice?.Blocked((int)x,(int)y)==true)return MarineShadow.Contact;
        float share=_oceanMesh.MarineShare((int)x,(int)y);
        return MarineShadow.OnShelf(d,share*clarity,OceanOptics.Config.HullContact);
    }

    private const int ShadeX=26,ShadeY=14,ShadePoints=(ShadeX+1)*(ShadeY+1);
    private readonly float[] _shadeXY=new float[2*ShadePoints];
    private readonly uint[] _shadeColor=new uint[ShadePoints];
    private readonly int[] _shadeIndices=new int[6*ShadeX*ShadeY];
    private void DrawSubmergedShadows(OceanMesh.LabFloor lab)
    {
        if(!lab.Optics)return;
        // Draw once for each visible hull across all terrain boundaries, before the ice and surface effects.
        foreach(var (hull,dims) in lab.Ships)
        {
            float x=WeatherLabMap.Center+.5f*(hull.X+hull.Y),y=WeatherLabMap.Center+.5f*(hull.Y-hull.X);
            if(x<0||y<0||x>=WeatherLabMap.WorldSize||y>=WeatherLabMap.WorldSize)continue;
            var screen=TileToScreen(x,y);
            float unit=30*Zoom;
            if(screen.X < -10*unit || screen.X>SidebarLeft+10*unit || screen.Y < -10*unit || screen.Y>Height+10*unit)continue;
            float water=_waterDepth.DepthAt(x,y);
            var shade=MarineShadow.At(lab.Sounding((int)x,(int)y,x-(int)x,y-(int)y,water));
            DrawBedProjection(new(x,y),new(screen.X+unit,screen.Y),hull,dims,shade,lab.Lighting,water,false);
        }
    }

    // One fixed water-plane footprint for all duck poses, depths and LODs.
    // Only light, water coverage and the dying animal's fade affect its opacity.
    private static readonly MarineShadow MallardShadow=new(1f,.46f,.41f,.52f);
    private void DrawMallardShadow(Vector2 pos,Vector2 anchor,Vector2 facing,float opacity)
    {
        Vector4 hull=new(pos.X-pos.Y,pos.X+pos.Y-2*WeatherLabMap.Center,facing.X,facing.Y);
        Vector4 light=new(UseSun?_sunDirect:1,_sunLow,_sunDawn*2-1,_sea.WindActivity);
        // Clamp the cast before applying the animal fade and shoreline coverage.
        var shade=MallardShadow with { Opacity=Limit(MallardShadow.Opacity*_wildlifeShadowStrength) };
        DrawBedProjection(pos,anchor,hull,new(.126f,.072f,0,opacity),shade,light,
            _waterDepth.DepthAt(pos.X,pos.Y),true);
    }

    private void DrawBedProjection(Vector2 pos,Vector2 anchor,Vector4 hull,Vector4 dims,
        MarineShadow shade,Vector4 light,float water,bool mallard)
    {
        float x=pos.X,y=pos.Y,unit=30*Zoom;
        float alpha=shade.Opacity*dims.W*Limit(light.X)*Ease(water*1.7f);
        if(alpha<.004f)return;
        var (duLight,dvLight)=shade.SunOffset(light.Y,light.Z);
        float centerX=anchor.X+unit*duLight,centerY=anchor.Y+.5f*unit*dvLight;
        float shiftX=mallard?.5f*(dvLight+duLight):.65f*shade.Offset;
        float shiftY=mallard?.5f*(dvLight-duLight):.35f*shade.Offset;
        int nx=mallard?12:ShadeX,ny=mallard?8:ShadeY;
        int k=0;
        for(int j=0;j<=ny;j++)for(int i=0;i<=nx;i++){
            int v=i+j*(nx+1);
            float f=(2f*i/nx-1)*1.28f,s=(2f*j/ny-1)*2.08f;
            float beam=mallard?Sqrt(Max(0,1-f*f)):1-.76f*Pow(Limit((Abs(f)-.1f)*1.09f),2);
            float reach=shade.Softness;
            float density=(1-Ease((Abs(s)-beam+reach)/(2*reach)))*
                (1-Ease((Abs(f)-.91f+.34f*reach)/(.11f+.56f*reach)));
            float along=f*dims.X*shade.Scale,across=s*dims.Y*shade.Scale;
            float dx=along*hull.Z-across*hull.W,dy=along*hull.W+across*hull.Z;
            float du=dx-dy,dv=dx+dy;
            float ripple=Sin(6*(hull.X+du)+2*(hull.Y+dv)-_sea.Time*1.6f);
            _shadeXY[2*v]=centerX+unit*(du+(mallard?0:.022f*ripple));
            _shadeXY[2*v+1]=centerY+.5f*unit*(dv+(mallard?0:.066f*ripple));
            float tx=x+dx+shiftX,ty=y+dy+shiftY;
            float cover=Ease(_waterDepth.DepthAt(tx,ty)*1.25f);
            _shadeColor[v]=0x180b02u|((uint)(255*alpha*density*cover*(.93f+.07f*ripple))<<24);
            if(i==0||j==0)continue;
            _shadeIndices[k++]=v-nx-2;_shadeIndices[k++]=v-nx-1;_shadeIndices[k++]=v;
            _shadeIndices[k++]=v-nx-2;_shadeIndices[k++]=v;_shadeIndices[k++]=v-1;
        }
        Renderer.DrawColoredMesh(_shadeXY,_shadeColor,_shadeIndices,k);
    }
    private void PrepareDemoShip(WeatherOceanSite site)
    {
        if(_surveyShips.Count==0)_labHidden=true;
        if(_surveyShips.TryGetValue(site.Stage,out var previous)&&!previous.IsDead)return;
        var from=site.At(-21,-3);
        var ship=_world.Spawn("dest",PlayerOwner,from.X-.5f,from.Y-.5f,2.45f);
        ship.SetBodyAngle(Atan2(-.84f,1.16f));
        _surveyShips[site.Stage]=ship;
        MoveDemo(site);
    }
    private void MoveDemo(WeatherOceanSite site)
    {
        if(!_surveyShips.TryGetValue(site.Stage,out var ship)||ship.IsDead)return;
        int side=ship.X-ship.Y<site.U?1:-1;
        var to=site.At(side*23,side*3);
        _world.OrderMove(ship,to.X-.5f,to.Y-.5f);
    }
    private void OpticalKeys()
    {
        bool toggle=Bindings.Pressed(Input,"NexOptics"),move=Bindings.Pressed(Input,"NexVoyage");
        if(toggle&&!_optHeld){_optical=!_optical;_optFlag=_elapsed+1.5f;}
        if(move&&!_moveHeld && _oceanIndex>=0)MoveDemo(_oceanMesh.Laboratory!.Active[_oceanIndex]);
        bool shelf=Bindings.Pressed(Input,"NexShelf");
        if(shelf&&!_shelfHeld && _oceanIndex>=0)CycleShelf();
        _shelfHeld=shelf;
        _optHeld=toggle;_moveHeld=move;
    }
    private void CycleShelf()
    {
        SetSection((_shelfCamera+1)%5);
    }
    private void SetSection(int frame)
    {
        _shelfCamera=frame;
        var site=_oceanMesh.Laboratory!.Active[_oceanIndex];
        var center=site.At(frame switch{1=>-16,2=>0,3=>10,4=>22,_=>0},0);
        float start=_labHidden?0:MathF.Min(SidebarLeft*.47f,LabPanelLeft+LabPanelWidth);
        float span=frame switch{1=>697f,2=>788f,3=>1012f,4=>1392f,_=>1600f};
        _zoom=Math.Clamp(MathF.Min((SidebarLeft-start)/span,Height/(span*.573f)),.55f,2.5f);
        FocusPosition((int)center.X,(int)center.Y,(SidebarLeft+start)*.5f);
        _optFlag=_elapsed+1.5f;
    }
    private void DrawOpticsFlag()
    {
        if(_oceanMesh.Laboratory==null||_shotPath!=null)return;
        if(_compareUntil>_elapsed && _oceanMesh.Laboratory is { } lab)
        {
            string mode=lab.ViewStage switch {
                0=>"原水面",
                _ when _inlandView>=0 && _oceanMesh.Fresh!=null => lab.ViewStage==1?"河湖    基础水流":"河湖    水流与水底细节",
                1=>lab.Style.Reflection>0 ? "一阶段    波浪与反光" : "一阶段    波浪",
                _ when lab.Style.Caustics+lab.Style.Refraction+lab.Style.Shafts+lab.Style.Motes==0 => "一、二阶段    当前设置关闭水下增强",
                _=>"一、二阶段    波浪、反光与水下光影"
            };
            string msg=$"{mode}    {Bindings.Label("NexOceanCompare")} 切换对照";
            float w=UiText.Measure(msg,16).Width+32;
            Renderer.Fill((SidebarLeft-w)*.5f,Height-76,w,38,.03f,.1f,.15f,.88f);
            UiText.Draw(Renderer,msg,(SidebarLeft-w)*.5f+16,Height-69,16,(201,238,236));
            return;
        }
        if(_pendingWaterView>=0 || _tourUntil>_elapsed){
            int i=(_tourIndex+SeaTour.Length-1)%SeaTour.Length;
            string msg=_pendingWaterView>=0 ? $"正在准备   {InlandTour[_pendingWaterView].Name}" : _inlandView>=0
                ? $"{_inlandView+1}/{InlandTour.Length}   {InlandTour[_inlandView].Name}    {Bindings.Label("NexInland")} 下一景    {Bindings.Label("NexOceanCompare")} 对照"
                : $"{i+1}/{SeaTour.Length}   {TourNames[i]}    {Bindings.Label("NexTour")} 下一景    {Bindings.Label("NexLab")} 面板"+
                (_oceanMesh.Laboratory!.Style.Stage>0 && Bindings["NexOceanCompare"]!=0 ? $"    {Bindings.Label("NexOceanCompare")} 对照" : "")+
                (i<3?$"    {Bindings.Label("NexVoyage")} 舰船折返":"");
            float w=UiText.Measure(msg,16).Width+32;
            Renderer.Fill((SidebarLeft-w)*.5f,Height-76,w,38,.03f,.1f,.15f,.88f);
            UiText.Draw(Renderer,msg,(SidebarLeft-w)*.5f+16,Height-69,16,(201,238,236));
            return;
        }
        if(_optFlag<_elapsed)return;
        if(_rimView>=0)
        {
            float left=SidebarLeft*.5f-246;
            Renderer.Fill(left,Height-76,492,38,.03f,.1f,.15f,.88f);
            UiText.Draw(Renderer,$"外缘陆架  ·  深海朝{OuterShelf.Names[_rimView]}     {Bindings.Label("NexRim")} 下一处    {Bindings.Label("NexNext")} 地形展示",left+16,Height-69,16,(201,238,236));
            return;
        }
        if(_oceanIndex<0)return;
        string label=_oceanMesh.Laboratory!.Active[_oceanIndex].Name;
        float x=SidebarLeft*.5f-332;
        Renderer.Fill(x,Height-76,664,38,.03f,.1f,.15f,.88f);
        UiText.Draw(Renderer,$"{_oceanIndex+1:00}   "+label+"  ·  "+(!_optical?"海床观察":_shelfCamera switch{1=>_oceanMesh.Laboratory!.Exhibit.Thermal?"中海火山区":"浅海",2=>"中海",3=>"陆架边缘",4=>"深海",_=>"全景"})+$"    {Bindings.Label("NexShelf")} 镜头    {Bindings.Label("NexOptics")} 水层    {Bindings.Label("NexVoyage")} 航行    {Bindings.Label("NexPrev")} / {Bindings.Label("NexNext")} 换景    {Bindings.Label("NexRim")} 外缘",x+14,Height-69,16,(201,238,236));
    }
}
#endif
