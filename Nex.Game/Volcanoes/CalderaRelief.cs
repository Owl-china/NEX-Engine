#if NEX_BETA
using System;
using System.Numerics;
using System.Threading.Tasks;
using Nex.Engine;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;
using V=System.Numerics.Vector2;
using P=System.Numerics.Vector3;

namespace Nex.App;

internal sealed partial class CalderaLandscape
{
    internal readonly record struct Relief(int W,int H,byte[] RockAtlas,byte[] MagmaAtlas,byte[] Water,ushort[] Heights);
    internal int Factor=>Math.Min(3,quality.TerrainFactor);
    static bool Liquid(Rock kind)=>kind>=Rock.Water;

    internal static P WeatherMarks(P color,float x,float y,float height,float mark,float broad,float dust,float chips)
    {
        if(mark<=0 || height>=62)return color;
        float wave=height+2.3f*broad+.95f*dust+.6f*chips;
        float stain=Sat(1-height/38)+.5f*Sat(1-Abs(wave-21)*.18f);
        float trace=Sat(1-Abs(wave-19)*.92f)+.61f*Sat(1-Abs(wave-32)*1.37f);
        float run=Sat((Noise3(x*.29f+y*.025f,.058f*y,914)+.28f*chips-.25f)*2.3f);
        run*=Ease(1-height/46);
        color*=1-Sat(mark*(.42f*stain+.35f*run+.49f*trace));
        return color+new P(54,21,8)*mark*(.38f*trace+.91f*run+.15f*stain);
    }

