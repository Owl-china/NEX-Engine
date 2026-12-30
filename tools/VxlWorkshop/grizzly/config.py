from pathlib import Path
import sys,json
import numpy as np
work=Path(__file__).resolve().parent
build=Path(sys.argv[sys.argv.index('--')+1])
cfg=json.loads((build/'config.json').read_text('utf8'))
out=Path(cfg['D']);tmp=Path(cfg['T']);pkg=Path(cfg['O'])
source=pkg/'History'/'GTNK_Inventory.json'
info=json.loads(source.read_text('utf8'))['files']
roles=('Hull','Turret','Barrel')
keys=('body','tur','gun')
frames={role:(np.array(meta['legacy_origin']),np.array(meta['sections'][0]['step'])) for role,meta in zip(roles,info)}
g0,st=frames['Barrel']
joints={'Hull':np.zeros(3),'Turret':np.array([0,0,frames['Turret'][0][2]]),'Barrel':np.array([g0[0],0,g0[2]+st[2]*2])}
ATLASES=['Chassis','Running','Deck','Turret','Systems']
def world(role,v):
    a,s=frames[role]
    return v*s+a
def local(role,v):
    a,s=frames[role]
    return (v-a)/s

from variants import grizzly_id
edition=cfg.get('edition','legacy')
revised=edition!='legacy'
mounted=edition in ('mounted','air')
large=edition in ('drums','mounted')
fuel=large or edition=='fuel'
stem=grizzly_id(cfg)
