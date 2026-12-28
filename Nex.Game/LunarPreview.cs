#if NEX_BETA
using System;
using Nex.Engine;
using Nex.Engine.Rendering;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private Texture? _lunarLow, _lunarHigh;
    private LunarDetail? _lunarDetail;
    private int _lunarLight, _lunarDragX, _lunarDragY;
    private bool _lunarLightHeld;

    // X、Y 是相对样地中心的原生投影像素；第三项是目标视野宽度。
    private static readonly (int X,int Y,int Span)[] LunarViews =
    [
        (0,0,1904), (-350,-115,1050), (330,41,1140), (1040,-515,1260),
        (-1160,420,1430), (975,461,1540), (0,0,3780),(0,0,900),(820,-306,1090),(767,322,990),(-707,-650,1030),
        (1160,-212,1024),(1020,-551,1040),(0,112,1030),(-66,570,1100),(513,-118,985)
    ];

    private void FocusLunar(int number)
    {
        _lunarFollow=number==8;
        if(_lunarFollow) { _zoom=MathF.Max(MinimumViewZoom(),2.6f); return; }
        var v=LunarViews[(uint)(number-1)<LunarViews.Length ? number-1 : 0];
        float minimum=MinimumViewZoom();
        _zoom=Math.Clamp(MathF.Min(Width/(float)v.Span,Height/(v.Span*.54f)),minimum,MathF.Max(2,minimum));
        _cameraX=_viewOriginX+v.X*Zoom-Width*.5f;
        _cameraY=_viewOriginY+(_mapSize*15+v.Y)*Zoom-Height*.5f;
        ClampCamera();
    }

    private void UpdateLunar(float delta)
    {
        for(int i=0;i<9;i++)
            if(Input.IsKeyDown(Key.Digit1+i)) FocusLunar(i+1);
        bool light=Input.IsKeyDown('L');
        if(light && !_lunarLightHeld){
            _cycle=_dynamicSun=_dark=false;_lunarLight=(_lunarLight+1)%3;
            Inform("固定光位    /    T 恢复动态日照");
        }
        _lunarLightHeld=light;
        if(Input.RightDown || Input.IsKeyDown(Key.Up) || Input.IsKeyDown(Key.Down) ||
            Input.IsKeyDown(Key.Left) || Input.IsKeyDown(Key.Right)) _lunarFollow=false;
        if(Input.RightDown && !Input.RightPressed)
        {
            _cameraX+=_lunarDragX-Input.MouseX;
            _cameraY+=_lunarDragY-Input.MouseY;
        }
        _lunarDragX=Input.MouseX;
        _lunarDragY=Input.MouseY;
        UpdateDrive(delta);
        if(_testTank is {} tank)
        {
            var p=Driver(tank);
            var target=Plain(p);
            _lunarDetail?.Follow(target.X,target.Y*.5f-Alt(p)*15);
        }
    }

    private void BakeLunar(LunarSoil soil,IsoTileSurface surface)
    {
        ReleaseLunar();
        _expSoil=soil;
        Texture Upload() => Texture.FromGround(surface.Width,surface.Height,surface.Pixels);
        _originalLunarGround=Upload();
        soil.Bake(surface,preset=>
        {
            if(preset==1) _lunarLow=Upload();
            else _lunarHigh=Upload();
        });
        _lunarDetail=soil.Detail;
        _lunarGround=soil.Surface;
        _lunarGround.Bind(_world,_mapCells!);
        _world.GroundSpeedFactor=_lunarGround.Speed;
        // 抓帧允许指定低角度和高角度光，交互入口使用默认斜照。
        _lunarLight=Environment.GetEnvironmentVariable("NEX_LUNAR_LIGHT") switch
            { "low"=>1, "high"=>2, _=>0 };
    }

    private Texture LunarTexture()
    {
        if(Input.IsKeyDown(Key.Space)) return _originalLunarGround!;
        return _lunarLight switch { 1=>_lunarLow!, 2=>_lunarHigh!, _=>_terrain };
    }

    private void ReleaseLunar()
    {
        _lunarDetail?.Access.Invalidate();
        ReleaseExpedition();
        _lunarDetail?.Dispose();
        _lunarDetail=null;
        _lunarGround=null;
        _originalLunarGround?.Dispose();
        _lunarLow?.Dispose();
        _lunarHigh?.Dispose();
        _originalLunarGround=_lunarLow=_lunarHigh=null;
    }
}
#endif