    // RGB and opacity occupy the top plane. The lower plane stores exposed
    // elevation, reflected light, surface breakup and a spare alpha channel.
    // They are always generated together, at the same sample locations.
    internal Relief Bake(float share)
    {
        int f=Factor,w=Width*f,h=Height*f;
        var hits=new Hit[w*h];
        Ground(hits,f);
        var mesh=new RockMesh(this,hits,f);
        mesh.Sculpt();
        var contact=mesh.Contact;
        var rock=new byte[w*h*8];
        var lava=VolcanicTerrain.ThermalPalette(Ra2Game.BasaltSkin,share);
        Parallel.For(0,h,new ParallelOptions{MaxDegreeOfParallelism=6},j=>
        {
            int limit=Height*Width*f*f;
            for(int i=0;i<w;i++)
            {
                int k=j*w+i,p=4*k,m=p+4*limit;
                var hit=hits[k];
                if(Liquid(hit.Kind))
                {
                    rock[p]=173;rock[p+1]=55;rock[p+2]=13;
                    // Keep the rendered stone transparent over magma. In the
                    // lower plane it is part of the same fixed-light silhouette.
                    if(fixedLight)rock[m]=rock[m+3]=255;
                    continue;
                }
                float foot=contact[(j/f)*Width+i/f]/255f;
                if(hit.Opacity==0 && foot<=0)continue;
                if(hit.Opacity==0)
                {
                    rock[p]=26;rock[p+1]=18;rock[p+2]=20;rock[p+3]=Byte(178*foot);
                    continue;
                }
                float x=Left+(i+.5f)/f,y=Top+(j+.5f)/f;
                float z=hit.Z;
                float grade=hit.Light/145f,tint=hit.Tone/255f;
                float near=0,shadow=0;
                if(i>=6*f && i<w-6*f && j>=6*f && j<h-6*f)
                {
                    int dy=w*f;
                    float a=hits[k-f].Z,b=hits[k+f].Z,c=hits[k-dy].Z,d=hits[k+dy].Z;
                    if(hit.Light==0)
                    {
                        float dx=Math.Clamp((b-a)*.5f,-4,4),dv=Math.Clamp((d-c)*.5f,-1,5);
                        var n=P.Normalize(new P(-dx,-.5f*dv,1+dv));
                        grade=.43f+.66f*Max(0,P.Dot(n,new P(-.64f,-.23f,.73f)))+.2f*n.Z-.14f*n.X;
                    }
                    near=.27f*Sat((Max(Max(a,b),Max(c,d))-z-1.3f)*.18f);
                    near+=.25f*Sat((Max(Max(hits[k-5*f].Z,hits[k+5*f].Z),
                        Max(hits[k-5*dy].Z,hits[k+5*dy].Z))-z-5)*.067f);
                    for(int r=5;r<74;r=r*2+1)
                    {
                        int sx=(int)(r*.72f*f),sy=r*f;
                        if(i<sx||j<sy)break;
                        float tower=hits[k-sx-sy*w].Z;
                        shadow=Max(shadow,Sat((tower-z-.84f*r)/(3+r*.14f)));
                    }
                }
                else if(grade<=0)grade=1;
                float dust=Noise3(.122f*x,.206f*y,seed+137);
                float grit=Noise3(1.48f*x,1.27f*y,seed+817);
                float chips=Noise3(x*.53f,.64f*y,seed+411);
                float broad=Noise3(.042f*x,.058f*y,seed+193);
                float joint=1,facet=.5f,plate=.55f;
                if(hit.Kind!=Rock.Ash)
                {
                    float spacing=hit.Kind==Rock.Column?27:13;
                    plate=Fracture((x+.73f*dust+.35f*chips+.21f*grit+.13f*y)/12,
                        (y+.47f*chips+.22f*grit)/spacing,seed+121,out joint,out facet);
                }
                float crack=Sat(1-joint*13);
                float grain=.887f+.154f*dust+.154f*chips+.138f*broad+.11f*plate-.148f*crack;
                float runnels=Noise3(.25f*x+.02f*y,.062f*y,seed+823);
                float seam=Sin(.198f*z+.41f*broad+.24f*dust+.09f*chips+.035f*x);
                if(hit.Kind is Rock.Column or Rock.Basalt or Rock.Rim)
                    grain*=1+.13f*runnels-.16f*Sat(1-Abs(seam)*4.1f)*(.58f+.32f*runnels+.25f*grit);
                grain+=grit*(quality.FieldDetail?.21f:.135f);
                float shade=Max(.17f,grade*(1-near)*(1-.51f*shadow));
                float height=z;
                if(Settings.Caldera && x< -170 && y<190 && ConeRadius(x,y+z)< -46)height=z-77;
                float basin=Sat(1-(Lake(x,y+z)+10)/80);
                if(height!=z)basin=1;
                float bounce=Sq(Sat(1-height/68))*basin;
                // The raised underside catches warm light from the channel.
                if(hit.Kind==Rock.Basalt && Settings.Arch && Abs(x-Bridge.X)<125 && Abs(y+z-Bridge.Y)<51)
                    bounce+=.42f*Sat((.73f-grade)*2.6f)*Sat((113-z)/37);
                if(hit.Kind==Rock.Basalt && Settings.Shelf && Abs(x)<99 && y+z is >99 and <158)
                    bounce+=.15f*Sat((.74f-grade)*2.1f)*Sat((86-z)/30)*Ease((y+z-99)/18);
                if(Settings.Cascades && y is > -75 and <152)
                {
                    float t=Sat((y+74)/218),projection=154+t*76;
                    bounce+=.68f*Sq(Sat(1-(Abs(x-projection)-8)/56));
                }
                float heat=Sat(.68f+.34f*broad+.23f*chips+.23f*grit);
                P color;
                switch(hit.Kind)
                {
                    case Rock.Glass:
                        float cut=Ease((grade-.73f)*2.1f);
                        float scar=Sat(1-Abs(.44f*chips+.14f*grit+seam)*9);
                        color=new P(10,11,16)+new P(29,35,47)*(shade*shade);
                        color+=new P(57,72,87)*cut+new P(14,6,3)*Sq(Sat(1-grade))*heat;
                        color*=1+.11f*chips+.09f*grit-.11f*crack+.15f*scar;
                        color+=new P(11,16,20)*Sat((facet-.43f)*4)*(.5f+.37f*chips);
                        bounce=.18f*bounce+.15f*cut+.11f*scar*Sat(1-grade);
                        break;
                    case Rock.Crystal:
                        color=P.Lerp(new P(131,85,21),new P(240,205,62),tint);
                        color*=shade*(.98f+.15f*dust+.13f*grit-.16f*crack);
                        color+=new P(42,43,34)*Ease((grade-1)*3);
                        break;
                    case Rock.Ash:
                        var soot=(fixedLight?new P(84,73,77):new P(74,63,62))+new P(11*broad+10*dust+10*chips+12*grit);
                        foreach(var site in YellowSites)
                        {
                            if(!Settings.Sulphur)break;
                            float q=Sat(1-(Sq(x-site.X)+4*Sq(y+z-site.Y))/4200+.19f*dust);
                            soot=P.Lerp(soot,new P(145,111,44)*grain,.59f*q);
                        }
                        color=soot*(.25f+.75f*shade);
                        if(Settings.Obsidian)foreach(var site in GlassSites)
                        {
                            float q=Sat(1-(Sq(x-site.X)+4*Sq(y+z-site.Y))/4550+.16f*dust);
                            color*=1-.51f*q;
                        }
                        bounce*=.34f;
                        float edge=Ease(1-(Lake(x,y+z)-25)/74);
                        bounce+=.18f*edge*edge*Sat(.62f+.35f*broad+.20f*chips);
                        break;
                    default:
                        bool column=hit.Kind==Rock.Column;
                        var dark=column?new P(53,47,55):fixedLight?new P(59,52,57):new P(64,50,49);
                        var light=column?new P(112,96,91):fixedLight?new P(114,99,102):new P(126,99,83);
                        color=P.Lerp(dark,light,hit.Light==0?.36f+.19f*broad+.17f*facet:tint)*shade*Max(.22f,grain);
                        if(hit.Kind==Rock.Rim)
                            color+=(fixedLight?new P(10,4,2):new P(24,8,2))*Sat(.4f+broad+.35f*chips);
                        if(column)color*=.95f+.09f*chips+.087f*grit+.09f*runnels;
                        if(hit.Kind==Rock.Talus)color*=.87f+.24f*facet;
                        if(Settings.Scars>0 && basin>0 && height<62)
                        {
                            // Old tidal levels, soot and rivulets of once-molten
                            // basalt interrupt the vertical column joints.
                            color=WeatherMarks(color,x,y,height,Settings.Scars*basin,broad,dust,chips);
                        }
                        break;
                }
                float burial=hit.Light==0?foot*Sat(1-z/62):0;
                color*=1-.66f*burial;
                color+=new P(61,13,2)*bounce*(.57f+.43f*heat)*glow;
                rock[p]=Byte(color.X);rock[p+1]=Byte(color.Y);rock[p+2]=Byte(color.Z);rock[p+3]=Math.Max(hit.Opacity,Byte(202*burial));
                bool shore=basin>.43f && hit.Kind!=Rock.Ash && height<62;
                rock[m]=shore?Byte(Max(0,height)*255/64):byte.MaxValue;
                rock[m+1]=Byte(255*bounce);rock[m+2]=Byte(255*heat);
                // Dry ash and mineral deposits belong to the illuminated
                // ground. Only the raised stone and its melt share the mask.
                bool stone=hit.Kind is Rock.Talus or Rock.Rim or Rock.Basalt or Rock.Column;
                rock[m+3]=(byte)(!fixedLight || stone && hit.Opacity>=172 ? 255 : 0);
            }
        });

        // Dilate the flow coverage under the opaque stone by one texel.
        // The full-resolution rim, never this coarse mask, cuts the shoreline.
        const int n=LavaSeaAtlas.Width;
        int start=LavaSeaAtlas.Coast*n*4;
        var water=new byte[Width*Height];
        var heights=new ushort[Width*Height];
        var inside=new bool[n*n];
        for(int j=0;j<h;j++)
        {
            int row=(int)((j+.5f)*(n-1)/h+.5f);
            for(int i=0;i<w;i++)
            {
                int k=j*w+i;
                var hit=hits[k];
                bool liquid=Liquid(hit.Kind);
                if (i%f==f/2 && j%f==f/2 && !liquid && hit.Kind!=Rock.Ash && hit.Opacity>=128 && hit.Z>0)
                    heights[(i/f)*Height+j/f]=(ushort)Math.Clamp(Round(hit.Z*32),1,ushort.MaxValue);
                if(!liquid && (hit.Opacity==0 || rock[4*(k+w*h)]>59))continue;
                int col=(int)((i+.5f)*(n-1)/w+.5f),u=row*n+col;
                inside[u]=true;
                int p=start+u*4;
                if(!liquid)
                {
                    lava[p]=Math.Max(lava[p],(byte)181);
                    continue;
                }
                if(i%f==f/2 && j%f==f/2)water[(j/f)*Width+i/f]=(byte)hit.Kind;
                if(hit.Kind==Rock.Sheet)lava[p+2]=Math.Max(lava[p+2],hit.Tone);
                else lava[p]=Math.Max(lava[p],hit.Tone);
            }
        }
        for(int j=0;j<n;j++)
        for(int i=0;i<n;i++)
        {
            int k=j*n+i,p=start+4*k;
            if(inside[k])
                for(int b=Math.Max(0,j-1);b<=Math.Min(n-1,j+1);b++)
                for(int a=Math.Max(0,i-1);a<=Math.Min(n-1,i+1);a++)
                    lava[start+4*(b*n+a)+1]=255;
            if(!Settings.Cascades)continue;
            float x=Left+i*Width/(n-1f),y=Top+j*Height/(n-1f);
            foreach(var impact in Impact)
            {
                float pool=Sat(1-(Sq(x-impact.X)+Sq(2*(y-impact.Y)))/2025);
                lava[p+3]=Math.Max(lava[p+3],Byte(pool*pool*255));
            }
        }
        return new(w,h,rock,lava,water,heights);
    }
}
#endif
