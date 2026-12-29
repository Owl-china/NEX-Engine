from config import *
from mesh_builder import build_model
def define(root,newcol):
    asset=newcol('00   GRIZZLY   /   GTNK')
    pivot={}
    for j,role in enumerate(roles):
        parent=None if j==0 else pivot[roles[j-1]]
        pivot[role]=n=root(role,asset,parent)
        n.location=joints[role]-(joints[roles[j-1]] if j else 0)
        n['reference']='gtnk'+['','tur','barl'][j]+'.vxl + .hva'
        n['control']=['Root, +X forward','Yaw / Z','Pitch / -Y'][j]
    return pivot
def binding(label,role):
    return role
def weight(factor,name,d):
    if 'Shield' in name and d==1:factor=1.57
    if 'Mantle' in name or 'Jacket' in name:factor=1.53
    return factor
def describe(scene,base):
    scene['paint']='RA2 unittem.pal | 23, 25 Hull | 23 Turret | non-remap Barrel'
    base['guide']='Move Hull. Rotate Turret about local Z and Barrel about local -Y.'
    scene['revision']='GTNK   /   06'
build_model(define,binding,weight,describe,(23,25),('Barrel',),'V5')
