"""IFV assembly space. World units remain the original VXL bounds; +X forward, +Z up."""
from pathlib import Path
import sys,json
import numpy as np
work=Path(__file__).resolve().parent
build=Path(sys.argv[sys.argv.index('--')+1])
cfg=json.loads((build/'config.json').read_text('utf8'))
out=Path(cfg['D']);tmp=Path(cfg['T']);pkg=Path(cfg['O'])
source=pkg/'History'/'FV_Inventory.json'
info=json.loads(source.read_text('utf8'))['files']
roles=('Hull','Missile','Cannon','Recovery','Special')
keys=('body','launcher','gun','repair','tech')
titles=('六轮底盘','导弹发射架','机枪塔','维修臂','高科技塔')
stems=['fv','fvtur','fvtur1','fvtur2','fvtur3']
frames={role:(np.array(meta['legacy_origin']),np.array(meta['sections'][0]['step'])) for role,meta in zip(roles,info)}
MODES=roles[1:]; tags=('00_Missile','01_Gun','02_Repair','03_Tech')
RACE=17.58
AXLES=(11.22,-3.95,-14.83)
WHEELY=12.73;WHEELZ=4.76
PIVOT=np.array([.49,0,27.083])
GUN=np.array([7.11,0,21.537])
SHOULDER=np.array([-2.632,0,20.033]);ELBOW=np.array([-13.208,0,32.079]);HAND=np.array([4.54,0,35.53]);FORKS=np.array([5.28,0,35.931])
ATLASES=['Body','Axles','Deck',*MODES]
joints={n:np.array([0.,0.,RACE]) for n in MODES};joints['Hull']=np.zeros(3)
parents={'Hull':None,**{n:'Hull' for n in MODES}}
def joint(n,p,c):
    joints[n]=np.array(c,dtype=float);parents[n]=p
def idwheel(i,s):return ('L' if s>0 else 'R')+str(i+1)
for i,x in enumerate(AXLES):
    for s in [-1,1]:
        k=idwheel(i,s);a='Hull'
        if i==0:
            a='Steer.'+k
            joint(a,'Hull',(x,s*11.81,WHEELZ))
        joint('Roll.'+k,a,(x,s*WHEELY,WHEELZ))
joint('Pods.Pitch','Missile',PIVOT)
joint('Gimbal.Pitch','Cannon',GUN)
joint('Arm.Lower','Recovery',SHOULDER)
joint('Arm.Upper','Arm.Lower',ELBOW)
joint('Arm.Wrist','Arm.Upper',HAND)
for h in [-1,1]:joint('Jaw.'+('Top' if h>0 else 'Bottom'),'Arm.Wrist',FORKS+[0,0,h*1.4])
def roleof(key):
    while key not in roles:key=parents[key]
    return key
def world(role,v):return np.asarray(v,dtype=float)
def local(role,v):return np.asarray(v,dtype=float)
