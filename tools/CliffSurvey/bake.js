'use strict';
// Standalone, reproducible model generator. Run from the repository root:
// node tools/CliffSurvey/bake.js <model-output-folder> <terrain-atlas-folder>
const fs=require('node:fs'),path=require('node:path'),zlib=require('node:zlib');
const {W,H,P,U,V,index,sculpt,names}=require('./sculpt');
const {shade,project}=require('./materials');

function word(n,little=false){
    const b=Buffer.alloc(4);
    if(little)b.writeUInt32LE(n>>>0);else b.writeUInt32BE(n>>>0);
    return b;
}
function png(bytes,channels){
    function chunk(type,body){
        const src=Buffer.concat([Buffer.from(type),body]);
        return Buffer.concat([word(body.length),src,word(zlib.crc32(src))]);
    }
    const stride=W*channels;
    const scan=Buffer.alloc(H*(stride+1));
    for(let j=0;j<H;j++){
        const k=j*stride;
        scan[k+j]=1;
        for(let i=0;i<stride;i++)scan[k+j+1+i]=bytes[k+i]-(i<channels?0:bytes[k+i-channels]);
    }
    return Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
        chunk('IHDR',Buffer.concat([word(W),word(H),Buffer.from([8,channels===3?2:6,0,0,0])])),
        chunk('IDAT',zlib.deflateSync(scan,{level:7})),chunk('IEND',Buffer.alloc(0))]);
}
// UV coordinates are defined before the camera projection. Use a duplicated
// seam for the UV wrap and periodic neighbour normals on both cuts.
function glb(mesh,images){
    const {name,vertices:z}=mesh;
    const stride=W/2+1,rows=H/2+1,count=stride*rows;
    const pos=new Float32Array(count*3),norm=new Float32Array(count*3);
    const tangent=new Float32Array(count*4),uv=new Float32Array(count*2);
    const indices=new Uint32Array((stride-1)*(rows-1)*6);
    let min=[Infinity,Infinity,Infinity],max=[-Infinity,-Infinity,-Infinity];
    for(let j=0,k=0,n=0;j<=H;j+=2)for(let i=0;i<=W;i+=2,k++){
        pos[3*k]=(i/P-U*.5)*.1;pos[3*k+1]=(V*.5-j/P)*.1;pos[3*k+2]=(z[index(i,j)]-9)*.1;
        for(let r=0;r<3;r++){
            min[r]=Math.min(min[r],pos[3*k+r]);max[r]=Math.max(max[r],pos[3*k+r]);
        }
        const a=.25*P*(z[index(i+2,j)]-z[index(i-2,j)]);
        const b=.25*P*(z[index(i,j+2)]-z[index(i,j-2)]);
        const len=1/Math.sqrt(1+a*a+b*b),t=1/Math.sqrt(1+a*a);
        norm[3*k]=-a*len;norm[3*k+1]=b*len;norm[3*k+2]=len;
        tangent[4*k]=t;tangent[4*k+2]=a*t;tangent[4*k+3]=-1;
        uv[2*k]=(i+.5)/W;uv[2*k+1]=(j+.5)/H;
        if(i<W && j<H){
            indices[n++]=k;indices[n++]=k+stride;indices[n++]=k+1;
            indices[n++]=k+1;indices[n++]=k+stride;indices[n++]=k+stride+1;
        }
    }
    const bufferViews=[],binary=[],accessors=[];
    let total=0;
    function add(b,target){
        const id=bufferViews.length;
        bufferViews.push({buffer:0,byteOffset:total,byteLength:b.length,target});
        binary.push(b,Buffer.alloc((-b.length)&3));
        total+=(b.length+3)&~3;
        return id;
    }
    for(const [data,type] of [[pos,'VEC3'],[norm,'VEC3'],[tangent,'VEC4'],[uv,'VEC2'],[indices,'SCALAR']]){
        const f=data!==indices,bufferView=add(Buffer.from(data.buffer),f?34962:34963);
        accessors.push({bufferView,count:f?count:data.length,type,componentType:f?5126:5125,
            ...(data===pos?{min,max}:{})});
    }
    const pics=images.map((bytes,i)=>({name:name+'_'+['BaseColor','Normal','ORM'][i],
        bufferView:add(bytes),mimeType:'image/png'}));
    const spec={asset:{version:'2.0',generator:'NEX CliffSurvey'},scene:0,scenes:[{nodes:[0]}],
        nodes:[{name,mesh:0}],meshes:[{name,primitives:[{attributes:{POSITION:0,NORMAL:1,TANGENT:2,TEXCOORD_0:3},
            indices:4,material:0}]}],materials:[{name,doubleSided:true,pbrMetallicRoughness:{
                baseColorTexture:{index:0},metallicFactor:0,roughnessFactor:1,metallicRoughnessTexture:{index:2}},
                normalTexture:{index:1,scale:.65},occlusionTexture:{index:2,strength:.82}}],
        textures:[0,1,2].map(source=>({source,sampler:0})),samplers:[{wrapS:10497,wrapT:10497,magFilter:9729,minFilter:9987}],
        images:pics,accessors,bufferViews,buffers:[{byteLength:total}]};
    const raw=Buffer.from(JSON.stringify(spec)),json=Buffer.concat([raw,Buffer.alloc((-raw.length)&3,32)]);
    return Buffer.concat([Buffer.from('glTF'),word(2,true),word(28+json.length+total,true),
        word(json.length,true),Buffer.from('JSON'),json,word(total,true),Buffer.from('BIN\0'),...binary]);
}
// Optional BC7 staging uses the engine's NativeGround/panels.py recipe.
function generate(modelOut,atlasOut,kinds,work){
    const panels=[];
    if(work)fs.mkdirSync(work,{recursive:true});
    fs.mkdirSync(modelOut,{recursive:true});
    fs.mkdirSync(atlasOut,{recursive:true});
    for(const kind of kinds){
        const m=sculpt(kind),mat=shade(m),game=project(m,mat);
        const maps=[png(mat.color,3),png(mat.normal,3),png(mat.orm,3)];
        const file=glb(m,maps);
        fs.writeFileSync(path.join(modelOut,m.name+'.glb'),file);
        for(let i=0;i<3;i++)fs.writeFileSync(path.join(modelOut,m.name+'_'+['BaseColor','Normal','ORM'][i]+'.png'),maps[i]);
        fs.writeFileSync(path.join(atlasOut,m.name+'_Color.png'),png(game.color,3));
        fs.writeFileSync(path.join(atlasOut,m.name+'_Profile.png'),png(game.relief,4));
        if(work){
            const rgba=Buffer.alloc(W*H*4,255);
            for(let i=0;i<W*H;i++)for(let c=0;c<3;c++)rgba[i*4+c]=game.color[3*i+c];
            fs.writeFileSync(path.join(work,String(panels.length).padStart(3,'0')+'.rgba'),rgba);
            panels.push({File:m.name+'_Color.png',Width:W,Height:H,PaddedWidth:W,PaddedHeight:H,Levels:1});
        }
        console.log(m.name+'   '+file.length+' bytes, '+W*H/2+' triangles');
    }
    if(work)fs.writeFileSync(path.join(work,"panels.json"),JSON.stringify(panels));
}
if(require.main===module){
    const [models,atlases,pick,work]=process.argv.slice(2);
    const selected=pick==='all'?null:pick;
    if(!models||!atlases)throw Error('Specify model and atlas output folders');
    if(selected && !names.includes(selected))throw Error('Unknown material '+selected);
    generate(models,atlases,selected?[names.indexOf(selected)]:names.map((_,i)=>i),work);
}
