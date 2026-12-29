"""Assemble the two PBR colorways using the same glTF geometry, UV and sampler data."""
from config import *
tex=out/"Textures"; O=pkg; w=build
import numpy as np, struct as st,json,hashlib,io,copy
from PIL import Image
def read(f):
    magic,version,size,jlen,tag=st.unpack('<4sIII4s',f.read(20))
    assert magic==b'glTF' and version==2 and tag==b'JSON'
    data=json.loads(f.read(jlen))
    blen,tag=st.unpack('<I4s',f.read(8))
    assert tag==b'BIN\0' and blen+f.tell()==size and 'uri' not in data['buffers'][0]
    return data,f.tell()
def expand(data,unit,remaps):
    name='KHR_materials_variants'
    names=['Charcoal','Blue']
    data.setdefault('extensions',{})[name]={'variants':[{'name':x}for x in names]}
    data.setdefault('extensionsUsed',[]).append(name)
    mats=data['materials'];mapping={}
    for i,m in enumerate(mats[:]):
        part=m['name'].split()[0]
        if not (tex/(part+'_Blue_BaseColor.png')).is_file(): continue
        t=copy.deepcopy(m)
        t['name']=part+'   |   Blue'
        baseid=t['pbrMetallicRoughness']['baseColorTexture']
        nt=copy.deepcopy(data['textures'][baseid['index']])
        nt['source']=len(data['images'])
        data['images'].append(dict(bufferView=len(data['bufferViews']),mimeType='image/png',name=part+'_Blue_BaseColor'))
        data['bufferViews'].append({'buffer':0,'byteLength':0})
        baseid['index']=len(data['textures'])
        data['textures'].append(nt)
        mapping[i]=len(mats);mats.append(t)
        m['name']=part+'   |   Charcoal'
    assert len(mapping)==remaps
    for mesh in data['meshes']:
        for p in mesh['primitives']:
            i=p['material']
            if i in mapping:
                p.setdefault('extensions',{})[name]={'mappings':[{'material':i,'variants':[0]},{'material':mapping[i],'variants':[1]}]}
    data['asset'].setdefault('extras',{}).update({'unit':unit,'palette':'RA2 unittem.pal','default':'Charcoal', 'length_unit':'VXL rest frame / calibrated per axis'})
def convert(raw,dest,res,unit,remaps):
    with raw.open('rb') as f:
        info,offset=read(f)
        expand(info,unit,remaps)
        pics={k['bufferView']:k['name']for k in info['images']}
        total=0
        ranges=[]
        # A portable file with the same mesh hierarchy, regardless of texture resolution.
        for i,obj in enumerate(info['bufferViews']):
            if i in pics:
                p=tex/(pics[i]+'.png')
                assert p.stat().st_size
                if res==4096:source=p
                else:
                    im=Image.open(p)
                    im=im.resize((res,res),Image.Resampling.LANCZOS)
                    if pics[i].endswith('NormalGL'):
                        u=np.asarray(im,dtype=np.float32)/127.5-1.
                        u/=np.maximum(.00001,np.linalg.norm(u,axis=2,keepdims=True))
                        im=Image.fromarray(np.clip(u*127.5+128,0,255).astype('u1'))
                    buf=io.BytesIO();im.save(buf,format='PNG',compress_level=5)
                    source=buf.getvalue()
                size=source.stat().st_size if isinstance(source,Path) else len(source)
            else:
                source=offset+obj.get('byteOffset',0);size=obj['byteLength']
            assert obj['buffer']==0
            obj['byteOffset']=total;obj['byteLength']=size
            ranges.append((source,size))
            total+=size+(-size)%4
        info['buffers'][0]['byteLength']=total
        txt=json.dumps(info,ensure_ascii=False,separators=(',',':')).encode('utf-8')
        txt+=b' '*((-len(txt))%4)
        b=dest.with_suffix('.glb.part')
        with b.open('wb')as fw:
            fw.write(st.pack('<4sIII4s',b'glTF',2,len(txt)+total+28,len(txt),b'JSON'));fw.write(txt)
            fw.write(st.pack('<I4s',total,b'BIN\0'))
            for src,sz in ranges:
                if type(src)==int:f.seek(src);bs=f.read(sz)
                elif isinstance(src,Path):bs=src.read_bytes()
                else:bs=src
                assert len(bs)==sz
                fw.write(bs);fw.write(b'\0'*((-sz)%4))
        assert b.stat().st_size==len(txt)+total+28
        b.replace(dest)
    print(dest.name,dest.stat().st_size,flush=True)
