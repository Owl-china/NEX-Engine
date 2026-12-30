"""Create one network-free HTML reviewer from trusted Workshop builds. No voxel files are included."""
import argparse
import base64
import gzip
import hashlib
import json
import sys
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
import sweep
sys.path.insert(0,str(HERE.parent/'common'))
from glb_io import read
from voxels import readsections

PROJECTS = {
    'miner': dict(variants=['Chrono_Miner_01']),
    'ifv': dict(variants=['IFV_00_Missile','IFV_01_Gun','IFV_02_Repair','IFV_03_Tech']),
    'grizzly': dict(variants=['Grizzly_V6'])
}

def binary(data):
    return base64.b64encode(data).decode('ascii')

def packed(raw):
    return binary(gzip.compress(raw, compresslevel=4, mtime=0))

def add(table, key, value):
    if table.setdefault(key,value) != value:
        raise ValueError(f'Divergent instances of shared data for {key}')

def tint_faces(grid,meta,xyz,palette):
    """Find the one occupied neighbour of each exposed face in the existing shell."""
    s=meta['sections'][0]
    p=(xyz.reshape(-1,3,3)-np.array(meta['legacy_origin']))/np.array(s['step'])
    centre=p.mean(axis=1)
    axis=np.ptp(p,axis=1).argmin(axis=1)
    face=np.eye(3)[axis]
    def sample(side):
        cell=np.floor(centre+side*.19*face).astype(int)
        possible=np.all((cell>=0)&(cell<grid.shape),axis=1)
        result=np.full(len(p),-1,np.int32)
        result[possible]=grid[tuple(cell[possible].T)]
        return result
    a,b=sample(-1),sample(1)
    assert ((a<0)^(b<0)).all()
    idx=np.maximum(a,b)
    # Distinguish neighbouring faces without baking sunlight into the source indices.
    light=np.array([[.79,.92],[.80,.87],[.60,1.]])[axis,(a>=0).astype(int)]
    rgba=np.zeros((len(idx),4),np.uint8)
    rgba[:,:3]=np.clip(palette[idx]*light[:,None],0,255).astype('B')
    rgba[:,3]=np.where((idx>=16)&(idx<=31),np.rint(190*light*(1.22-(idx-16)*.043)),0)
    return np.repeat(rgba,3,axis=0).tobytes()

def inventory(build,unit):
    config=json.loads((build/'config.json').read_text('utf8'))
    title=sweep.PROFILES[unit]['stem']+'_Inventory'
    origin=json.loads((Path(config['O'])/'History'/(title+'.json')).read_text('utf8'))
    pal=(Path(config['asset'])/'cache/unittem.pal').read_bytes()
    if hashlib.sha256(pal).hexdigest()!=origin['unittem_sha256']:
        raise ValueError('The palette differs from the audited build.')
    return origin['files'], np.frombuffer(pal,dtype='B').reshape(-1,3).astype(float)*255/63

def reference_parts(build,unit):
    for source in (unit,'raised') if unit=='miner' else (unit,):
        records,palette=inventory(build,source)
        parts=sweep.PROFILES[source]['parts']
        if len(parts)!=len(records):
            raise ValueError('Unexpected number of source sections for '+source)
        for (key,part),meta in zip(parts.items(),records):
            yield 'Raised' if source=='raised' else key,part,meta,palette

def models(unit,config):
    if unit=='miner':
        from variants import miner_id
        return [miner_id(config)]
    if unit=='grizzly':
        from variants import grizzly_id
        return [grizzly_id(config)]
    return PROJECTS[unit]['variants']

