#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;
namespace Nex.App;

internal sealed partial class CliffSurface
{
    void Composite(byte[]? cover,byte[]? faces)
    {
        bool detail=art.Quality.FieldDetail;
        for(int j=pad;j<h-pad;j++)
        for(int i=pad;i<w-pad;i++)
        {
            int k=j*w+i;
            if(tags[k]==0 || nearest[k]<0 || field[k].X< -25)continue;
            int n=nearest[k];
            var tag=tags[n];var type=tag&CliffTag.Material;
            bool wall=type==CliffTag.Wall, frozen=type==CliffTag.Ice;
            bool bank=(tag&CliffTag.Bank)!=0,rift=(tag&CliffTag.Fissure)!=0;
            var tex=wall?wallTex:frozen?iceTex:rockTex;
            int wx=left+i,wy=top+j;
            // The extra-image height buffer already counts rows from the bottom.
            // Only the Z plane minus world Y is affine along the entire face.
            float rise=src.ZBuffer[n]-wy+14;
            if(wall)
            {
                if(remap!=null)rise-=15*(src.Pixels[4*n+2]&31);
                float jitter=src.ZBuffer[n+1]+src.ZBuffer[n-1]-2*src.ZBuffer[n];
                if(Abs(jitter)<=1)rise+=.25f*jitter;
            }
            float north=field[k+3*w].X-field[k-3*w].X;
            float rim=S(-3.5f,3.5f,north);
            float aspect=0;
            if(tags[n]!=0)
            {
                float sl=src.ZBuffer[n-2],sr=src.ZBuffer[n+2];
                aspect=wall?(Abs(sr-sl)<=6?(sr-sl)*.5f:0):
                    Abs(sr-sl)<=4?Math.Clamp((sr-sl)*.5f,-1,1):0;
            }
            float ecology=art.Sand?1:0, snow=art.Snow?1:0;
            if(lab?.IsEarth==true)
            {
                var zone=lab.Climate(wx+.5f,wy+.5f);
                ecology=zone.X;snow=zone.Y;
            }
            bool natural=!rift && (tag&CliffTag.Cascade)==0;
            float sandMix=natural && !frozen ? ecology*art.Sandstone : 0;
            float snowMix=natural && !frozen ? snow*art.SnowLedges : 0;
            float iceMix=natural && frozen ? art.Glacier : 0;
            float modeled=Max(iceMix,Max(sandMix,snowMix))*art.ModelStrength;
            float definition=modeled*art.Definition;
            int kind=iceMix>0?2:sandMix>snowMix?0:1;
            var projection=modeled>0?Survey(kind):null;
            float sectionWeight=0;
            int climate=kind;
            if(sectionField!=null && LandSection(tag))
            {
                float grass=frozen || temperate==null?0:Sat(1-ecology-snow)*art.Temperate;
                if(grass*art.ModelStrength>modeled)climate=3;
                sectionWeight=Survey(climate)==null?0:Max(modeled,grass*art.ModelStrength);
            }
            if(cover!=null && sectionWeight>0)
            {
                int at=(j-pad)*width+i-pad;
                cover[at]=Math.Max(cover[at],B(255*sectionWeight*S(-24,-3,field[k].X)));
            }
            float support=projection!=null && field[k].X is >-10 and <3 ? LedgeSupport(field,k,w) : 1;
            float weight=Min(1,.55f+Max(0,field[k].X)*.055f);
            float surface=field[k].Y;
            float fieldTint=(surface-(frozen?156:art.Snow?155:art.Sand?124:116))*.0024f;
            for(int b=0;b<f;b++)
            for(int a=0;a<f;a++)
            {
                int off=4*(((j-pad)*f+b)*width+(i-pad)*f+a);
                if(target[off+3]==0 && !lunar)continue;
                float du=(a+.5f)/f-.5f,dv=(b+.5f)/f-.5f;
                float x=wx+.5f+du,y=wy+.5f+dv;
                int p=k;float s=du,t=dv;
                if(s<0){p--;s++;}if(t<0){p-=w;t++;}
                float dist=At(field,p,s,t).X;
                var shading=At(light,p,s,t);
                float shadow=shading.Z,ao=shading.W;
                var uv=At(coords,p,s,t);
                float grit=detail?N(x*1.21f,y*1.56f,113):N(x*.77f,y*.74f,113);
                float chip=N(x*.33f,y*.45f,37);
                float wash=N(x*.071f,y*.089f,479);
                float macro=N(x*.022f,y*.034f,2404);
                float reach=Sat((dist+24)/8);
                var soil=lunar?Original(k):Read(target,off);
                float wetness=bank?S(17,0,dist)*(1-rim):0;
                if(wall)
                {
                    var c=BuiltFace(k,x,y,du,dv,rise,aspect,dist,soil,tag,shading,chip,grit,macro,out var opacity);
                    if(faces!=null && opacity>=.5f)CliffPixels.Mark(faces,width/f,i-pad,j-pad);
                    Put(off,c);
                    continue;
                }
                if(lunar)
                {
                    target[off+3]=B(255*S(-9f,-1.5f,dist));
                    if(target[off+3]==0)continue;
                }
                float variation=3.3f*macro+2.6f*wash+1.31f*chip+.58f*grit;
                float eroded=dist+(.61f+.39f*art.Relief)*variation;
                // Bound the irregular transition to the eroded lip. A separate
                // scree skirt outside the lip should not veil the entire wall.
                if(definition>0)
                    eroded=float.Lerp(eroded,dist+.72f+art.Relief*(1.32f*macro+1.06f*wash+
                        .74f*chip+.32f*grit),definition);
                float talus=art.Margins*reach*S(-23,-2,eroded+wash*4+macro*4+chip);
                float rimSoil=rim*S(-20,2,eroded)*S(11,-1,eroded);
                float lee=(1-rim)*S(-23,0,eroded)*S(13,0,eroded);
                var photo=tex.N!=0 ? tex.At(uv.X,uv.Y):new Vector4(120,116,109,.66f*chip+.49f*grit+.52f*wash);
                float mineral=photo.W;
                if(rift && !bank)
                {
                    Put(off,Rift(k,x,y,dist,variation,soil,photo,shading,uv.W,chip,grit,frozen));
                    continue;
                }
                float up=shading.Y, sun=shading.X;
                var rock=RockTint(photo,frozen,ecology,snow);
                float speckle=grit*.038f+chip*.025f+macro*.051f;
                float skylight=Sat(.6f+.33f*up-.26f*ao);
                float fault=uv.W*(.66f+.34f*chip);
                float backlight=.08f*aspect+.14f*macro;
                float directional=.75f*(sun-.45f)-.37f*shadow-.30f*ao-.15f*fault+backlight;
                float sunlit=Sat(sun*(1-shadow)+.22f*up);
                float level=1+art.Shade*directional*.76f+speckle+fieldTint*weight;
                var ambient=frozen?new Vector3(4,18,32):lunar?new(2,2,4):new(7,12,19);
                float breakage=Sat(.48f+mineral*.27f+.18f*chip-.28f*fault);
                float edge=eroded+1.7f*(breakage-.45f)+.31f*up;
                Vector3 pigments=default;
                Vector4 shape=default;
                if(projection!=null && edge> -8)
                {
                    shape=projection.Sample(SurveyCoord(kind,x,y,macro,wash,chip),out pigments);
                    // The projected relief also breaks the visible lip. Do not
                    // expand the navigable area or write to TMP height buffers.
                    float ledge=Math.Clamp((shape.X-8.5f)*.33f+.38f*shape.W,-1.35f,1.54f);
                    float tooth=frozen ? (1.14f*macro+.56f*wash+.19f*chip)*rim : 0;
                    float change=ledge*(frozen?.54f+1.58f*rim:.63f+.30f*rim)+.80f*tooth;
                    edge+=art.Relief*modeled*S(-8,-4,edge)*change;
                    // A few blue/grey pixels in the TMP margin can represent
                    // loose debris. Do not inflate these into detached peaks.
                    if(support<1)edge=float.Lerp(edge,Min(edge,dist-1.35f),modeled*(1-support));
                    rimSoil=float.Lerp(rimSoil,rim*S(frozen?10:8,-.7f,edge),modeled);
                    lee=float.Lerp(lee,(1-rim)*S(frozen?15:9,-.6f,edge),modeled);
                }
                Vector4 profile=default;
                float rear=0,low=0,facing=0,settle=0;
                if(sectionWeight>0)
                {
                    profile=At(sectionField!,p,s,t);
                    rear=RearFace(profile);
                    facing=S(-15,-1,profile.X);
                    low=facing*S(.42f,.09f,profile.Y);
                    settle=S(-.4f,.73f,.73f*macro+.61f*N(.037f*x,.036f*y,809)+.36f*wash);
                    // Retain the actual template outline. Only weather inland edges
                    // of the high plane, never outline the mathematical height step.
                    float wear=rear*(.47f+.98f*(1-rim))*(.84f+.44f*settle)*(climate==0?.48f:1);
                    edge+=sectionWeight*(art.Relief*(2.1f*macro+.42f*chip+1.41f*wash)-wear);
                }
                float aa=f==1?.74f:.48f;
                float alpha=S(float.Lerp(-1.8f,-aa,definition),float.Lerp(1.55f,aa,definition),edge);
                float frost=S(-.22f,.66f,macro*.6f+wash*.45f+.41f*chip+.26f*grit);
                if(frozen)
                {
                    var glacier=rock*(.27f+.73f*level);
                    float clear=Sat(.53f-.28f*mineral+.24f*shadow);
                    float lip=Sat(.67f*rimSoil+.85f*up+.38f*frost+.21f*mineral-.31f);
                    var pack=new Vector3(191,211,227)*(1+.065f*grit+.05f*wash+.07f*sunlit-.21f*shadow);
                    rock=Mix(glacier+new Vector3(0,9,16)*clear,pack,lip*.75f);
                    rock+=new Vector3(22,29,32)*(sunlit*S(.8f,2,mineral));
                    rock=Mix(rock,new Vector3(18,64,89)+rock*.43f,wetness*.74f);
                }
                else
                {
                    if(mountains!=null && !bank && !rift && alpha>.05f)
                    {
                        var m=mountains.Sample(x,y);
                        float a0=.38f*mountains.Strength*m.W;
                        rock=Mix(rock,RGB(m)*(.98f+.22f*mineral),a0);
                    }
                    rock=rock*Max(.25f,level)+ambient*(1-.75f*sunlit)*skylight;
                    {
                        float lush=(1-ecology)*(1-snow);
                        float moss=Sat(.36f*up+.48f*rimSoil+.29f*lee+.32f*wetness+.19f*fault);
                        moss*=S(-.05f,.62f,wash+.48f*chip+.49f*macro+.29f*grit);
                        rock=Mix(rock,rock*new Vector3(.64f,.9f,.45f)+new Vector3(9,14,4),moss*lush);
                        float mantle=S(.33f,.9f,.66f*up+.23f*frost+.11f*mineral+.42f*rimSoil+.26f*lee+.14f*chip);
                        var snowcap=new Vector3(182,199,214)*(.97f+.1f*grit+.055f*macro+.07f*sunlit-.22f*shadow);
                        rock=Mix(rock,snowcap,mantle*snow);
                        rock*=1-.29f*wetness;
                        rock+=new Vector3(2,12,14)*wetness;
                        float dust=ecology*Sat(.39f*up+.33f*lee+.24f*rimSoil)*(.53f+.45f*frost);
                        rock=Mix(rock,new Vector3(196,157,104)*(.83f+.19f*mineral+.09f*grit),dust);
                    }
                }

                // The legacy tint is only visible in mixed climates and at the lip.
                float projected=projection!=null ? modeled*S(-3+1.9f*art.Definition,4-3.1f*art.Definition,edge) : 0;
                if(projected<1 && sandMix>0)
                {
                    float bed=Bed(x,y,At(field,p,s,t).Z,2.7f*macro+1.6f*wash+.36f*chip+.11f*grit);
                    float drift=Sat(.65f*lee+.37f*rimSoil+.16f*up+.1f*wash)*(1-wetness);
                    rock=Mix(rock,SandFace(rock,bed,up,sunlit,shadow,fault,mineral,wash,chip,grit,drift),sandMix);
                }
                if(projected<1 && snowMix>0)
                    rock=Mix(rock,SnowFace(rock,up,rimSoil,lee,sunlit,shadow,ao,fault,wash,chip,grit,
                        mineral,wetness),snowMix);
                if(projected<1 && iceMix>0)
                    rock=Mix(rock,IceFace(rock,up,rimSoil,sunlit,shadow,ao,uv.W,wash,chip,grit,
                        mineral,wetness,uv.X*28+.32f*wash+.1f*chip),iceMix);
                if(modeled>0 && edge> -3)
                {
                    if(projection!=null)
                    {
                        var face=SurveyFace(kind,pigments,shape,rimSoil,lee,aspect,wash,chip,grit,shadow,ao,wetness);
                        if(climate==2 && sectionWeight>0)
                        {
                            float cap=Sat(.77f*rimSoil+.21f*wash+.14f*chip+.24f*rear);
                            var cut=IceSection(pigments,shape,x,y,profile.Y,cap,shadow,ao,macro,wash,chip,grit,aspect);
                            face=Mix(face,cut,.62f);
                        }
                        rock=Mix(rock,face,projected);
                    }
                    else rock=ModelFace(rock,kind,x,y,macro,wash,grit,chip,
                        mineral,rimSoil,lee,edge,aspect,wetness,modeled,shadow,ao);
                }
                // Wind-blown mud overtops the lip. Small fragments recede into the
                // actual sampled soil; deposited snow and ice are independent layers.
                var ground=soil;
                if(talus>0 && alpha<1)
                {
                    float blend=Sat(talus*(.32f+.38f*frost+.19f*chip+.11f*wash));
                    float spread=Sat(.29f+.41f*breakage+.17f*grit+.27f*chip+.31f*wash);
                    var sediment=frozen?new Vector3(157,188,206):
                        lunar?new Vector3(109,110,114):Mix(Mix(new(119,100,74),new(173,130,83),ecology),new(160,176,194),snow);
                    var ridge=Mix(sediment*(1+.15f*chip+.11f*grit),rock*(.92f+.11f*grit),
                        S(.31f,1.03f,spread+talus*.13f));
                    // Keep blue ice inside the face. Deposit windblown snow on the land side.
                    if(iceMix+snowMix>0)
                    {
                        float drift=Sat((iceMix+snowMix)*(.35f+.52f*rim+.23f*frost)*(1-wetness));
                        ridge=Mix(ridge,new Vector3(176,196,215)*(1+.055f*grit+.07f*wash),drift);
                    }
                    if(definition>0)
                    {
                        float apron=S(-8.5f,-1,eroded+2*wash+1.6f*chip+.46f*grit);
                        float gritPatch=S(.25f,.79f,spread+.14f*grit);
                        blend=float.Lerp(blend,art.Margins*apron*(.069f+.395f*gritPatch),definition);
                    }
                    ground=Mix(ground,ridge,blend*(.98f-.24f*rim));
                    ground*=1+(.074f*rimSoil-.13f*lee)*(1-.62f*definition);
                }
                ground=ground*Max(.42f,1-.38f*shadow-.36f*ao)+ambient*(.4f*shadow);
                float gritCover=art.Margins*S(8,0,Abs(edge-1.2f))*(.26f+.40f*frost+.26f*chip-.11f*mineral);
                alpha*=1-Sat(gritCover*(.46f+.19f*rim))*(1-.91f*definition);
                if(definition>0)
                {
                    float contact=S(-3,-.2f,edge)*S(.7f,-.1f,edge)*(1-rim);
                    ground*=1-.24f*art.Shade*definition*contact;
                }
                if(sectionWeight>0)
                {
                    float guide=sectionWeight*Sat(art.Margins);
                    float crown=S(14,0,edge)*(1-low);
                    if(climate==3 && edge> -2)
                    {
                        var slab=temperate!.Sample(SurveyCoord(3,x,y,macro,wash,chip),out var tint);
                        var block=SurveyFace(3,tint,slab,rimSoil,lee,aspect,wash,chip,grit,shadow,ao,0);
                        float pockets=S(.06f,.93f,.48f+.50f*macro+.39f*wash-.26f*chip);
                        rock=Mix(rock,block,sectionWeight*(.15f+.176f*pockets));
                        var moss=rock*new Vector3(.56f,.76f,.37f)+new Vector3(8,14,4);
                        rock=Mix(rock,moss,guide*pockets*Sat(.64f*slab.Z+.46f*crown+.32f*chip+.14f*grit));
                    }
                    if(climate==1)
                    {
                        float padded=Sat(.29f+.68f*macro+.29f*wash+.18f*chip);
                        float cornice=5.25f*padded+1.55f*wash+.52f*chip+.19f*grit-edge;
                        var pack=new Vector3(200,215,225)*(1+.036f*grit+.07f*macro-.15f*shadow);
                        rock*=1-.23f*S(-3,-1,cornice)*S(.46f,-.63f,cornice)*padded*crown*art.Shade;
                        rock=Mix(rock,pack,guide*crown*S(-.64f,.57f,cornice)*padded);
                        float drift=guide*low*S(-14,-1,edge)*S(1+12*settle,-2+11*settle,edge)*settle;
                        var powder=new Vector3(180,197,215)*(1+.045f*grit+.051f*wash-.11f*shadow);
                        rock=Mix(rock,powder,drift*.69f);
                        ground=Mix(ground,powder,drift*.56f);
                    }
                    if(climate==2 && edge<2)
                    {
                        float crust=Max(rim*(1-rear),rear*S(-2,4,profile.W))*(1-low);
                        ground=IceCap(ground,x,y,guide*crust,Max(0,-edge),shadow,macro,wash,chip,grit,art.Shade);
                    }
                    float seat=guide*low*S(-17,-1,edge+3*macro+1.46f*wash+.39f*chip)*(.27f+.73f*settle);
                    if(seat>0)
                    {
                        var gritBed=climate==0?new Vector3(159,106,67):climate==3?new Vector3(89,77,53):
                            climate==2?new Vector3(142,172,191):new Vector3(165,183,197);
                        ground=Mix(ground,gritBed*(1+.15f*chip+.11f*grit+.11f*mineral),seat*.43f);
                        ground*=1-.17f*seat*art.Shade;
                        rock*=1-.085f*seat*art.Shade;
                    }
                    if(rear>0)
                    {
                        float turf=Sat(.39f+.24f*macro+.21f*wash+.12f*chip+.08f*grit);
                        var ridge=Mix(soil,rock,.14f+.26f*turf)*(1+.13f*grit+.072f*chip+.06f*sunlit);
                        rock=Mix(rock,ridge,rear*(.11f+.34f*turf)*guide*(climate==0?.30f:1));
                    }
                }
                // Use the painted rock edge, excluding the broad material blend, talus and cast shadow.
                if(faces!=null && alpha>=.5f && !rift && (tag&CliffTag.Cascade)==0)
                    CliffPixels.Mark(faces,width/f,i-pad,j-pad);
                var color=Mix(ground,rock,alpha);
                if(terraces!=null && LandRock(tag))
                    color=Mix(color,TerraceColor(At(terraces,p,s,t),color,soil,rock,dist,edge,sunlit,shadow,fault,mineral,
                        macro,wash,N(x*.156f,y*.213f,947),chip,grit,false),terraceWeight);
                if(rift && bank)
                    color=Cavern(color,At(field,p,s,t),x,y,variation,chip,grit,mineral,fault);
                Put(off,color);
            }
        }
    }

