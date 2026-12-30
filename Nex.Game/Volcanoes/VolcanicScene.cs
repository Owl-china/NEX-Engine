#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed partial class TemperateView
{
    readonly VolcanicTerrain? volcanicGround;
    internal TemperateView(Palette palette,VolcanicTerrain terrain)
    {
        tracks=new();
        _palette=palette;
        volcanicGround=terrain;
        int half=terrain.HalfSpan,mid=terrain.Origin;
        // Only presence is needed: the field supplies continuous surfaces in Bake.
        for(int j=(mid-half/2)/H;j<=(mid+half/2)/H;j++)
        for(int i=-(half+W-1)/W;i<=(half-1)/W;i++)
            _tiles[(i,j)]=[];
    }
}

public sealed partial class Ra2Game
{
    private VolcanicTerrain? _volcanic;
    private Texture? _coldLava;
    private void FocusVolcanic()
    {
        if(_volcanic==null)return;
        if(Ember is {} layout)
        {
            PositionEmber(layout.Looks[FrontierVolcano.SummitView]);
            return;
        }
        float viewport=TerrainPreview?Width:SidebarLeft;
        var (x,y,span)=_mapOrdinal switch
        {
            2=>(160,103,626),
            3=>(465,-103,888),
            4=>(0,0,2860),
            5=>(-25,-47,1250),
            6=>(-93,-88,632),
            7=>(0,-38,2750),
            8=>(181,17,936),
            9=>(112,-13,851),
            _=>(-28,-28,1216)
        };
        float minZoom=MinimumViewZoom();
        _zoom=Math.Clamp(MathF.Max(viewport/span,Height/(span*.64f)),minZoom,MathF.Max(minZoom,4f));
        _cameraX=_viewOriginX+x*Zoom-viewport*.5f;
        _cameraY=_viewOriginY+(_volcanic.Origin+15+y)*Zoom-Height*.5f;
        ClampCamera();
    }

    private void DeployVolcanicDrill()
    {
        if(_volcanic==null || TerrainPreview)return;
        foreach(var (type,x,y) in _volcanic.Rules.DrillOrders())
        {
            if(!_world.IsPassable(x,y) || _world.HasUnitAt(x,y))continue;
            var speed=InfantryRules.Get(type)?.Speed ?? UnitRules.Get(type)?.Speed;
            if(speed is >0 && CanRenderMapUnit(type))
                _world.Spawn(type,PlayerOwner,x+.5f,y+.5f,speed.Value);
        }
    }

    private Texture PrepareLavaGround(Palette palette,VolcanicTerrain terrain)
    {
        _waterCells=[];
        _shoreline=null;
        _mapMask=null;
        _weatherOverlay.WaterLevels=null;
        _weatherOverlay.Banks=null;
        _terrainScale=1;
        _baseOffsetX=_baseOffsetY=0;
        _temperateView=new TemperateView(palette,terrain);
        terrain.PrepareSeaEruptions(VPath(""));
        if(_sound is {IsAudible:true})terrain.PrepareSeaAudio(VolcanicClip,_sound.RegisterClips);
        return terrain.CreateLavaTexture();
    }

    // Draw once beneath the opaque rock. A wrapped thermal texture supplies a
    // moving base even on machines where the optional lava PS cannot compile.
    private void DrawLavaGround(VolcanicTerrain terrain,float x,float y)
        => terrain.DrawSea(Renderer,_terrain,x,y,Zoom,_elapsed,ref _coldLava,Width,Height);
}

internal sealed partial class VolcanicTerrain
{
    private readonly List<Vector3> vents=new();

    // The update and any additional renders of the same instant share one clock.
    internal void AdvanceSea(float seconds)
    {
        float now=seconds*Rules.Flow*.01f;
        if(Activity.Time!=now)Activity.Advance(now);
        if(Eruptions!=null && Eruptions.Time!=Activity.FlowTime)Eruptions.Advance(Activity.FlowTime);
    }

