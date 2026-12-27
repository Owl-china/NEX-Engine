'use strict';
// One length unit is a native terrain pixel. A mesh has a shared parametric
// domain with its UV charts, including coincident vertices on opposite cuts.
// +X runs along the coast, +Y points up, +Z projects towards the camera.
const W=2048,H=1024,P=4,U=W/P,V=H/P,TAU=2*Math.PI;
const {floor,abs,min,max,sqrt,sin,cos,pow,hypot}=Math;
const index=(x,y)=>(x&(W-1))+W*(y&(H-1));
const field=()=>new Float32Array(W*H);
const clamp=(n,a=0,b=1)=>max(a,min(b,n));
const mix=(a,b,f)=>a+(b-a)*f;
const cubic=t=>t*t*(3-2*t);
const smooth=(a,b,t)=>cubic(clamp((t-a)/(b-a)));
const frac=x=>x-floor(x);
const wrap=(x,n)=>x-n*floor(x/n);
function hash(x,y,s){
    let h=Math.imul(x,0x64c14027)^Math.imul(y,0x58c86719)^Math.imul(s,0x73ad1787);
    h=Math.imul(h^(h>>>16),0x7feb352d);
    h=Math.imul(h^(h>>>15),0x846ca68b);
    return ((h^(h>>>16))>>>0)/2147483648-1;
}
// All frequencies have an integral number of cells over the strip. Warp
// positions, never the boundary conditions. Negative coordinates are valid.
function noise(x,y,n,m,s) {
    m*=2;
    x*=n/U;y*=m/V;
    let i=floor(x),j=floor(y);
    const u=cubic(x-i),v=cubic(y-j);
    i=wrap(i,n);j=wrap(j,m);
    const a=i===n-1?0:i+1,b=j===m-1?0:j+1;
    return mix(mix(hash(i,j,s),hash(a,j,s),u),mix(hash(i,b,s),hash(a,b,s),u),v);
}
// A joint is the bisector between two irregularly spaced masses. Signed
// distance is in cell units. Individual planes have their own strike and dip.
function fracture(x,y,n,m,s){
    m*=2;
    x*=n/U;y*=m/V;
    const ix=floor(x),iy=floor(y);
    let r0=1e4,r1=1e4,a=0,b=0,l=0,k=0,p=0,q=0;
    for(let j=iy-1;j<=iy+1;j++)for(let i=ix-1;i<=ix+1;i++){
        const u=wrap(i,n),v=wrap(j,m);
        const dx=x-i-.5-.42*hash(u,v,s),dy=y-j-.5-.42*hash(u,v,s+17);
        const d=dx*dx+dy*dy;
        if(d<r0){
            r1=r0;l=a;k=b;r0=d;a=dx;b=dy;p=u;q=v;
        } else if(d<r1){r1=d;l=dx;k=dy;}
    }
    const gap=(r1-r0)/max(.01,2*sqrt((l-a)**2+(k-b)**2));
    const tone=hash(p,q,s+23),dip=hash(p,q,s+43);
    return {gap,tone,dip,plane:a*dip+b*hash(p,q,s+59),dx:a,dy:b};
}
// Erosion follows intersecting planes rather than following the smooth
// seams of a regular noise grid. Alternating diagonals avoid a fixed grain.
function facets(x,y,n,m,s){
    m*=2;
    x*=n/U;y*=m/V;
    let i=floor(x),j=floor(y),u=x-i,v=y-j;
    i=wrap(i,n);j=wrap(j,m);
    let a=i===n-1?0:i+1,b=j===m-1?0:j+1;
    if((i+j+s)&1){const tmp=i;i=a;a=tmp;u=1-u;}
    const l=hash(a,j,s),r=hash(i,b,s);
    return u+v<=1?(1-u-v)*hash(i,j,s)+u*l+v*r:
        (u+v-1)*hash(a,b,s)+(1-v)*l+(1-u)*r;
}
function weather(x,y,g,s){
    const u=x+3.2*g.broad+.87*g.bend+.33*g.flake;
    const v=y+1.4*g.bend+.38*g.flake+.13*g.grit;
    const a=facets(u,v,35,12,s),b=facets(u,v,73,26,s+14),c=facets(u,v,167,62,s+33);
    // Fracture scars occur in clusters. Broad faces between them stay intact.
    const cracks=clamp(.6+.52*g.bend+.31*g.flake+.14*g.grit);
    const f=abs(b+.27*c);
    const edge=(1-smooth(0,.34,f))*cracks;
    return 1.27*a+.78*b+.53*c+.26*facets(u,v,338,119,s+11)-.89*edge;
}
// Bed height and hardness vary independently. Weak beds retreat under the
// cap, while resistant bands break into long benches between fracture zones.
const strata=[
    [0,.33],[3,-.89],[7,1.55],[23,-1.15],[28,.55],[31,1.56],[50,-.61],
    [54,.13],[57,-.97],[61,1.47],[75,-.51],[79,.87],[91,-1.21],[97,.22],
    [100,1.12],[115,.35],[121,-1.32],[128,.33],
    [137,1.84],[142,-.46],[147,.95],[169,-1.54],[173,.45],[175,-.81],[179,1.37],
    [188,.12],[193,-.41],[197,1.06],[211,-1.29],[220,.47],[225,1.62],[231,-.56],
    [233,.76],[235,-.66],[240,1.21],[252,-.78],[256,.33]
];
function sandstone(x,y,g) {
    const {broad,bend,grit,flake}=g;
    const a=x+3.8*bend+2.53*noise(x,y,31,7,34)+.58*flake+.18*grit;
    const j=fracture(a,y+3.6*broad,11,2,491);
    const offset=(j.tone*1.32+1.46*j.plane)*smooth(0,.053,j.gap);
    const fold=5.51*noise(x,y,3,2,18)+3.15*noise(x,y,8,3,73)+1.25*bend+.57*flake+.14*grit;
    const v=wrap(y+fold+offset,V);
    let i=0;
    while(strata[i+1][0]<=v)i++;
    const [low,hard]=strata[i];
    const thickness=strata[i+1][0]-low;
    const t=(v-low)/thickness;
    const f=hash(i,0,440),rim=min(v-low,low+thickness-v);
    const stack=fracture(x+3.15*bend+1.16*flake-1.3*offset,y+fold,24,6,81);
    const side=1-smooth(.012,.252,j.gap),cleft=1-smooth(.003,.054,j.gap);
    const erosion=smooth(-.58,.68,noise(x,y,11,6,804)+.34*flake+.16*grit);
    const sunken=smooth(-.45,.63,noise(x,y,21,5,74)+.21*flake);
    const hinge=2.35*j.tone+4.8*j.plane+3.7*broad+1.39*facets(a,v,37,5,378);
    const shelf=1.57*hard*(.68+.63*noise(x,y,7,3,139))+.87*hard*(1-2*t);
    const undercut=(1-smooth(0,2.43,rim))*(.3+1.86*erosion+.33*f);
    const breakage=(1-smooth(.002,.104,stack.gap))*sunken*(.89+.77*noise(x,y,18,11,192));
    const rill=noise(x,v,12,77,4)*.25+noise(x,v,22,139,456)*.12;
    const chips=weather(a,v,g,607)*(.53+.85*erosion);
    const z=11.1+hinge+shelf-(2.92*side+2.24*cleft)*(.58+.84*sunken)-undercut-2.29*breakage+
        1.06*stack.plane+.36*stack.tone+.72*bend+.39*flake+.21*grit+rill+chips;
    return {z,unit:v,plane:f,joint:clamp(sunken*cleft+.48*breakage),mineral:hard*.35+.38*j.tone+.18*stack.tone};
}
function schist(x,y,g){
    const {broad,bend,grit,flake}=g;
    const rake=7.4*sin(TAU*y/V)+2.76*bend+.78*flake+1.43*noise(x,y,16,8,815);
    const dip=7.3*sin(TAU*(2*x/U+.18))+1.24*bend+.44*flake;
    const a=fracture(x+rake+2.2*broad,y+dip,17,2,540);
    const b=fracture(x+.56*rake-2.9*broad,y+dip+2.5*bend,23,7,100);
    const c=fracture(x+1.62*rake,y+dip-2.1*bend,43,10,844);
    const gorge=1-smooth(.006,.242,a.gap);
    const fissure=1-smooth(.003,.059,a.gap);
    const shelf=1-smooth(.005,.125,b.gap);
    const cleavage=(1-smooth(0,.077,c.gap))*smooth(-.52,.64,noise(x,y,17,8,254)+.33*bend);
    const fold=3.8*noise(x,y,6,3,95)+.46*bend;
    const foliation=facets(x+rake,wrap(y+dip*.8+fold,V),25,19,206);
    const mineral=a.tone*.58+.29*b.tone+.18*foliation;
    const block=2.13*a.tone+6.32*a.plane+1.1*b.tone+2.61*b.plane+.79*c.plane;
    const z=11.87+block+3.62*broad-4.09*gorge-1.39*fissure-2.24*shelf-1.71*cleavage+
        .82*bend+.62*foliation+.36*flake+.16*grit+weather(x+.71*rake,y+.33*dip,g,197)*.94;
    return {z,unit:wrap(y+dip+fold,V),plane:a.dip,joint:clamp(fissure+.48*shelf+.24*cleavage),mineral};
}
// Width varies along each ice fracture. An offshoot leaves the parent
// fracture at its hinge and thins to zero instead of dividing every pillar.
const cuts=[2,25,40,76,89,103,136,177,186,212,231,265,285,311,323,338,387,416,432,464,490,510];
function glacier(x,y,g) {
    const {broad,bend,grit,flake}=g;
    const lean=6.1*sin(TAU*y/V)+3.09*noise(x,y,6,2,919)+
        1.01*bend+.43*flake+.155*grit;
    const u=wrap(x+lean+1.83*noise(x,y,21,3,380),U);
    let i=0;
    while(i<cuts.length && cuts[i]<u)i++;
    let depth=0,opening=0,ice=0,spur=0;
    for(let t=i-3;t<=i+2;t++){
        const j=wrap(t,cuts.length),c=cuts[j]+floor(t/cuts.length)*U;
        if(abs(u-c)>23)continue;
        const phase=frac(2*y/V+.5*hash(j,0,1481)+.096*sin(TAU*y/V));
        const v=(phase-.5)*V*.5;
        const lean2=hash(j,3,55)*sin(phase*TAU)*2.42;
        const dx=u-c+lean2+3.12*noise(x,y,16,2,359+2*j);
        const main=.5+.5*hash(j,0,125);
        const length=(.38+main*.62)*V*.25;
        const strength=clamp(1-abs(v)/length);
        const width=.18+(1.66+3.9*main)*pow(strength,1.45);
        const taper=clamp(strength*7.5);
        const edge=abs(dx)/(width*(1+.14*bend));
        const cut=(1-smooth(.03,1.12,edge))*taper;
        const shoulder=(1-smooth(.04,1.82,edge))*taper;
        const toe=(1-smooth(.05,2.85,edge))*taper;
        const branch=clamp(v/length+.14),drift=(hash(j,1,41)<0?-1:1)*branch*(6.7+5*main);
        const split=(1-smooth(.13,1.22,abs(dx+drift)))*smooth(.03,.29,branch)*smooth(.99,.54,branch);
        opening=max(opening,cut+.69*split);
        depth=max(depth,(3.7+1.68*main)*cut+1.68*shoulder+1.27*toe+2.39*split);
        ice=max(ice,shoulder);
        spur=max(spur,split);
    }
    // Give each spur a wide front and two unequal bevels. The ridge line
    // wavers independently of the deep joint so the inner wall is visible.
    const left=wrap(i-1,cuts.length);
    const x0=cuts[left]+floor((i-1)/cuts.length)*U;
    const x1=cuts[wrap(i,cuts.length)]+floor(i/cuts.length)*U;
    const width=x1-x0,t=clamp((u-x0)/width);
    const slope=hash(left,0,752)*smooth(0,.20,min(t,1-t));
    const crown=.39+.18*hash(left,1,401)+.11*noise(x,y,10,4,61);
    const lobe=min(t/crown,(1-t)/(1-crown));
    const flank=clamp(min(t/(crown*.77),(1-t)/((1-crown)*.9)));
    const tip=clamp(.5+.5*noise(x,y,13,4,741));
    const fan=(2.42*flank+1.35*lobe-2.15+1.98*slope*(2*t-1))*
        (.68+.83*tip)*smooth(0,11,width);
    const plates=fracture(x+.72*lean+.36*flake,y+3.45*broad+.8*bend,20,2,141);
    const broken=fracture(x-.51*lean+.46*flake,y+2.75*bend,47,5,515);
    const rib=1-smooth(.007,.23,plates.gap);
    const scales=(1-smooth(.005,.12,broken.gap))*smooth(-.32,.61,bend+.55*flake);
    const compressed=wrap(y+4.7*noise(x,y,4,2,162)+1.5*bend+1.36*plates.plane,V);
    const plates2=fracture(x+.83*lean+.63*bend,y+2.8*bend+2.5*broad,26,4,797);
    const seam=(1-smooth(.002,.068,plates2.gap))*smooth(-.47,.72,plates2.tone*.27+bend+.34*flake);
    const splinter=weather(x+lean,y,g,412)*(.28+.44*tip)+.75*plates2.tone+
        1.76*plates2.plane-1.43*seam+.74*facets(u,y,106,7,118);
    const chips=smooth(.18,.92,noise(x,y,31,11,166)+.42*flake);
    const glass=fracture(x+.3*lean+.21*grit,y+1.8*flake,59,10,41);
    const chipDepth=(1.7*glass.plane+.5*glass.tone-1.13*(1-smooth(.006,.108,glass.gap)))*chips;
    const z=10.2+2.83*broad+3.5*plates.plane+1.11*plates.tone-2.08*rib-.83*depth-1.3*scales+
        .79*broken.plane+.7*bend+.35*flake+.14*grit+.17*noise(u,compressed,26,40,521)+fan+splinter+chipDepth;
    return {z,unit:compressed,plane:plates.dip,joint:clamp(.84*opening+.28*ice+.15*spur+.19*seam),
        mineral:clamp(.48*ice+.3*rib+.31*scales+.16*opening+.14*broad+.4*(1-flank))};
}
function snowLoad(z){
    // Probe the exposed shelf and the lip above it, then settle a finite
    // thickness on the slope. Unsupported walls and undersides stay bare.
    const support=field(),cap=field();
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        const slope=z[index(i,j+3)]-z[index(i,j-3)];
        const span=z[index(i,j+7)]-z[index(i,j-5)];
        const lee=clamp((z[k]-z[index(i,j-13)]+2.5)*.27);
        const ledge=clamp(.35*slope+.165*span);
        support[k]=smooth(.37,1,ledge)*(.18+.82*lee);
    }
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        let maxHold=0;
        for(let t=-4;t<=4;t++)for(let r=-2;r<=2;r++){
            const a=index(i+r,j+t);
            const fade=(1-.14*abs(t)-.12*abs(r))*clamp(1-abs(z[k]-z[a])*.25);
            maxHold=max(maxHold,support[a]*fade);
        }
        const x=i/P,y=j/P;
        const load=.152*noise(x,y,25,7,49)+.092*noise(x,y,99,45,224);
        cap[k]=smooth(.42,.82,maxHold+load);
    }
    const snow=field();
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        // Bridge sub-texel holes on a ledge, not neighbouring ridges.
        let s=0,w=0;
        for(let dy=-2;dy<=2;dy++)for(let dx=-2;dx<=2;dx++){
            const o=index(i+dx,j+dy);
            const a=(3-abs(dy))*(3-abs(dx))*clamp(1-.43*abs(z[k]-z[o]));
            w+=a;s+=a*cap[o];
        }
        snow[k]=smooth(.09,.89,s/w);
    }
    for(let k=0;k<cap.length;k++)z[k]+=.67*snow[k];
    return snow;
}
const names=['Sandstone','Alpine','Glacier'];
function sculpt(kind){
    const z=field(),unit=field(),joint=field(),mineral=field(),plane=field();
    const body=[sandstone,schist,glacier][kind];
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        const x=i/P,y=j/P;
        const broad=noise(x,y,7,3,362+kind)+.39*noise(x,y,15,4,995);
        const bend=noise(x,y,34,10,118)+.44*noise(x,y,76,24,533);
        const flake=noise(x,y,121,36,49)+.48*noise(x,y,234,80,44);
        const grit=noise(x,y,389,103,939)+.58*noise(x,y,794,234,119);
        const sample=body(x,y,{broad,bend,flake,grit});
        const height=sample.z;
        z[k]=height<3?3/(1+(3-height)/3):height>16?16+3.4*(height-16)/(3.4+height-16):height;
        unit[k]=sample.unit;plane[k]=sample.plane;
        joint[k]=sample.joint;mineral[k]=sample.mineral;
    }
    // Steep faults cross the vertex grid at arbitrary angles. Bevel only
    // high jumps so their side walls do not inherit a staircase of needles.
    // Fine pores, sediment and shelf tops remain on the material grid.
    const bevel=field();
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        const l=z[index(i-1,j)],r=z[index(i+1,j)],t=z[index(i,j-1)],b=z[index(i,j+1)];
        const local=(l+r+t+b)*.25;
        const d=max(abs(l-r),abs(t-b),abs(z[k]-local)*1.75);
        if(d<.63){bevel[k]=z[k];continue;}
        const diagonals=(z[index(i-1,j-1)]+z[index(i+1,j-1)]+z[index(i-1,j+1)]+z[index(i+1,j+1)])*.25;
        bevel[k]=mix(z[k],.68*local+.32*diagonals,.69*smooth(.63,2.65,d));
    }
    z.set(bevel);
    const snow=kind===1?snowLoad(z):null;
    // The vertex lattice is half the material resolution. Only its residual
    // is carried by the tangent-space detail texture.
    const vertices=field();
    for(let j=0;j<H;j+=2)for(let i=0;i<W;i+=2){
        const k=index(i,j);
        const inner=.56*z[k]+.11*(z[index(i+1,j)]+z[index(i-1,j)]+z[index(i,j+1)]+z[index(i,j-1)]);
        const l=z[index(i-2,j)],r=z[index(i+2,j)],t=z[index(i,j-2)],b=z[index(i,j+2)];
        const slope=max(abs(l-r),abs(t-b),abs(4*inner-l-r-t-b)*.45);
        vertices[k]=mix(inner,.25*(l+r+t+b),.38*smooth(1.01,3.7,slope));
    }
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        if((i|j)&1)vertices[k]=.5*(vertices[index(i-(i&1),j+(j&1))]+vertices[index(i+(i&1),j-(j&1))]);
    }
    return {kind,name:names[kind],vertices,z,unit,plane,joint,mineral,snow};
}
module.exports={W,H,U,V,P,sculpt,names,index,field,clamp,mix,smooth,frac,wrap,hash,noise};
