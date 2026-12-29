"""Original IFV. Modes are selected by TurretIndex, not by the number of files."""
from pathlib import Path
from source_frames import prepare,voxel_shell
from voxels import readsections
import numpy as np
NAMES=['fv','fvtur','fvtur1','fvtur2','fvtur3']
STEMS=('body','launcher','gun','repair','tech')
def prepare_ifv(job):
    root=Path(job['build'])
    data=prepare(job,NAMES,'FV_Inventory.json')
    for k,meta in zip(STEMS,data['files']):
        grid=next(readsections(Path(meta['vxl'])))[1]
        shell=voxel_shell(grid,meta)
        shell.tofile(root/f'VXL_{k}.bin')
        print(k,len(shell),'triangles')
    return data
def produce(job,stop,run):
    prepare_ifv(job)
    if stop=='source':return
    def blender(name,*args):run(job,name,*args,blender=True)
    blender('anchorage')
    blender('assemble','final')
    blender('meshcheck','geo')
    blender('motion','geometry')
    if stop=='shape':return
    for atlas in ('Body','Axles','Deck','Missile','Cannon','Recovery','Special'):
        blender('ao',atlas)
        run(job,'surface',atlas)
    if stop=='maps':return
    blender('pbr','export','save')
    run(job,'delivery_glb')
    blender('stage','evening','3200','84','!front:IFV_00','blue','!front:IFV_00_Blue','black','mode1','!front:IFV_01','mode2','!front:IFV_02','mode3','!front:IFV_03','save')
    if stop=='export':return
    blender('meshcheck','final')
    blender('roundtrip')
    blender('orthos')
