#if NEX_BETA
using System;
using System.Numerics;
using static Nex.App.TemperateHd.Chunk;
using static System.MathF;

namespace Nex.App;

internal sealed partial class VolcanicTerrain
{
    // Native-pixel distances to non-ash, low rock, lava and ash respectively.
    // The same two sweeps serve both sides of the rim. Only a low rock can
    // cool the lava. Tall foreground silhouettes receive light from behind.
    const int LipReach=16;
    void MeasureShore(float[] depth,int stride,int f,Vector4[] field,int reach)
    {
        int n=stride/f;
        // All distances are bounded and finite, so the hardware vector
        // minimum is sufficient throughout both sweeps.
        Vector4 across=new(1),along=new(2),diagonal=new(Sqrt(5));
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            float z=depth[(y*f+f/2)*stride+x*f+f/2];
            var d=new Vector4(z==rise?reach:0,z>0 && z<rise*.45f?0:reach,
                z<=0?0:reach,z==rise?0:reach);
            int k=y*n+x;
            if(x>0)d=Vector4.MinNative(d,field[k-1]+across);
            if(y>0)
            {
                d=Vector4.MinNative(d,field[k-n]+along);
                if(x>0)d=Vector4.MinNative(d,field[k-n-1]+diagonal);
                if(x<n-1)d=Vector4.MinNative(d,field[k-n+1]+diagonal);
            }
            field[k]=d;
        }
        for(int y=n-1;y>=0;y--)
        for(int x=n-1;x>=0;x--)
        {
            int k=y*n+x;
            var d=field[k];
            if(x<n-1)d=Vector4.MinNative(d,field[k+1]+across);
            if(y<n-1)
            {
                d=Vector4.MinNative(d,field[k+n]+along);
                if(x>0)d=Vector4.MinNative(d,field[k+n-1]+diagonal);
                if(x<n-1)d=Vector4.MinNative(d,field[k+n+1]+diagonal);
            }
            field[k]=d;
        }
    }

    static Vector4 ShoreAt(Vector4[] field,int n,int i,int j,float inv)
    {
        if(inv==1)return field[j*n+i];
        float u=i*inv-.5f,v=j*inv-.5f;
        int k=(int)v*n+(int)u;
        float x=u-(int)u,y=v-(int)v;
        return Vector4.Lerp(Vector4.Lerp(field[k],field[k+1],x),
                            Vector4.Lerp(field[k+n],field[k+n+1],x),y);
    }

    // Weathered basalt under a thinning blanket of ash. Anchor the fracture
    // planes to the ground, including along the back rim of the plateau.
    Vector3 WeatheredLip(Vector3 ashColor,float x,float y,float lip,float d)
    {
        // Tall crags can overhang the mapped coastline. Fade the dust into
        // their visible edges even where the underlying land is flat.
        if(d>=Fx.AshWidth && lip>=LipReach)return ashColor;
        float edge=Ease(1-lip/LipReach)*Ease(Fx.AshWidth/16f),bed=Ease(1-d/Fx.AshWidth);
        float drift=Noise3(x*.057f,y*.093f,442);
        float grit=Noise3(x*.54f,y*.88f,461);
        float body=Fracture((x+2.7f*drift+.6f*grit+.14f*y)/12,
                             (y*2+.7f*grit+drift)/10,591,out float joint,out float tone);
        float bare=Sat((1.36f*bed+.79f*edge+.31f*drift+.19f*grit-.13f)*Max(edge,Ease((Fx.AshWidth-d)*.16f)));
        float split=Sat(1-10*joint);
        float relief=.43f+.55f*body+.15f*tone+.16f*grit+.12f*drift;
        if(quality.FieldDetail)
        {
            float chips=Fracture(x*.29f+.15f*grit,y*.61f,1161,out float seam,out float salt);
            relief+=.28f*(chips-.48f)-.13f*Sat(1-seam*16)+.12f*(salt-.5f);
        }
        var stone=new Vector3(81,68,68)*Max(.24f,relief)-new Vector3(15,13,12)*split;
        var dust=ashColor*(1-.28f*edge-.24f*bare*split);
        return Vector3.Lerp(dust,stone,Sat((bare+.29f*drift-.08f)*.86f)*bare);
    }

    float PoolClearance(float x,float y)
    {
        float clear=1;
        foreach(var a in alcoves)
        {
            if(a.HalfWidth==0)continue;
            float dx=Abs(x-a.X),dy=Abs(y-a.Bank-17);
            if(dx>2*a.HalfWidth+16 || dy>2*a.HalfWidth+16)continue;
            float r=Sqrt(dx*dx+4*dy*dy);
            clear=Min(clear,Ease((r-a.HalfWidth-4)/(a.HalfWidth+12)));
        }
        return clear;
    }

    // Use the same cooling pattern on both sides of the waterline. When the
    // cliff face projects above its foot we sample back at the ground point.
    static float Clinker(float x,float y)
    {
        float bay=Noise3(x*.030f,y*.054f,805);
        float seam=Noise3((x+y*.28f)*.097f,y*.16f,383);
        return Ease(.55f+.86f*bay+.46f*seam);
    }

    // Leave transparent channels for the original moving lava. Alpha stays
    // below 255 so a cascade can still distinguish real cliff geometry.
    void CoolingShelf(byte[] rgba,int p,float x,float y,float distance,float light)
    {
        float width=Fx.CrustWidth;
        if(distance>=width)
        {
            rgba[p]=255;rgba[p+1]=85;rgba[p+2]=9;rgba[p+3]=0;
            return;
        }
        float cool=Clinker(x,y);
        float chip=Noise3(x*.31f,y*.5f,981);
        float grit=quality.FieldDetail?Noise3(x*1.28f,y*1.71f,535):0;
        float slab=Fracture((x+1.62f*cool+chip+.32f*grit+y*.32f)*.118f,
            (y*2+.71f*chip+.24f*grit)*.161f,121,out float joint,out float tone);
        var skin=Ra2Game.BasaltSkin;
        int k=4*(((int)Floor(x*2+y*.5f+chip)&255)+256*((int)Floor(y*4+cool*3)&2047));
        float seam=skin[k+1]/255f,ash=skin[k+2]/255f;
        float r=distance/width;
        float end=.026f+.67f*cool+.41f*(tone-.5f)+.126f*chip+.068f*grit;
        float broken=Ease((joint-.025f-.17f*seam)*8);
        float shelf=Ease((end-r)*4+.5f)*(.35f+.65f*broken)*Ease(cool*2.1f+.25f*chip);
        float open=Ease((1-r)*3)*PoolClearance(x,y);
        float lip=Ease((.22f-Abs(end-r))*4.55f);
        float wick=Sat(lip*.85f+(1-broken)*.94f+.35f*seam);
        float shade=.52f+.47f*slab+.23f*ash+.21f*chip+.19f*grit;
        var cinder=new Vector3(55,45,49)*shade+new Vector3(47,10,0)*Sat(.68f-cool*.44f+r*.51f);
        cinder+=new Vector3(122,29,2)*(wick*light);
        float film=Sat((1-r)*.86f+lip*.32f+wick*.34f)*.57f*light;
        float rock=.96f*shelf,glow=film*(1-rock),alpha=rock+glow;
        var c=Vector3.Lerp(cinder,new Vector3(255,79+58*wick,8),glow/Max(.001f,alpha));
        rgba[p]=Pack(c.X);rgba[p+1]=Pack(c.Y);rgba[p+2]=Pack(c.Z);rgba[p+3]=Pack(249*alpha*open);
    }

    Vector3 TemperWall(Vector3 stone,float x,float y,float h,float ashGap,float flat,float heat,float broad,float chip,float joint)
    {
        // Dust settles on shallow caps near the height of the ash plateau.
        if(flat>0 && Fx.AshWidth>0 && ashGap<LipReach && Abs(h-rise)<10)
        {
            float cover=flat*Ease(1-ashGap/LipReach)*Ease(1-Abs(h-rise)*.1f)*Sat(.37f+.29f*broad+.17f*chip);
            stone=Vector3.Lerp(stone,ash.Sample(x,y+h)*.91f,cover);
        }
        float bounce=Sat(1-h/(rise*.86f));
        float facing=1-.64f*flat;
        stone+=new Vector3(104,30,6)*(bounce*bounce*facing*heat);
        if(h>=16)return stone;

        // A cool apron shadows the very bottom of a column. Hot gaps and
        // recessed joints carry light farther up its face.
        float wet=Ease(1-h/(10+3*broad+1.6f*chip));
        float crack=Sat(1-joint*9);
        float cool=Fx.CrustWidth>0?Clinker(x,y+h)*PoolClearance(x,y+h):0;
        float shield=cool*Ease(1-h/(7+4*cool));
        float vein=Ease(1-h/Max(1,2.9f+1.7f*chip+2*broad+4.8f*crack));
        stone*=1-shield*.46f;
        stone+=heat*(1-.92f*shield)*facing*(new Vector3(111,32,2)*wet+
            new Vector3(138,84,7)*(vein*(.71f+.44f*crack)));
        return stone;
    }
}
#endif