    internal void DrawSea(SpriteRenderer renderer,Texture material,float x,float y,float zoom,float seconds, ref Texture? fallback,int width=4096,int height=2160)
    {
        // At overview zoom the camera can see past the playable diamond.
        // Extend only the open sea. Coast masks stay in the original frame.
        int stretch=Layout==null?1:2, span=HalfSpan*stretch;
        Vector4 rect=new(x-span*zoom,y+(Origin-span/2)*zoom,2*span*zoom,span*zoom);
        flowingLava=material;
        AdvanceSea(seconds);
        float time=Activity.FlowTime;
        Vector4 dynamics=Fx.Enabled?new(Activity.Surge,Activity.Heat,Activity.SleepCrust,Fx.Roll):default;
        var cooling=geology.Enabled?new Vector4(geology.Crust,geology.FreezeSeconds,0,0):default;
        if(stretch>1)cooling.W=stretch;
        if(!renderer.DrawLavaSea(material,rect,time,(int)quality.Level,zoom*stretch,Rules.Drift,dynamics,cooling))
        {
            fallback??=Texture.FromTiledPixels(BaseWidth,BaseHeight,BaseLava(LavaPixels()));
            int offset=HalfSpan-span;
            renderer.DrawRegion(fallback,offset-time*Rules.Drift.X,offset-time*Rules.Drift.Y,2*span,2*span,rect.X,rect.Y,rect.Z,rect.W);
        }
        if(geology.Enabled && geology.Rafts>0)
            DrawOceanRafts(renderer,new(x,y+Origin*zoom),zoom,width,height,time);
        if(Fx.Enabled)DrawBoils(new(renderer,new(x,y+Origin*zoom),zoom,width,height));
    }

    internal void DrawVents(SpriteRenderer renderer,float x,float y,float zoom,int width,int height,float seconds)
    {
        var g=new GroundView(renderer,new(x,y+Origin*zoom),zoom,width,height);
        AdvanceSea(seconds);
        DrawSeaEruptions(g);
        caldera?.Draw(renderer,x,y+(Origin-rise)*zoom,zoom,width,height,Activity.FlowTime,Fx.Ash*.04f);
        if(Fx.Enabled)DrawSurface(g);
        DrawMouthLight(renderer,x,y,zoom,width,height,Activity.FlowTime);
        if(Fx.Enabled)DrawAtmosphere(g);
    }

    void DrawMouthLight(SpriteRenderer renderer,float x,float y,float zoom,int width,int height,float t)
    {
        if(Rules.Glow==0 || (vents.Count==0 && alcoves.Count==0))return;
        float power=Luminosity*(1+.65f*Activity.Surge-.61f*Activity.Cold);
        int count=quality.ParticleCount(Rules.Sparks);
        renderer.BeginAdditive();
        CascadeGlow(renderer,x,y,zoom,t,power,count);
        foreach(var site in vents)
        {
            float px=x+site.X*zoom,py=y+(Origin+site.Y)*zoom,r=site.Z*zoom;
            if(px < -2*r || px>width+2*r || py< -r || py>height+3*r)continue;
            float phase=site.X*.34f-site.Y*.21f;
            float pulse=.81f+.14f*MathF.Sin(t*3.4f+phase)+.05f*MathF.Sin(t*8.1f-phase);
            renderer.FillGlow(px,py,r*.85f,r*.52f,1,.29f,.02f,power*pulse*.26f);
            renderer.FillGlow(px+.1f*r*MathF.Sin(t+phase),py,r*.31f,r*.16f,1,.86f,.18f,power*pulse*.41f);
            for(int i=0;i<count;i++)
            {
                float seed=phase+i*11.372f;
                float age=.63f*t+seed;
                age-=MathF.Floor(age);
                float light=power*age*(1-age)*MathF.Max(.1f,.58f+.39f*MathF.Sin(2.8f*t+seed));
                float u=px+r*(.22f*MathF.Sin(seed*1.73f)+age*(.14f+.21f*MathF.Sin(seed+age*5)));
                float v=py-r*age*(.58f+.35f*MathF.Cos(seed));
                renderer.FillGlow(u,v,2.4f*zoom,2.9f*zoom,1,.27f,.025f,light);
                renderer.FillGlow(u,v,.83f*zoom,1.24f*zoom,1,.76f,.16f,MathF.Min(1,light*4));
            }
        }
        renderer.EndAdditive();
    }
}
#endif
