'use strict';
const {W,H,P,V,index,field,clamp,smooth,mix,wrap,hash,noise}=require('./sculpt');
const {max,min,abs,hypot,round,pow}=Math;
const byte=v=>round(clamp(v,0,255));
function pigment(m,k,x,y){
    const {unit,mineral,joint,kind,snow,z,plane}=m;
    const v=unit[k],grain=hash(x*P,y*P,729);
    const dust=noise(x,y,293,86,114)+.49*noise(x,y,798,237,113);
    const cloud=noise(x,y,18,7,311)+.56*noise(x,y,51,12,845);
    const mottling=noise(x,y,90,27,318)+.47*noise(x,y,241,70,345);
    let r,g,b,rough,detail;
    if(kind===0){
        // Each bed has its own mineral colour. Cross-bedding terminates at
        // the contact rather than following a synthetic contour everywhere.
        const sweep=wrap(v+4.2*noise(x,y,6,2,93)+.46*noise(x,v,14,7,79)+
            2.34*plane[k]+.22*mottling,V);
        const strata=.58*noise(x,v,13,30,41)+.35*noise(x,v,29,88,11)+.17*noise(x,v,59,211,75);
        const streak=.70*noise(x,sweep,8,77,496)+.3*noise(x,sweep,19,186,317);
        const oxide=clamp(.45+.37*mineral[k]+.35*strata+.16*cloud+.11*streak);
        const varnish=smooth(.24,.97,noise(x,y,39,3,88)+.38*mottling+.2*dust);
        const chalk=clamp(.39+.6*streak+.3*mottling);
        // Narrow beds of darker grains stop at the next joint. Pitting is
        // strongest in softer, sheltered sandstone between resistant strata.
        const pores=smooth(.26,.78,.79*dust+.37*grain+.21*mottling)*
            smooth(-.24,.86,cloud-.57*mineral[k]+.41*streak);
        const seam=smooth(.38,.83,noise(x,sweep,17,106,299)+.31*dust)*smooth(-.14,.72,cloud+.54*strata);
        const tone=17*strata+10*streak+12*mottling+11*dust+9*grain-37*varnish-22*joint[k]+18*cloud-35*pores-19*seam;
        r=148+36*oxide+19*chalk+tone;
        g=90+37*oxide+26*chalk+.89*tone;
        b=54+21*oxide+26*chalk+.68*tone;
        rough=.86+.07*dust-.17*varnish;
        detail=.062*streak+.021*dust+.012*grain-.092*pores-.046*seam;
    }else if(kind===1){
        // The weathered face is warmer than the surrounding powder. Snow
        // falls on supported ledges only, leaving a dark exposed contact.
        const cap=snow[k],rust=smooth(.07,.89,cloud+.4*mottling);
        const stripe=noise(x,v,23,92,155)+.29*noise(x,v,52,163,121);
        const quartz=smooth(.52,.97,stripe+.15*dust+.35*plane[k])*smooth(-.05,.64,mottling+.49*cloud);
        const tone=19*mineral[k]+13*cloud+12*mottling+11*dust+9*grain+9*stripe-14*joint[k]+22*quartz;
        const stone=83+tone,pack=208+7*cloud+4*mottling+6*dust+4*grain;
        r=mix(stone+14*rust,pack,cap);
        g=mix(stone+3+7*rust,pack+11,cap);
        b=mix(stone+8-4*rust,pack+18,cap);
        rough=mix(.82+.07*dust,.71+.06*mottling,cap);
        detail=(.055*stripe+.045*dust+.019*grain)*(1-.71*cap);
    }else if(kind===3){
        const seams=joint[k],damper=mineral[k];
        const water=noise(x,y,51,4,53)+.34*noise(x,y,115,11,698);
        const sun=clamp(.44+.36*plane[k]+.36*cloud-.26*water);
        const quartz=noise(x,v,32,86,957)+.31*noise(x,y,75,187,94);
        const fleck=smooth(.58,.9,quartz+.45*mottling+.34*grain);
        const moss=smooth(.28,.86,damper+.34*mottling+.16*dust+.13*grain);
        const lichen=smooth(.48,.92,cloud*.46+mottling*.7+water*.36+.33*dust);
        const dry=107+20*sun+17*cloud+12*mottling+11*dust+10*grain+27*fleck+7*quartz-19*seams-11*water;
        r=dry+8*sun-22*moss+9*lichen;
        g=dry+1-2*sun-5*moss+14*lichen;
        b=dry+2-13*sun-29*moss-4*lichen;
        rough=.81+.05*dust+.08*moss-.23*seams;
        detail=.044*quartz+.029*dust+.017*grain+.026*fleck;
    }else{
        // Pale bubbly ice, interrupted by narrow blue tension cracks.
        // Slender, folded dirt bands are independent of the vertical breaks.
        const voids=smooth(.08,1.25,joint[k]);
        const translucent=clamp(.135+.58*mineral[k]+.24*cloud+.072*mottling+.091*plane[k]);
        const bands=wrap(v+.86*noise(x,y,7,3,821)+.32*mottling,V);
        const fine=noise(x,bands,13,53,89)+.61*noise(x,bands,26,147,42);
        const vein=smooth(.39,.77,noise(x,bands,7,93,471)+.16*dust)*
            smooth(.04,.75,noise(x,y,9,3,450)-.45*joint[k]);
        const silt=smooth(.51,.96,noise(x,bands,6,24,723)+.24*fine+.13*dust)*
            smooth(-.26,.65,noise(x,y,5,3,52));
        const pores=smooth(.43,.81,dust+.18*grain);
        const debris=smooth(.54,.87,noise(x,bands,3,16,481)+.17*fine+.063*dust)*
            smooth(-.38,.67,cloud+.32);
        const tone=8*fine+12*mottling+9*dust+8*grain-12*pores+8*vein-21*debris;
        r=mix(197-91*translucent,43,voids)+tone-26*silt-21*vein;
        g=mix(217-40*translucent,100,voids)+tone-34*silt-7*vein;
        b=mix(231-19*translucent,142,voids)+tone-42*silt;
        rough=.52-.21*voids+.14*pores+.05*cloud;
        detail=.028*fine+.022*dust-.042*pores-.044*vein+.01*grain;
    }
    return {r:byte(r),g:byte(g),b:byte(b),rough:byte(rough*255),detail};
}
function shade(m) {
    const {z,vertices,kind}=m;
    const color=Buffer.alloc(W*H*3),normal=Buffer.alloc(W*H*3),orm=Buffer.alloc(W*H*3);
    const form=field(),baked=Buffer.alloc(W*H*4);
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        const a=pigment(m,k,i/P,j/P);
        color[3*k]=a.r;color[3*k+1]=a.g;color[3*k+2]=a.b;
        orm[3*k+1]=a.rough;
        form[k]=mix(vertices[k],z[k],.59)+a.detail;
    }
    const ray=[1,2,3,5,8,12,17,25,37,54,78,113];
    const neighbours=[2,5,11,22,43];
    for(let j=0,k=0;j<H;j++)for(let i=0;i<W;i++,k++){
        const l=index(i-1,j),r=index(i+1,j),t=index(i,j-1),b=index(i,j+1);
        const dx=(form[r]-form[l])*P*.5,dy=(form[b]-form[t])*P*.5;
        const a=(vertices[index(i+2,j)]-vertices[index(i-2,j)])*P*.25;
        const c=(vertices[index(i,j+2)]-vertices[index(i,j-2)])*P*.25;
        const inv=1/Math.sqrt(1+dx*dx+dy*dy);
        const len=1/Math.sqrt(1+a*a+c*c),tan=1/Math.sqrt(1+a*a);
        // Residual normal in the tangent frame of the sculpted surface.
        let nx=(a-dx)*tan*inv,ny=(a*c*dx-(1+a*a)*dy+c)*tan*len*inv;
        const nz=max(.28,(dx*a+dy*c+1)*len*inv);
        const n=.5/Math.sqrt(nx*nx+ny*ny+nz*nz);
        normal[3*k]=byte(255*(.5+nx*n));normal[3*k+1]=byte(255*(.5+ny*n));normal[3*k+2]=byte(255*(.5+nz*n));
        // Directional self-shadow from the upper left. The local ambient
        // occlusion is also available to the GLB, without baking sun into RGB.
        let shade=0,occlusion=0,crest=0;
        const center=form[k];
        for(const step of ray){
            const dz=form[index(i-step,j-round(.89*step))]-center-.58*step/P;
            shade=max(shade,clamp((dz+.035)/(.39+.061*step)));
        }
        for(const d of neighbours){
            const sum=form[index(i-d,j)]+form[index(i+d,j)]+form[index(i,j-d)]+form[index(i,j+d)]-4*center;
            occlusion+=.205*clamp(sum/(.72+.47*d));
            if(d<20)crest+=clamp(-sum/(.68+.44*d),-1,1)/3;
        }
        const light=clamp((.67*dx+.67*dy+.32)*inv);
        orm[3*k]=byte(255*(1-.75*occlusion));
        baked[4*k]=byte(255*vertices[k]/20);
        baked[4*k+1]=byte(255*light*(1-.89*shade));
        baked[4*k+2]=byte(255*clamp(.73*occlusion+.39*shade));
        baked[4*k+3]=byte(128+127*crest);
    }
    return {color,normal,orm,baked};
}
// Oblique orthographic projection of the same triangles exported to glTF.
// The camera sees the receding sides as well as the ledge tops. X and Y
// wrap as the triangles are written. Z selects the visible facet at a fold.
function project(m,tex){
    const {vertices,kind}=m,depth=field();
    const color=Buffer.alloc(W*H*3),relief=Buffer.alloc(W*H*4);
    const sx=-P*[.39,.35,.42,.36][kind],sy=P*[.48,.46,.45,.46][kind];
    function triangle(i,j,right){
        const ax=i+(right?2:0),ay=j+(right?2:0),bx=i+2,by=j,cx=i,cy=j+2;
        const a=index(ax,ay),b=index(bx,by),c=index(cx,cy);
        const z0=vertices[a],dz1=vertices[b]-z0,dz2=vertices[c]-z0;
        const x0=ax+sx*(z0-9),y0=ay+sy*(z0-9);
        const rx=bx-ax+sx*dz1,ry=by-ay+sy*dz1;
        const tx=cx-ax+sx*dz2,ty=cy-ay+sy*dz2;
        const det=rx*ty-ry*tx;
        if((right?-det:det)<=1e-7)return;
        const xmin=Math.ceil(x0+min(0,rx,tx)-1e-6),xmax=Math.floor(x0+max(0,rx,tx)+1e-6);
        const ymin=Math.ceil(y0+min(0,ry,ty)-1e-6),ymax=Math.floor(y0+max(0,ry,ty)+1e-6);
        for(let y=ymin;y<=ymax;y++)for(let x=xmin;x<=xmax;x++){
            const u=((x-x0)*ty-(y-y0)*tx)/det;
            const v=((y-y0)*rx-(x-x0)*ry)/det;
            if(u< -1e-6||v< -1e-6||u+v>1.000001)continue;
            const k=index(x,y),z=z0+u*dz1+v*dz2;
            if(depth[k]>=z)continue;
            depth[k]=z;
            const p=ax+u*(bx-ax)+v*(cx-ax),q=ay+u*(by-ay)+v*(cy-ay);
            const l=Math.floor(p),t=Math.floor(q),s=p-l,r=q-t;
            const lt=index(l,t),rt=index(l+1,t),lb=index(l,t+1),rb=index(l+1,t+1);
            for(let h=0;h<3;h++)color[3*k+h]=round(mix(
                mix(tex.color[3*lt+h],tex.color[3*rt+h],s),mix(tex.color[3*lb+h],tex.color[3*rb+h],s),r));
            relief[4*k]=byte(z*255/20);
            for(let h=1;h<4;h++)relief[4*k+h]=round(mix(
                mix(tex.baked[4*lt+h],tex.baked[4*rt+h],s),mix(tex.baked[4*lb+h],tex.baked[4*rb+h],s),r));
        }
    }
    for(let j=0;j<H;j+=2)for(let i=0;i<W;i+=2){
        triangle(i,j,false);triangle(i,j,true);
    }
    if(depth.some(d=>!(d>0)))throw Error('Uncovered projected texel in '+m.name);
    return {color,relief};
}
module.exports={shade,project};