def inspect(path,dim,role,parts,parts_material,controls,remaps):
    import mmap
    stats={'meshes':0,'triangles':0,'images':0,'tiny':0,'collapsed_uv':0,'bad_tangent':0,'zero_normals':0}
    with path.open('rb') as f:
        data,off=read(f)
        mm=mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ)
        def ar(k):
            desc=data['accessors'][k];b=data['bufferViews'][desc['bufferView']]
            assert 'byteStride' not in b
            return np.frombuffer(mm,dtype={5126:'<f4',5123:'<u2',5125:'<u4',5121:'<u1'}[desc['componentType']],offset=off+b.get('byteOffset',0)+desc.get('byteOffset',0),count=desc['count']*{'VEC3':3,'VEC2':2,'VEC4':4,'SCALAR':1}[desc['type']]).reshape(desc['count'],-1)
        for mesh in data['meshes']:
            stats['meshes']+=1
            for p in mesh['primitives']:
                aa=p['attributes']
                co=ar(aa['POSITION']);uv=ar(aa['TEXCOORD_0']);vn=ar(aa['NORMAL']);tan=ar(aa['TANGENT'])
                assert all(np.isfinite(z).all()for z in (co,uv,vn,tan)) and uv.min()>=0 and uv.max()<=1
                stats['zero_normals']+=int(np.sum(np.linalg.norm(vn,axis=1)<.99))
                stats['bad_tangent']+=int(np.sum(np.linalg.norm(tan[:,:3],axis=1)<.99))
                tr=ar(p['indices']).reshape(-1,3);assert tr.max()<len(co)
                stats['triangles']+=len(tr)
                v=co[tr].astype(float)
                stats['tiny']+=int(np.sum(np.linalg.norm(np.cross(v[:,1]-v[:,0],v[:,2]-v[:,0]),axis=1)<1e-14))
                u=uv[tr].astype(float);q=u[:,1]-u[:,0];r=u[:,2]-u[:,0]
                stats['collapsed_uv']+=int(np.sum((q[:,0]*r[:,1]-q[:,1]*r[:,0])==0))
        for im in data['images']:
            g=data['bufferViews'][im['bufferView']];a=off+g['byteOffset'];bs=mm[a:a+g['byteLength']]
            assert 'uri'not in im and im['mimeType']=='image/png'
            if dim==4096:assert bs==(tex/(im['name']+'.png')).read_bytes()
            obj=Image.open(io.BytesIO(bs));assert obj.size==(dim,dim);obj.verify();stats['images']+=1
        expected=json.loads((build/'full/stats.json').read_text('utf8'))
        assert stats['meshes']==sum(len(expected[k]['mesh']) for k in parts)
        assert {n['name'] for n in data['nodes'] if 'mesh' not in n}==controls
        assert stats['triangles']==sum(expected[k]['faces'] for k in parts)
        assert stats['images']==len(parts_material)*4+remaps and len(data['materials'])==len(parts_material)+remaps
        assert all(stats[k]==0 for k in ('zero_normals','bad_tangent','tiny','collapsed_uv')),stats
        stats.update(role=role,controls=len(controls),name=path.name)
        stats.update(bytes=path.stat().st_size,resolution=dim)
        print(path,stats,flush=True)
        return stats

def deliver(unit,plans,remaps):
    result=[]
    pkg.mkdir(exist_ok=True)
    for role,tag,name,parts,materials,controls in plans:
        for suffix,sz in [('',4096),('_1K',1024)]:
            dest=pkg/(name+suffix+'.glb')
            convert(build/(tag+'_raw.glb'),dest,sz,unit,remaps)
            result.append(inspect(dest,sz,role,parts,materials,controls,remaps))
    (build/'gltf.json').write_text(json.dumps(result,indent=2),'utf8')
