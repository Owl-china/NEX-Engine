"""Match independently built vehicles without depending on Blender face order."""
from pathlib import Path
import argparse, json, hashlib
import numpy as np
from sweep import PROFILES,LAYERS

def read(path):
    return json.loads(path.read_text('utf8'))

def oriented(triangles):
    # Rotate each triangle to the lowest corner. Never reflect it or collapse duplicates.
    v=triangles.view('<u4').reshape(-1,3,3)
    ids=np.lexsort(v.transpose(2,0,1),axis=-1)[:,0]
    order=(ids[:,None]+np.arange(3))%3
    canonical=np.ascontiguousarray(v[np.arange(len(ids))[:,None],order])
    return np.sort(canonical.reshape(-1,9).view('V36').ravel())

def part_hash(path,parts):
    h=hashlib.sha256()
    tri=np.fromfile(path,dtype='<f4').reshape(-1,3,3)
    if not np.isfinite(tri).all():
        raise ValueError('Invalid triangle in '+str(path))
    offset=0
    for name,count,*_ in parts:
        h.update(json.dumps([name,count],separators=(',',':')).encode())
        h.update(oriented(tri[offset:offset+count]).tobytes())
        offset+=count
    if offset!=len(tri):
        raise ValueError('Triangle inventory differs in '+str(path))
    return h.hexdigest()

def check(a,b):
    left,right=(read(m/'config.json')for m in (a,b))
    unit=left['unit']
    version=left.get('edition','legacy')
    if (unit,version)!=(right['unit'],right.get('edition','legacy')):
        raise ValueError('Compare matching builds only.')
    if a.resolve()==b.resolve():
        raise ValueError('Choose an independent build for verification.')
    if left.get('head','glass')!=right.get('head','glass'):
        raise ValueError('Different front modules.')
    profiles=(unit,'raised') if unit=='miner' else (unit,)
    data={'unit':unit,'edition':version,'oriented_mesh_sha256':{},'records':[]}
    def same(label):
        if read(a/label)!=read(b/label):
            raise ValueError('Mismatch in '+label)
        data['records'].append(label)
    for layer in LAYERS:
        same(layer+'/stats.json')
        stats=read(a/layer/'stats.json')
        for family in profiles:
            spec=PROFILES[family]
            for role,key in spec['parts'].items():
                ref=layer+'/VXL_'+key+'.bin'
                if (a/ref).read_bytes()!=(b/ref).read_bytes():
                    raise ValueError('Mismatched reference '+ref)
                path=layer+'/'+spec['mesh']+'_'+key+'.bin'
                hashes=[part_hash(root/path,stats[role]['mesh'])for root in (a,b)]
                if hashes[0]!=hashes[1]:
                    raise ValueError('Geometry or winding differs in '+path)
                data['oriented_mesh_sha256'][path]=hashes[0]
    same('uv_layout.json')
    if unit in ('miner','grizzly'):
        same('motion.json')
    if version in ('mounted','air'):
        same('contact.json')
    return data

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('first',type=Path)
    p.add_argument('second',type=Path)
    args=p.parse_args()
    print(json.dumps(check(args.first,args.second),indent=2))
