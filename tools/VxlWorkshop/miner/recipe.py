"""Chrono Miner. CMIN and CMON are alternative states of the same vehicle."""
from pathlib import Path
import json,numpy as np
from voxels import readsections
from source_frames import prepare,voxel_shell
from design import ATLAS
def grounded(f,rest,pose,sec):
    # Original CMIN has an identity VXL rest matrix but an offset HVA.
    # Preserve that measurement as metadata, solve the common stage explicitly.
    loaded=Path(f['vxl']).stem.lower()=='cmin'
    expected=[-.119197607,-1.92503905,-49.842804] if loaded else [0,0,0]
    if not np.allclose(rest,np.eye(4)[:3]) or not np.allclose(pose[:,3],expected,atol=.0001):
        raise ValueError('New rest frame. Inspect CMIN/CMON pivot and translation.')
    src=np.array(sec['bounds'][0])
    measured=src+pose[:,3]*sec['raw_scale']
    f['translated_origin']=measured.tolist()
    origin=np.array([*src[:2],0.])
    f['to_ground']=list(origin-measured)
    f['registration']='One rigid limb. Align lower track plane to Z=0 and use local VXL X/Y bounds in both states.'
    return origin.tolist()

def produce(job,stop,run):
    root=Path(job['build'])
    for title,stem in [('CMIN','body'),('CMON','raised')]:
        meta=prepare(job,[title.lower()],title+'_Inventory.json',grounded)['files'][0]
        vol=next(readsections(Path(meta['vxl'])))[1]
        if vol.shape!=((58,29,31) if stem=='body' else (60,29,34)):
            raise ValueError('Unknown vehicle size.')
        mask=np.unique(vol[(vol>=16)&(vol<32)])
        if not set(mask).issubset({23,25,26,27,28}):raise ValueError('Check the recolour bands')
        if stem=='body' and set(mask)!={23,26,28}:raise ValueError('Check CMIN colours')
        voxel_shell(vol,meta).tofile(root/f'VXL_{stem}.bin')
    if stop=='source':return
    def blender(module,*args):run(job,module,*args,blender=True)
    blender('assemble','final')
    blender('meshcheck','geo')
    blender('rig_audit')
    if job.get('head')=='c062':blender('headfit')
    if stop=='shape':return
    for atlas in ATLAS:
        blender('ao',atlas)
        run(job,'surface',atlas)
    if stop=='maps':return
    blender('pbr','export','save')
    run(job,'delivery_glb')
    if job.get('head')=='c062':
        blender('stage','3200','78','rim','!drive:Chrono_Miner','save','!headon:Front_Shell',
                '!shield:Chronosphere','!front:Front','blue','!drive:Allied','tip','!rear:Unload_Blue')
        blender('stage','2240','60','rim','!bearing:Nodes','!head:Pickup','tip','!tipview:Unload')
    else:
        blender('stage','3328','86','rim','!drive:Chrono_Miner','save','!front:Front','blue',
                '!drive:Allied','tip','!rear:Discharge_Blue')
        blender('stage','2960','78','!quarter:Rear','!high:Overhead','tip','!tipview:Discharge','!rear:Tip_Rear')
        blender('stage','2224','62','rim','!drill:Drum','!hub:Ring','!tracks:Tracks',
                '!ram:Lift','!detail:Badge','!bed:Hopper','!head:Cab','tip','!ram:Lift_Raised')
    if stop=='export':return
    blender('roundtrip')
    blender('meshcheck','final')
    blender('orthos')
    run(job,'check_maps')