    // Low light in the arch, reflected blue-green light at the water line and
    // a thin wet shelf. Reconstruct the opening without magnifying black pixels.
    static Vector3 Cavern(Vector3 stone,Vector4 profile,float x,float y,float erosion,float chip,
        float grit,float mineral,float fault)
    {
        float d=profile.X;
        float flow=N(x*.09f,y*.62f,939)+.33f*N(x*.49f,y*1.22f,949);
        float lum=profile.Y+erosion*2.6f+chip*7+grit*3+mineral*6;
        float arch=S(98,37,lum)*S(-2,3,d);
        float deep=S(56,9,lum);
        float pool=Sat(profile.W)*S(-.6f,1.7f,d);
        float bounced=S(.01f,.36f,pool);
        float film=S(.006f,.53f,pool+.048f*flow+.016f*chip);
        var dusk=new Vector3(22,27,30)+new Vector3(13,28,27)*bounced;
        var dark=Mix(stone,dusk*(.91f+.17f*chip+.22f*mineral-.23f*fault),.41f+.57f*deep);
        dark*=.93f-.16f*deep;
        var c=Mix(stone,dark,arch);
        var water=new Vector3(52,83,81)*(1+.15f*flow+.083f*grit+.074f*chip);
        water+=new Vector3(31,46,38)*S(.52f,1.26f,flow+grit*.34f);
        float wet=S(0,.35f,pool)*S(.92f,.38f,pool);
        c=Mix(c,c*new Vector3(.67f,.83f,.69f)+new Vector3(1,8,4),wet);
        return Mix(c,water,film*.86f);
    }

