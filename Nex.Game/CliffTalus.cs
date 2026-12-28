#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Numerics;
using static System.MathF;
namespace Nex.App;
internal sealed partial class CliffSurface
{
    readonly record struct Fragment(float X,float Y,float R,float Aspect,float Lean,float Stamp,CliffTag Tag,bool Plant);
    static uint Hash(int x,int y)
    {
        uint h=unchecked((uint)(x*73856093 ^ y*19349663 ^ 217731));
        h=(h^(h>>16))*0x7feb352du;h=(h^(h>>15))*0x846ca68bu;
        return h^(h>>16);
    }
    // In the same gutter as other cliff dressing. Grow a broken apron
    // around one fallen slab, with smaller pieces travelling farther.
    void Fragments(List<Fragment> parts,int k,int wx,int wy,CliffTag tag)
    {
        var p=sectionField![k];
        bool foot=p.Y<.29f && p.X is >0 and <1.3f &&
            sectionField[k+w].X<0 && sectionField[k-4*w].X>1;
        bool ice=tag==CliffTag.Ice,green=!ice && !art.Sand && !art.Snow;
        bool crown=green && (p.Y>.75f && p.X is >0 and <1.3f &&
            sectionField[k-w].X<0 || p.Z<.1f && p.X< -11);
        if(!foot && !crown)return;
        uint seed=Hash(wx+style*93,wy-644);
        float Rand(){seed=unchecked(seed*1664525u+1013904223u);return (seed>>8)*(1f/16777216f);}
        float x=wx+.5f,y=wy+.5f;
        float block=N(.042f*x,.026f*y,492),macro=N(.022f*x,.034f*y,2404);
        if(crown)
        {
            float roots=Sat(.59f+.42f*N(.011f*x,.008f*y,868)-.42f*block-.37f*N(.071f*x,.089f*y,479));
            if(Rand()<.12f*roots*art.Debris)
                parts.Add(new(x,y-(p.X>0?3:0),1.4f+Rand()*2.9f,.61f,Rand()-.5f,Rand(),tag,true));
            return;
        }
        float ravine=Sat(.48f+.54f*block+.48f*macro);
        if(Rand()>(.019f+.074f*ravine)*art.Debris)return;
        if(tags[k+6*w]==0 || tags[k+11*w]==0)return;
        float size=Rand();
        bool fallen=size>.69f-.23f*ravine;
        float radius=fallen?6.8f+5.6f*Rand():2.47f+3*Rand();
        float cx=x+(Rand()-.5f)*4,cy=y+2.9f+Rand()*4;
        float lean=Rand()-.5f,tone=Rand();
        float span=ice?.97f:art.Sand?.71f:.84f;
        parts.Add(new(cx,cy,radius,span*(.81f+.49f*Rand()),lean,tone,tag,false));
        int pieces=fallen?28:12;
        float angle=(Rand()-.5f)*.87f;
        for(int n=0;n<pieces;n++)
        {
            float t=Rand();
            float d=4.9f+12.6f*t;
            float off=(Rand()-.5f)*(15+13*t)+angle*d;
            float r=(n<4 && fallen ? 3.7f+Rand()*3.6f:.51f+Rand()*2.47f)*(1-.60f*t);
            parts.Add(new(cx+off,cy+d-3.7f+2.1f*Rand(),r,span*(.62f+.65f*Rand()),
                .5f*lean+Rand()*.67f-.335f,.66f*tone+.34f*Rand(),tag,false));
        }
    }
    void Talus()
    {
        var parts=new List<Fragment>();
        bool green=!art.Snow && !art.Sand;
        for(int j=pad-29;j<h-pad+27;j++)
        for(int i=pad-29;i<w-pad+29;i++)
        {
            int k=j*w+i;
            if(nearest[k]<0)continue;
            var tag=tags[nearest[k]];
            if((tag&CliffTag.Material)==CliffTag.Wall || (tag&(CliffTag.Fissure|CliffTag.Cascade))!=0)continue;
            if(sectionField!=null && LandSection(tag) && SectionAmount(tag)>0)
            {
                Fragments(parts,k,left+i,top+j,tag);
                continue;
            }
            if(field[k].X<0 || field[k].X>1.6f)continue;
            bool topEdge=field[k-w].X<0 && field[k+4*w].X>2;
            bool baseEdge=field[k+w].X<0 && field[k-4*w].X>2;
            if(!topEdge && !baseEdge)continue;
            int sign=topEdge?-1:1;
            if(tags[k+sign*w*5]!=CliffTag.Soil || field[k+sign*7*w].X>-.84f)continue;
            bool terrace=terraces!=null && LandRock(tag);
            if(terrace)
            {
                // Check across the ledge before deciding where deposits settle.
                // The near edge of a rear-facing cap can be the higher one.
                int step=sign*w;
                int dz=src.ZBuffer[k+7*step]-src.ZBuffer[k-18*step]-25*sign;
                if(Abs(dz)>4)topEdge=dz>0;
                if((tag&CliffTag.Ramp)!=0 && !topEdge && sign<0)continue;
            }
            int wx=left+i,wy=top+j;
            uint seed=Hash(wx+style*93,wy-644);
            float Rand(){seed=unchecked(seed*1664525u+1013904223u);return (seed>>8)*(1f/16777216f);}
            float scatter=.79f+.40f*N(wx*.037f,wy*.051f,724);
            float chance=topEdge?green?.104f:.032f:style=='D'?.077f:.061f;
            if(terrace)chance=topEdge?.15f:.09f;
            if(Rand()>chance*scatter*art.Debris)continue;
            bool plant=green && topEdge && Rand()<(terrace?.89f:.74f);
            bool frozen=(tag&CliffTag.Material)==CliffTag.Ice;
            float cx=wx+Rand(),cy=wy+sign*(topEdge?.9f:1.7f+2.6f*Rand());
            float scale=topEdge?.59f:frozen?.91f:1;
            if(terrace)scale=topEdge?(plant?.60f:.36f):.94f;
            float radius=(2.15f+5.8f*Rand())*scale;
            float cut=style switch{'B'=>.48f,'C'=>1.13f,'D'=>.64f,_=>.83f};
            parts.Add(new(cx,cy,radius,cut*(.69f+.49f*Rand()),Rand()-.5f,Rand(),tag,plant));
            if(plant)continue;
            for(int l=0;l<(topEdge?7:19);l++)
            {
                float t=Rand(),forward=sign;
                float x=cx+(Rand()-.5f)*(12+18*t)*scale,y=cy+forward*(t*12+Rand()*3-2)*scale;
                float r=(.41f+Rand()*(l<5?3.5f:1.73f)*(1-.45f*t))*scale;
                parts.Add(new(x,y,r,cut*(.65f+.56f*Rand()),Rand()-.5f,Rand(),tag,false));
            }
        }
        parts.Sort(static(a,b)=>a.Y==b.Y?(a.X==b.X?a.Stamp.CompareTo(b.Stamp):a.X.CompareTo(b.X)):a.Y.CompareTo(b.Y));
        foreach(var piece in parts)
        {
            var (cx,cy,r,aspect,lean,tint,tag,plant)=piece;
            bool frozen=(tag&CliffTag.Material)==CliffTag.Ice;
            var chart=sectionField!=null && LandSection(tag) && SectionAmount(tag)>0 ?
                Survey(frozen?2:art.Sand?0:art.Snow?1:3):null;
            if(plant && terraces!=null){Tuft(piece);continue;}
            float skew=style=='D'?.73f+lean*.61f:style=='C'?.13f*lean:.42f*lean;
            int ox=(left+pad)*f,oy=(top+pad)*f;
            int x0=Math.Max(0,(int)Floor((cx-2*r)*f)-ox-1),x1=Math.Min(width,(int)Ceiling((cx+2.45f*r)*f)-ox+1);
            int y0=Math.Max(0,(int)Floor((cy-2.35f*r)*f)-oy-1),y1=Math.Min(height,(int)Ceiling((cy+1.34f*r)*f)-oy+1);
            if(x1<=x0||y1<=y0)continue;
            if(plant){Tuft(piece);continue;}
            var tex=frozen?iceTex:rockTex;
            for(int j=y0;j<y1;j++)
            for(int i=x0;i<x1;i++)
            {
                int k=(j/f+pad)*w+i/f+pad,p=4*(j*width+i);
                if(tags[k]==0 || target[p+3]==0 || (tags[k]&CliffTag.Material)==CliffTag.Wall)continue;
                if(chart!=null && tags[k]!=CliffTag.Soil && tags[k]!=tag)continue;
                float x=(i+ox+.5f)/f,y=(j+oy+.5f)/f;
                float u=(x-cx)/r,v=(y-cy)/r;
                var old=Read(target,p);
                float ao=Sat(1.15f-(u-.12f)*(u-.12f)-v*v*7.4f);
                float shadow=Sat(1.2f-(u-.68f)*(u-.68f)-6.5f*(v-.14f)*(v-.14f));
                var c=old*(1-cast*(.39f*ao+.25f*shadow)*Min(1,r))+new Vector3(1,3,5)*ao;
                float grit=N(x*1.32f,y*1.46f,682),chip=N(x*.47f,y*.61f,340);
                float a=u+skew*(v+.46f*aspect)+.067f*chip;
                float b=(v+.43f*aspect)/(.72f*aspect)+lean*.56f*u+.083f*grit;
                float edge=Max(Max(Abs(a)+.19f*Abs(b),Abs(b)+.17f*Abs(a)),.78f*Abs(a)+.69f*Abs(b));
                float alpha=Sat((.97f-edge+.056f*chip+.034f*grit)*f*r+.5f);
                if(alpha>0)
                {
                    var photo=tex.N!=0 ? tex.At(x*.008f+tint,y*.009f+lean) : new Vector4(120,118,113,.35f*grit);
                    var stone=RockTint(photo,frozen,art.Sand?1:0,art.Snow?1:0);
                    float plane=S(.03f,.16f,-b+lean*a-.24f-tint*.25f+.17f*chip);
                    float right=S(.03f,.14f,a+.29f*b+.27f-tint*.7f+.11f*grit);
                    float mild=.85f+.20f*tint+.13f*grit+.07f*chip;
                    float light=mild+.24f*plane-.15f*a-.10f*b-.34f*right*(1-plane)-.22f*S(.62f,1,edge);
                    var body=stone*light+new Vector3(3,6,9);
                    if(chart!=null && frozen)
                    {
                        var flake=PolarIce.Surface(.38f+.57f*plane,Sat(.40f*light+.13f*plane-.11f*right),
                            Sat(.65f+.26f*light),.19f,3*chip,tint-.5f,chip,grit);
                        body=Mix(body,flake,.88f);
                    }
                    if(chart!=null && r>=2.9f)
                    {
                        var chartUV=new Vector2(tint*491+2.12f*(x-cx)+lean*2.67f*(y-cy),
                            lean*197+1.81f*(y-cy)-lean*3.23f*(x-cx));
                        var form=chart.Sample(chartUV,out var dye);
                        var chipColor=frozen ?
                            IceSection(dye,form,x,y,.17f,plane*.74f,0,.18f,0,chip,.42f*grit,grit,-a)
                            :SurveyFace(art.Sand?0:art.Snow?1:3,dye,form,0,0,-a,.43f*chip,chip,grit,.16f,.1f,0);
                        body=Mix(body,chipColor*(.49f+.49f*light),.73f);
                    }
                    if(terraces!=null && LandRock(tag))
                    {
                        float lit=terraces[k].X;
                        body=Mix(body*(.934f+.07f*lit),old*(.94f+.21f*plane),.12f+.17f*Sat(2-r));
                    }
                    if(art.Snow && !(chart!=null && frozen))body=Mix(body,new Vector3(188,206,227)*(1+.06f*grit),plane*.91f);
                    c=Mix(c,body,alpha);
                }
                Put(p,c);
            }
        }
    }
    void Tuft(Fragment tuft)
    {
        int ox=(left+pad)*f,oy=(top+pad)*f;
        uint seed=Hash((int)Floor(tuft.X),(int)Floor(tuft.Y));
        float Rand(){seed=unchecked(seed*1664525u+1013904223u);return (seed>>8)*(1f/16777216f);}
        void Leaf(int x,int y,Vector3 color,float alpha,bool shadow=false)
        {
            x-=ox;y-=oy;
            if((uint)x>=width || (uint)y>=height)return;
            int k=(y/f+pad)*w+x/f+pad,o=(y*width+x)*4;
            if(target[o+3]==0 || tags[k]==0 || (tags[k]&CliffTag.Material)==CliffTag.Wall)return;
            var old=Read(target,o);
            Put(o,Mix(old,shadow?old*.5f:color,alpha));
        }
        float size=tuft.R+2;
        var topColor=Mix(new Vector3(87,112,44),new Vector3(153,143,63),tuft.Stamp*.65f);
        for(int i=0;i<16;i++)
        {
            bool trail=i<4 && tuft.Stamp>.4f;
            float height=size*(.4f+Rand()*.72f),bend=Rand()*1.82f-.91f;
            float start=Rand()*size-size/2;
            int steps=(int)(height*f*1.4f)+1;
            var leaf=topColor*(.72f+.52f*Rand());
            for(int j=0;j<=steps;j++)
            {
                float t=j/(float)steps;
                int x=(int)Floor((tuft.X+start+bend*t*height*(.57f+.43f*t))*f);
                int y=(int)Floor((tuft.Y+height*t*(trail?1.63f:-1+.38f*Abs(bend)))*f);
                var tint=leaf*(.37f+.71f*t);
                Leaf(x+f,y+f,default,cast*.39f,true);Leaf(x,y,tint,.87f);
                if(f>1 && t<.89f)Leaf(x+1,y,tint,.72f);
                if(trail && j%4==0)Leaf(x-1,y,tint*.91f,.83f);
            }
        }
    }
}
#endif