def project(build, unit):
    config=json.loads((build/'config.json').read_text('utf8'))
    if config['unit']!=unit:
        raise ValueError('Wrong build folder')
    root=Path(config['O'])
    result=dict(meshes={},tex={},mat={},joints={},reference={})
    result['edition']=config.get('edition','legacy')
    if unit=='miner':
        from miner.design import ANGLE
        result['tilt']=ANGLE
        result['head']=config.get('head','glass')
    for key,part,meta,palette in reference_parts(build,unit):
        original=Path(meta['vxl'])
        if hashlib.sha256(original.read_bytes()).hexdigest()!=meta['vxl_sha256']:
            raise ValueError('The voxel file differs from the audited build.')
        grid=next(readsections(original))[1]
        a=np.fromfile(build/('VXL_'+part+'.bin'),dtype='<f4').reshape(-1,3)
        assert len(a)%3==0 and np.isfinite(a).all()
        colors=tint_faces(grid,meta,a,palette)
        a=a[:,[0,2,1]].copy()
        a[:,2]*=-1
        result['reference'][key]=packed(a.tobytes()+colors)
    for tag in models(unit,config):
        path=root/(tag+'_1K.glb')
        with path.open('rb') as stream:
            blob,off=read(stream)
            def view(key):
                rec=blob['bufferViews'][key]
                assert not rec.get('byteStride') and rec['buffer']==0
                stream.seek(off+rec.get('byteOffset',0))
                return stream.read(rec['byteLength'])
            def array(key,dim):
                acc=blob['accessors'][key]
                dtype={5126:'<f4',5123:'<u2',5125:'<u4'}[acc['componentType']]
                assert acc['type']==('SCALAR' if dim==1 else 'VEC'+str(dim))
                return np.frombuffer(view(acc['bufferView']),dtype=dtype,count=dim*acc['count'],
                                     offset=acc.get('byteOffset',0)).reshape(-1,dim)
            def texid(index):
                return blob['images'][blob['textures'][index]['source']]['name']
            for texture in blob['images']:
                assert texture['mimeType']=='image/png'
                key=texture['name']
                add(result['tex'],key,binary(view(texture['bufferView'])))
            def material(k):
                row=blob['materials'][k]
                return texid(row['pbrMetallicRoughness']['baseColorTexture']['index'])
            def traverse(i,parent):
                node=blob['nodes'][i]
                name=node['name']
                assert not any(token in node for token in ('rotation','scale','matrix'))
                if 'mesh' not in node:
                    add(result['joints'],name,dict(parent=parent,t=node.get('translation',[0,0,0])))
                else:
                    assert not node.get('translation') and not node.get('children')
                    e=node['extras']
                    obj=blob['meshes'][node['mesh']]
                    assert len(obj['primitives'])==1
                    p=obj['primitives'][0]
                    k=p['material']
                    mat=blob['materials'][k]
                    base=material(k)
                    alt=base
                    for r in p.get('extensions',{}).get('KHR_materials_variants',{}).get('mappings',[]):
                        if 1 in r['variants']:
                            alt=material(r['material'])
                    orm=mat['pbrMetallicRoughness']['metallicRoughnessTexture']['index']
                    assert mat['occlusionTexture']['index']==orm
                    kit=dict(textures=[base,alt,texid(mat['normalTexture']['index']),texid(orm),
                                      texid(mat['emissiveTexture']['index'])],
                             scale=mat['normalTexture'].get('scale',1), glow=mat['emissiveFactor'][0]*mat.get('extensions',{}).get('KHR_materials_emissive_strength',{}).get('emissiveStrength',1.))
                    add(result['mat'],e['atlas'],kit)
                    arrays=[array(p['attributes'][tag],n) for tag,n in
                            [('POSITION',3),('NORMAL',3),('TEXCOORD_0',2),('TANGENT',4)]]
                    count=len(arrays[0])
                    assert all(len(a)==count and np.isfinite(a).all()for a in arrays)
                    idx=array(p['indices'],1)
                    assert int(idx.max())<count and len(idx)%3==0
                    # Preserve all vertex attributes at the precision used by the exchange asset.
                    raw=b''.join(a.astype('<f4',copy=False).tobytes() for a in arrays)+idx.astype('<u4').tobytes()
                    info=dict(parent=parent,role=e['Assembly'],detail=e['Accessory'],atlas=e['atlas'],
                              label=e['Name_ZH'],n=count,ix=len(idx),data=packed(raw),
                              bounds=[arrays[0].min(axis=0).tolist(),arrays[0].max(axis=0).tolist()])
                    prior=result['meshes'].get(name)
                    if prior is None:
                        result['meshes'][name]=info
                    else:
                        # A loop tangent may be rounded differently after repeated exports.
                        # Reuse the first hull after proving the positions and UVs of every drawn corner.
                        for k in ('role','parent','label','atlas','detail','ix'):
                            assert prior[k]==info[k],(name,k)
                        buf=gzip.decompress(base64.b64decode(prior['data']))
                        cnt=prior['n']
                        ids=np.frombuffer(buf,'<u4',offset=48*cnt)
                        for a,size,byte in ((arrays[0],3,0),(arrays[2],2,24*cnt)):
                            orig=np.frombuffer(buf,'<f4',count=size*cnt,offset=byte).reshape(-1,size)
                            assert np.array_equal(a[idx.ravel()],orig[ids]),name
                for child in node.get('children',[]):
                    traverse(child,name)
            for node in blob['scenes'][blob['scene']]['nodes']:
                traverse(node,None)
    model=json.loads((build/'model.json').read_text('utf8'))
    assert len(result['meshes'])==model['meshes']
    assert sum(r['ix']//3 for r in result['meshes'].values())==model['tris']
    return result

def covered(points, reference):
    """Any vertex within 1e-5 on each axis shares a 2e-5 cell in one of 8 shifted grids."""
    def keys(vertices, shift):
        cells = np.floor(vertices * 50000. + shift).astype('<i4')
        return np.ascontiguousarray(cells).view('V12').ravel()
    for corner in range(8):
        offset = [(corner >> axis & 1) * .5 for axis in range(3)]
        points = points[~np.isin(keys(points, offset), keys(reference, offset))]
        if not len(points):
            return True
    return False


def lifted_pose(model):
    """Translate + rotate around the same anchors used in the browser (glTF coordinates)."""
    h,c,p=[np.array(model['joints'][key]['t'],float) for key in ('Hopper','Cylinder','Piston')]
    def turn(a):
        s,c=np.sin(a),np.cos(a)
        return np.array([[c,-s,0],[s,c,0],[0,0,1]])
    q=turn(np.radians(model['tilt']))
    start=h+p-c
    end=h+q@p-c
    ram=turn(np.arctan2(end[1],end[0])-np.arctan2(start[1],start[0]))
    return {'Hopper':(h,q,h),'Cylinder':(c,ram,c),'Piston':(h+p,ram,h+q@p)}

def check_audit(model, build, unit):
    """Match part identity, layer, face counts and rest positions before combining two exports.

    Welding seams and splitting a planar quad on its other diagonal may change the order
    and multiplicity of vertices. Check the position sets in both directions.
    """
    spec = sweep.PROFILES[unit]
    poses=lifted_pose(model) if unit=='raised' else {}
    for layer in sweep.LAYERS:
        folder = build / layer
        inventory = json.loads((folder / 'stats.json').read_text('utf8'))
        pending = {name for name, mesh in model['meshes'].items() if layer == 'full' or not mesh['detail']}
        for role, part in spec['parts'].items():
            source = np.fromfile(folder / (spec['mesh'] + '_' + part + '.bin'), '<f4').reshape(-1, 3)
            offset = 0
            for name, count, *_ in inventory[role]['mesh']:
                pending.remove(name)
                row = model['meshes'][name]
                if row['role'] != role or row['ix'] != count * 3:
                    raise ValueError('Mismatched sweep assembly for ' + name)
                raw = gzip.decompress(base64.b64decode(row['data']))
                pos = np.frombuffer(raw, '<f4', count=3*row['n']).reshape(-1, 3)
                indices = np.frombuffer(raw, '<u4', offset=48*row['n'])
                world = pos[np.unique(indices)].astype(float)
                parent = row['parent']
                while parent:
                    joint = model['joints'][parent]
                    world += joint['t']
                    parent = joint['parent']
                if row['parent'] in poses:
                    rest,rotation,pivot=poses[row['parent']]
                    world=(world-rest)@rotation.T+pivot
                xyz = world[:, [0, 2, 1]] * [1, -1, 1]
                audit = source[offset:offset+3*count].astype(float)
                offset += 3 * count
                if not covered(xyz, audit) or not covered(audit, xyz):
                    raise ValueError('Mismatched audited positions for ' + name)
            if offset != len(source):
                raise ValueError('Unmatched triangles in ' + part)
        if pending:
            raise ValueError('Unaudited meshes: ' + ', '.join(sorted(pending)))


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for unit in PROJECTS:
        p.add_argument('--'+unit,type=Path)
    p.add_argument('--out',type=Path,required=True)
    p.add_argument('--cache',type=Path,help='Optional dedicated temporary directory for this pair of builds')
    p.add_argument('--refresh',action='store_true')
    args=p.parse_args()
    if not any(getattr(args,unit) for unit in PROJECTS):
        p.error('Select at least one build')
    if args.out.suffix!='.html' or args.out.resolve().is_relative_to(HERE):
        p.error('Use an HTML file outside this directory')
    if args.out.exists():
        with args.out.open('rb') as prior:
            if b'NEX / VXL' not in prior.read(1250):
                p.error('The selected HTML does not belong to the Workshop.')
    data={}
    sweeps={}
    for unit in PROJECTS:
        build=getattr(args,unit)
        if not build:
            continue
        sweeps[unit]=sweep.data(build, unit)
        if unit=='miner':
            sweeps['raised']=sweep.data(build,'raised')
        path=None
        if args.cache:
            args.cache.mkdir(parents=True,exist_ok=True)
            c=json.loads((build/'config.json').read_text('utf8'))
            code=hashlib.sha256(Path(__file__).read_bytes())
            code.update((build/'config.json').read_bytes())
            if unit=='miner':
                code.update((HERE.parent/'miner/design.py').read_bytes())
            for _,_,source,pal in reference_parts(build,unit):
                code.update(pal.tobytes())
                code.update(json.dumps(source,sort_keys=True).encode())
                code.update(Path(source['vxl']).read_bytes())
            for q in sorted(list(build.glob('VXL_*.bin'))+[Path(c['O'])/(n+'_1K.glb') for n in models(unit,c)]):
                code.update(q.read_bytes())
            code.update((build/'model.json').read_bytes())
            path=args.cache/(unit+'_'+code.hexdigest()[:24]+'.json')
        if path and path.exists() and not args.refresh:
            payload=path.read_text('utf8')
        else:
            payload=json.dumps(project(build,unit),ensure_ascii=False,separators=(',',':')).replace('<',r'\u003c')
            if path:
                path.write_text(payload,'utf8')
        if sweeps[unit]:
            check_audit(json.loads(payload), build, unit)
        if unit=='miner' and sweeps['raised']:
            check_audit(json.loads(payload),build,'raised')
        data[unit]=payload
    html=(HERE/'page.html').read_text('utf8')
    for name in ('review.css','matrix.js','render.js','angles.js','controls.js'):
        html=html.replace('/*'+name+'*/',(HERE/name).read_text('utf8'))
    assert html.count('<!--angles-->')==1
    html=html.replace('<!--angles-->',json.dumps(sweeps, separators=(',',':')))
    assert html.count('<!--assets-->')==1
    html=html.replace('<!--assets-->','{'+','.join(json.dumps(k)+':'+v for k,v in data.items())+'}')
    args.out.parent.mkdir(exist_ok=True,parents=True)
    args.out.write_text(html,'utf8',newline='\n')
    print(args.out,args.out.stat().st_size)

if __name__=='__main__':
    main()