    // A crevasse is hollow. Keep the two rims bright and read relative depth from
    // the source's broad light field, not from a second convex cliff shadow.
    float SampleLuma(int k,float x,float y)
    {
        float dx=Frac(x)-.5f,dy=Frac(y)-.5f;
        if(dx<0){k--;dx++;}if(dy<0){k-=w;dy++;}
        float a=float.Lerp(Luma(Original(k)),Luma(Original(k+1)),dx);
        float b=float.Lerp(Luma(Original(k+w)),Luma(Original(k+w+1)),dx);
        return float.Lerp(a,b,dy);
    }
    static float RiftDrop(float mass,float dist,bool moon)=>
        moon ? S(54,13,mass)*S(4,11.8f,dist) : S(162,27,mass)*S(0,6,dist);

    Vector3 Rift(int k,float x,float y,float dist,float erosion,Vector3 floor,Vector4 photo,
        Vector4 shade,float crack,float chip,float grit,bool iceFace)
    {
        float lip=dist+.44f*erosion+.55f*chip;
        float edge=S(-2,1.2f,lip);
        float n=photo.W;
        float dark=iceFace?34:8,pale=iceFace?203:147;
        float mass=field[k].Y;
        float zone=S(dark,pale,mass);
        float height=Sat(.68f*zone+.25f*Sat((Luma(Original(k))-dark)/(pale-dark))+.07f);
        float grains=N(x*.72f,y*.069f,893)+.54f*N(x*1.48f,y*.23f,872);
        float fissure=1-S(.02f,.26f,Abs(grains+.13f*chip));
        float direct=Sat(.32f+.63f*shade.X-.27f*shade.Z+.18f*shade.Y);
        float drop=RiftDrop(mass,dist,lunar);
        if(lunar)
        {
            // Keep midtones in the benches. Only the narrow floor loses direct sunlight.
            float sample=SampleLuma(k,x,y);
            n=Math.Clamp(n*.73f+.12f*grains,-1.47f,1.41f);
            float shelf=S(12.2f,.46f,lip)*(.53f+.47f*S(11,100,sample));
            height=Sat(.19f+.25f*zone+.44f*S(3,148,sample)+.36f*shelf);
        }
        float ridge=S(1,-3,lip)*S(-9,-3,lip);
        float exposure=1+art.Shade*(.29f*direct-.23f*shade.W-.18f*crack-.12f*fissure);
        float value=Max(.15f,.83f+.33f*n+.13f*grains+.09f*grit+.11f*chip);
        var bright=iceFace?new Vector3(170,219,240):new(167,171,177);
        var deep=iceFace?new Vector3(12,38,62):new(20,21,27);
        var block=Mix(deep,bright,height)*exposure*value;
        block=Mix(block,deep*(.79f+.20f*height+.13f*grit),.66f*drop);
        if(iceFace)block=Mix(block,RGB(photo)*Max(.16f,height),.31f);
        if(lunar)
        {
            float lightRim=Sat(.55f*direct+.31f*shade.Y+.17f-.38f*shade.Z);
            float lit=(.86f+lightRim*.37f)-.13f*shade.W-.18f*crack;
            var stone=new Vector3(150,154,171)*(.51f+.22f*n+.086f*grains+.14f*chip+.14f*grit);
            var ash=new Vector3(16,18,31);
            block=Mix(block,Mix(ash,stone,.27f+.61f*height),.30f);
            block=Mix(block,ash*(.69f+.17f*grit),.54f*drop);
            block=block*Max(.44f,1+art.Shade*(lit-1))+new Vector3(4,6,11)*(1-drop);
            float ledge=Sat(.53f+.28f*N(x*.33f,y*.076f,631)+.22f*chip+.23f*n);
            float scatter=S(-3.1f,1,lip)*S(5.7f,1,lip)*(.52f+.48f*S(51,118,mass));
            block=Mix(block,new Vector3(124,128,140)*(1+.16f*grit+.15f*chip+.21f*n),
                scatter*ledge*.48f);
            float tuff=S(1.6f,-3.6f,lip);
            var upper=new Vector3(150,154,168)*(1+.17f*chip+.045f*n+.11f*grit);
            block=Mix(block,upper,.29f*tuff);
        }
        var dust=iceFace?new Vector3(189,206,223):new Vector3(169,171,179);
        float falloff=art.Margins*S(-9,0,lip)*(iceFace?1:S(162,92,mass));
        var fragments=dust*(1+.16f*n+.15f*chip+.12f*grit+.07f*ridge);
        var bank=Mix(floor,fragments,falloff*(.57f+.34f*grit+.19f*chip));
        bank*=1+art.Shade*(.11f*direct-.14f*shade.Z-.17f*shade.W)*falloff;
        var result=Mix(bank,block,edge);
        return Mix(result,fragments,S(.34f,1.28f,n+chip*.6f+grit*.72f)*S(5,0,Abs(lip))*.73f);
    }

    Vector3 RockTint(Vector4 photo,bool frozen,float sand,float snow)
    {
        float v=photo.W;
        var rgb=RGB(photo);
        if(frozen)
        {
            if(ice==null)return new Vector3(94,160,186)+v*new Vector3(54,46,38);
            return Mix(rgb,new Vector3(117,163,188)+v*new Vector3(47,41,36),.29f);
        }
        float l=Luma(rgb);
        var intrinsic=rgb-new Vector3(l);
        var baseColor=style switch {
            'B'=>new Vector3(136,112,87),'C'=>new(88,88,84),'D'=>new(109,105,90),_=>new(120,115,103)
        };
        var sandy=style switch {
            'B'=>new Vector3(172,112,68),'C'=>new(132,94,69),'D'=>new(150,114,81),_=>new(155,119,84)
        };
        float scale=1+v*(style=='C'?.36f:.315f);
        var stoneBase=Mix(Mix(baseColor,sandy,sand),new Vector3(103,113,126),snow);
        if(lunar)stoneBase=new Vector3(118);
        return stoneBase*Max(.19f,scale)+intrinsic*(lunar?0:.28f*(1-snow));
    }
}
#endif
