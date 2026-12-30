"""Read rest frames and palette indices. No edits to original files."""
from pathlib import Path
from inspect_vxl import inventory
from hashlib import sha256
import numpy as np,json
def prepare(job,names,output,registration=None):
    asset=Path(job['asset'])
    palette=asset/'cache/unittem.pal'
    fs=[(asset/'local'/(n+'.vxl'),asset/'local'/(n+'.hva')) for n in names]
    result,code=inventory(fs,palette,6)
    if code not in [0,1]:raise ValueError(result.get('review'))
    for f,(v,h) in zip(result['files'],fs):
        f['vxl_sha256']=sha256(v.read_bytes()).hexdigest()
        f['hva_sha256']=sha256(h.read_bytes()).hexdigest()
        s=f['sections'][0]
        pose=np.array(f['pose']['first_frame_raw_3x4'][0]).reshape(3,4)
        rest=np.array(s['raw_transform_3x4']).reshape(3,4)
        if len(f['sections'])!=1 or f['pose']['frame_count']!=1 or not np.allclose(pose[:,:3],np.eye(3)):
            raise ValueError(f'New pose or multiple sections in {v.name}. Recheck assembly.')
        if registration is not None:
            f['legacy_origin']=registration(f,rest,pose,s)
            continue
        if not (np.allclose(rest[:,:3],pose[:,:3]) and np.allclose(rest[:,3],pose[:,3]*s['raw_scale'])):
            raise ValueError(f'Changed rest translation in {v.name}. Inspect binding before rebuild.')
        f['legacy_origin']=(np.array(s['bounds'][0])+pose[:,3]*s['raw_scale']).tolist()
    result['unittem_sha256']=sha256(palette.read_bytes()).hexdigest()
    meta=Path(job['O'])/'History'/output
    meta.parent.mkdir(exist_ok=True,parents=True)
    meta.write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf8')
    return result
def voxel_shell(grid,meta):
    a=grid>=0
    tri=[]
    lo=np.array(meta['legacy_origin'])
    scale=np.array(meta['sections'][0]['step'])
    for k in range(3):
        for d in [-1,1]:
            sel=a&~np.roll(a,-d,k)
            edge=[slice(None)]*3
            edge[k]=-1 if d==1 else 0
            sel[tuple(edge)]=a[tuple(edge)]
            xyz=np.argwhere(sel)
            if d==1:xyz[:,k]+=1
            u,v=np.eye(3)[[(k+1)%3,(k+2)%3]]
            tri.extend([np.stack([xyz,xyz+u,xyz+u+v],1),np.stack([xyz,xyz+u+v,xyz+v],1)])
    return (np.concatenate(tri,0)*scale+lo).astype('f')
