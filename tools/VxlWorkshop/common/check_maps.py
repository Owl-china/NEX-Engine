"""Audit the exported texture set. No Blender session is required."""
from config import ATLASES,build,out,pkg
from PIL import Image
from pathlib import Path
import csv,json
import numpy as np


def verify_atlas(root,part,info):
    side=info['size']
    def read(channel):
        file=root/(part+'_'+channel+'.png')
        with Image.open(file) as im:
            if im.size!=(side,side):
                raise ValueError('Mismatched dimensions in '+file.name)
            return np.asarray(im)
    base=read('BaseColor')
    mask=read('TeamMask')
    if base.shape!=(side,side,3) or mask.shape!=(side,side):
        raise ValueError('Expected an RGB base and a single-channel remap mask')
    changed=leaks=0
    if mask.any():
        blue=read('Blue_BaseColor')
        diff=np.any(blue!=base,axis=-1)
        changed=int(np.count_nonzero(diff))
        leaks=int(np.count_nonzero(diff & (mask==0)))
        if leaks or not changed:
            raise ValueError('Unexpected paint outside the mask or no effective remap in '+part)
    elif (root/(part+'_Blue_BaseColor.png')).exists():
        raise ValueError('Variant supplied for a fixed material in '+part)
    orm=read('ORM')
    for k,channel in enumerate(['AO','Roughness','Metallic']):
        if not np.array_equal(orm[:,:,k],read(channel)):
            raise ValueError(f'{part} {channel} mismatch')
    if read('Emission').shape!=base.shape:
        raise ValueError('Expected an RGB emission map')
    normal=read('NormalGL')
    if normal.shape!=base.shape or normal[:,:,2].min()<127:
        raise ValueError('Unexpected tangent map for '+part)
    return [part,side,info['charts'],round(info['texels_per_unit'],4),
            int(np.count_nonzero(mask)),changed,leaks,info['corner_uv_sha256']]


def run():
    layout=json.loads((build/'uv_layout.json').read_text('utf8'))
    if set(layout)!=set(ATLASES):
        raise ValueError('Unexpected list of texture atlases')
    rows=[verify_atlas(out/'Textures',part,layout[part]) for part in ATLASES]
    folder=pkg/'Audit'
    folder.mkdir(exist_ok=True)
    with (folder/'TextureChecks.csv').open('w',newline='',encoding='utf-8-sig') as stream:
        report=csv.writer(stream)
        report.writerow(['图集','边长','UV 岛','基础纹素密度','遮罩像素','换色像素','遮罩外误染','角点与 UV 的 SHA256'])
        report.writerows(rows)
    print('Verified masks, ORM and normals for',len(rows),'atlases')


if __name__=='__main__':
    run()
