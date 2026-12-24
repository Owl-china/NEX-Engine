#if NEX_BETA
using System;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private bool _worldMap,_overview,_tabHeld;
    private EarthMap? _earth;
    private Texture? _earthAtlas;
    private static readonly (string Name,double Lon,double Lat)[] WorldSites=[
        ("总览",0,0), ("基地",117,34), ("撒哈拉",12,24), ("青藏",88,32),
        ("雨林",-62,-6), ("湿地",-57,-17), ("冰原",-44,72)
    ];
    private static readonly (string Name,byte R,byte G,byte B)[] EarthLegend=[
        ("海洋",52,119,155),("草地",125,160,94),("荒漠",218,175,109),("高地",156,127,95),
        ("雪地",158,182,174),("冰原",214,235,244),("雨林",37,123,72),("湿地",58,155,145)
    ];

    private (float X,float Y,float W,float H) EarthFrame()
    {
        float w=Math.Min(Width-68,2*(Height-150));
        return ((Width-w)*.5f,(Height-w*.5f)*.5f+2,w,w*.5f);
    }

    private bool UpdateEarthOverview()
    {
        bool tab=Input.IsKeyDown(0x09);
        bool toggle=tab && !_tabHeld;
        _tabHeld=tab;
        if (toggle) _overview=!_overview;
        if (!_overview) return false;
        var (x,y,w,h)=EarthFrame();
        float u=(Input.MouseX-x)/w,v=(Input.MouseY-y)/h;
        if (Input.LeftPressed && u>=0 && u<1 && v>=0 && v<1)
        {
            var cell=EarthMap.Locate(360*u-180,90-180*v);
            FocusPosition(cell.X,cell.Y);
            _overview=false;
        }
        if (_shotPath!=null && ++_frames>=_shotFrame)
        {
            CaptureFrame(_shotPath);
            Window.Close();
        }
        return true;
    }

    private void DrawEarthOverview()
    {
        Window.CursorVisible=true;
        Window.Clear(.032f,.068f,.092f);
        var (x,y,w,h)=EarthFrame();
        float font=Math.Clamp(w/85,14,20);
        float mid=y*.5f;
        Renderer.Fill(x,mid-15,4,30,.31f,.81f,.72f,1);
        UiText.Draw(Renderer,"世界地图",x+16,mid-18,30,(236,242,227));
        if(w>850) UiText.Draw(Renderer,$"{EarthMap.Size} × {EarthMap.Size}    /    {EarthMap.Width*EarthMap.Size:N0} 格",x+174,mid-9,font,(144,184,185));
        const string hint="点击地图前往当地      Tab 切换总览      Esc 返回菜单";
        UiText.Draw(Renderer,hint,x+w-UiText.Measure(hint,font).Width,mid-font*.55f,font,(199,220,212));
        Renderer.Fill(x-2,y-2,w+4,h+4,.23f,.42f,.47f,1);
        Renderer.Draw(_earthAtlas!,x,y,w,h);
        for (int i=1;i<12;i++)
            Renderer.Fill(x+w*i/12,y,1,h,.71f,.87f,.94f,i==6?.18f:.09f);
        for (int i=1;i<6;i++)
            Renderer.Fill(x,y+h*i/6,w,1,.71f,.87f,.94f,i==3?.23f:.09f);
        // 准星指向当前战场视野中心，独立于鼠标位置。
        float sx=x+w*(EarthMap.Center+(_cameraX+SidebarLeft*.60f-_viewOriginX)/(30*Zoom)+.5f)/(2*EarthMap.Size);
        float sy=y+h*((_cameraY+Height*.52f-_viewOriginY)/(15*Zoom)-EarthMap.Center+.5f)/(2*EarthMap.Size);
        Renderer.Fill(sx-5,sy-5,11,11,.03f,.10f,.14f,1);
        Renderer.Fill(sx-3,sy-3,7,7,1,.83f,.32f,1);
        if (Input.MouseX>=x && Input.MouseX<x+w && Input.MouseY>=y && Input.MouseY<y+h)
        {
            Renderer.Fill(Input.MouseX,y,1,h,.98f,.92f,.65f,.54f);
            Renderer.Fill(x,Input.MouseY,w,1,.98f,.92f,.65f,.54f);
            int lon=(int)Math.Round(360*(Input.MouseX-x)/w-180);
            int lat=(int)Math.Round(90-180*(Input.MouseY-y)/h);
            float a=Math.Min(x+w-165,Input.MouseX+12),b=Math.Min(y+h-36,Input.MouseY+14);
            Renderer.Fill(a,b,160,32,.03f,.08f,.1f,.9f);
            UiText.Draw(Renderer,$"{Math.Abs(lon)}° {(lon<0?"W":"E")}",a+12,b+6,17,(246,230,163));
            UiText.Draw(Renderer,$"{Math.Abs(lat)}° {(lat<0?"S":"N")}",a+92,b+6,17,(246,230,163));
        }
        float bottom=(Height+y+h)/2;
        for (int i=0;i<EarthLegend.Length;i++)
        {
            var (label,r,g,b)=EarthLegend[i];
            float left=x+(i+.5f)*w/EarthLegend.Length-font*1.65f;
            Renderer.Fill(left,bottom-6,13,13,r/255f,g/255f,b/255f,1);
            UiText.Draw(Renderer,label,left+22,bottom-font*.55f,font,(206,225,222));
        }
    }
}
#endif
