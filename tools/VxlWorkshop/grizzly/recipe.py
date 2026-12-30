"""GTNK production steps. Only the raw asset family and the Blender pipeline are needed."""
from pathlib import Path
import json,numpy as np
from voxels import readsections
from inspect_vxl import inventory
from source_frames import prepare,voxel_shell

def produce(job,stop,run):
    res=prepare(job,['gtnk','gtnktur','gtnkbarl'],'GTNK_Inventory.json')
    root=Path(job['build'])
    for k,meta in zip(('body','tur','gun'),res['files']):
        g=next(readsections(Path(meta['vxl'])))[1]
        data=voxel_shell(g,meta)
        data.tofile(root/f'VXL_{k}.bin')
        print(k,len(data),'triangles')
    if stop=='source':return
    def blender(module,*args):run(job,module,*args,blender=True)
    blender('anchorage')
    blender('assemble','final')
    blender('meshcheck','geo')
    blender('motion','geometry')
    if stop=='shape':return
    for atlas in ('Chassis','Running','Deck','Turret','Systems'):
        blender('ao',atlas)
        run(job,'surface',atlas)
    if stop=='maps':return
    blender('pbr','export','save')
    run(job,'delivery_glb')
    blender('stage','v6','evening','3200','84','!front:Grizzly_06','save','blue','!front:Grizzly_06_Allied')
    if stop=='export':return
    blender('roundtrip')
    blender('meshcheck','final')
    blender('orthos')
