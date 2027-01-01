#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using Nex.Engine.Formats;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;

namespace Nex.App;

internal sealed partial class TemperateView
{
    private readonly record struct Curtain(float X,float Y,float Pitch,float Drop,float Span,bool Cold);
    private readonly List<Curtain> curtains=new();

    // W-A and W-B have an upper pool, a four-level drop and a lower pool.
    // Measure both ends so the dry end-caps don't produce a second stream.
    private void RegisterCurtain(Tile t,TmpFile tmp,bool forward)
    {
        int stride=forward?tmp.Width:1,slot=t.Sub;
        if((forward?slot/tmp.Width:slot%tmp.Width)!=1 || slot+2*stride>=tmp.Images.Count)return;
        var cap=tmp.Images[slot-stride];
        var lip=tmp.Images[slot];
        var foot=tmp.Images[slot+2*stride];
        if(cap.IsEmpty || lip.IsEmpty || foot.IsEmpty || lip.Height<=foot.Height)return;
        var colors=_palette.RgbaTable;
        bool cold=_atlas?.Frozen==true;
        int Wet(TmpImage im)
        {
            int area=0;
            foreach(byte code in im.TileData)
            {
                int p=4*code;
                if(code!=0 && colors[p+2]-colors[p]>=(cold?40:11) && colors[p+1]>38)area++;
            }
            return area;
        }
        int wet=Math.Min(Wet(cap),Wet(foot));
        if(wet<112)return;
        float drop=15*(lip.Height-foot.Height);
        float x=t.X+(forward?15:45),y=t.Y+22.5f-15*t.Level;
        float slope=forward?.5f:-.5f;
        float span=wet>510?15.35f:Clamp01(wet/520f)*8.2f;
        if(wet<=510)
        {
            // An outer bank only feeds the edge facing into the river.
            float inward=(forward?(slot%tmp.Width==0?-1:1):(slot/tmp.Width==0?1:-1))*8;
            x+=inward;y+=inward*slope;
        }
        float travel=forward?-22:22;
        curtains.Add(new(x,y,slope,drop,span,cold));
        // Keep the existing water clock and batched moving spray, anchored to the lip.
        for(float u=-span+1;u<span;u+=2)
        {
            float phase=(unchecked(((int)(x+u)*73856093)^(int)y*19349663)&1023)/1024f;
            falls.Add((x+u-travel*.5f,y+u*slope-7,drop+14,phase,travel));
        }
    }
    private static float Clamp01(float v)=>Math.Clamp(v,0,1);

    private void PaintCurtains(byte[]? output,int left,int top,int factor,byte[]? faces)
    {
        static float Smooth(float a,float b,float v)
        {
            float t=Clamp01((v-a)/(b-a));
            return t*t*(3-2*t);
        }
        static byte Byte(float a)=>(byte)Math.Clamp((int)(a+.5f),0,255);
        foreach(var sheet in curtains)
        {
            var (cx,cy,pitch,drop,span,cold)=sheet;
            int l=Math.Max(0,(int)Floor(cx-left)-43),r=Math.Min(W,(int)Ceiling(cx-left)+43);
            int t=Math.Max(0,(int)Floor(cy-top)-42),b=Math.Min(H,(int)Ceiling(cy+drop-top)+45);
            if(l>=r || t>=b)continue;
            for(int j=t*factor;j<b*factor;j++)
            for(int i=l*factor;i<r*factor;i++)
            {
                int p=(j*W*factor+i)*4;
                if(output!=null && output[p+3]==0)continue;
                float x=left+(i+.5f)/factor,y=top+(j+.5f)/factor;
                float v=y-cy-(x-cx)*pitch;
                float progress=Clamp01((v+13)/(drop+26));
                float drift=(.5f-.71f*Sqrt(progress)-.29f*progress)*44*pitch;
                float u=x-cx-drift;
                float wave=Noise3((x-drift)*.094f,y*.038f,213);
                float foam=Noise3(x*.31f,y*.33f,280)+.45f*Noise3(x*.82f,y*.75f,621);
                float drag=Noise3(x*.11f,y*.033f,914);
                float flow=x-drift+drag*.98f+progress*progress*(.24f*foam+2.7f*pitch);
                float stria=Noise3(flow*.64f,y*.036f,247)+.44f*Noise3(flow*1.5f,y*.145f,835);
                float glint=Noise3(x*1.76f,y*.85f,410);
                float width=span+progress*(progress*6-4)+drag*2.7f+foam*1.13f+wave*1.6f;
                float run=Smooth(-27,-11,v+foam*3+drag*3)*Smooth(drop+23,drop+7,v+foam*5+wave*4);
                float cover=run*Smooth(width+3.5f,width-2.5f,Abs(u)+stria);
                float pool=(v-drop-13)/10.5f,side=u/(span+4.5f);
                float splash=Smooth(2.2f,.24f,side*side+pool*pool-.78f*foam-.24f*glint);
                if(faces!=null && (cover>=.5f || splash>=.5f))faces[j*W+i]=0;
                if(output==null || cover+splash<.001f)continue;
                cover*=.38f+.62f*Smooth(-.65f,.24f,stria*.47f+wave*.71f+drag*.35f+.28f);
                float jets=Smooth(-.56f,.77f,.88f*stria+.56f*drag+.19f*glint);
                float crest=Smooth(8,-1,Abs(v+10)+1.5f*foam);
                float cloud=Smooth(.56f,1,progress)*(.55f+.3f*foam+.15f*glint);
                var baseColor=cold?new Vector3(66,122,160):new(43,82,93);
                var light=cold?new Vector3(207,235,251):new(161,202,211);
                var water=Vector3.Lerp(baseColor,light,Clamp01(.06f+.92f*jets+.26f*cloud+.29f*crest));
                water*=.98f+.069f*glint+.096f*foam;
                var ground=new Vector3(output[p],output[p+1],output[p+2]);
                var body=Vector3.Lerp(ground,water,cover*(.7f+.24f*jets));
                var mist=new Vector3(166,204,211)*(1+.21f*foam+.17f*glint);
                var c=Vector3.Lerp(body,mist,Clamp01(.81f*splash+.58f*cloud*cover));
                output[p]=Byte(c.X);output[p+1]=Byte(c.Y);output[p+2]=Byte(c.Z);
            }
        }
    }
}
#endif
