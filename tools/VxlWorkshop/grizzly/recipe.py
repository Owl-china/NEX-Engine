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
    if job.get('edition') in ('mounted','air'):blender('mountcheck')
    if stop=='shape':return
    for atlas in ('Chassis','Running','Deck','Turret','Systems'):
        blender('ao',atlas)
        run(job,'surface',atlas)
    if stop=='maps':return
    blender('pbr','export','save')
    run(job,'delivery_glb')
    from variants import grizzly_id
    title=grizzly_id(job) if job.get('edition','legacy')!='legacy' else 'Grizzly_06'
    outfit=job.get('edition','legacy')
    if outfit in ('mounted','air'):
        def studio(width,samples,*args):
            blender('stage','v6','evening',str(width),str(samples),*args)
        main=['!quarter:Rear','!front:'+title,'save','blue']
        if outfit=='mounted':
            studio(3200,84,*main,'!quarter:Allied_Rear','!front:Allied')
            studio(2400,62,'!spring:Suspension','!spring2:Suspension_L','!service:Service',
                   '!axle:Rear_Axles','!eagle:Insignia','!arch:Arch','!bay:Bay','!both:Pair',
                   'yaw145_0','!both:Clearance','blue','yaw0_0','!eagle:Insignia_Blue')
        else:
            studio(3200,80,*main,'!front:Allied')
            studio(2160,56,'!spring:Suspension','!service:Service','!eagle:Insignia',
                   '!arch:Arch','!bay:Bay','!both:Pair','blue','!quarter:Allied_Rear')
    else:
        blender('stage','v6','evening','3200','84','!front:'+title,'save','blue','!front:'+title+'_Allied')
    if stop=='export':return
    blender('roundtrip')
    blender('meshcheck','final')
    blender('orthos')
    run(job,'check_maps')
