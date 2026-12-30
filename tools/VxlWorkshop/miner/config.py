from pathlib import Path
import sys,json,math
import numpy as np
from design import *
work=Path(__file__).resolve().parent
build=Path(sys.argv[sys.argv.index('--')+1])
cfg=json.loads((build/'config.json').read_text('utf8'))
out=Path(cfg['D']);tmp=Path(cfg['T']);pkg=Path(cfg['O'])
source=pkg/'History'/'CMIN_Inventory.json'
info=json.loads(source.read_text('utf8'))['files']
roles=('Hull',)
keys=('body',)
ATLASES=ATLAS
frames={'Hull':(np.array(info[0]['legacy_origin']),np.array(info[0]['sections'][0]['step']))}
def world(role,v):
    origin,step=frames[role]
    return np.asarray(v)*step+origin
def local(role,v):
    origin,step=frames[role]
    return (v-origin)/step
joints={'Hull':np.zeros(3),'Hopper':world('Hull',PIVOT),'Rotor':world('Hull',DRUM),
        'Cylinder':world('Hull',LOWER),'Piston':world('Hull',UPPER)}
from variants import miner_id
base_name=miner_id(cfg)
chrono=cfg.get('head')=='c062'
