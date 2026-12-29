from config import *
from mesh_builder import build_model
from fixtures import controls
def define(root,newcol):
    asset=newcol('00   FV   /   Controls')
    pivot={}
    for role,parent in parents.items():
        pivot[role]=n=root(role,asset,pivot[parent] if parent else None)
        n.location=joints[role]-(joints[parent] if parent else 0)
        if role in roles:
            n['reference']=stems[roles.index(role)]+'.vxl + .hva'
            n['control']='World +X forward, +Z up' if not parent else 'Turret yaw / Z'
        else:n['control']='Steer / Z' if 'Steer' in role else 'Roll / Y' if 'Roll' in role else 'Hinge / Y'
        n['Module']=roleof(role)
        n.lock_location=(True,)*3 if parent else (False,)*3
        if parent:n.lock_rotation=(True,True,False) if role in roles or 'Steer' in role else (True,False,True)
    return pivot
def binding(label,role):
    return controls.get(label,role)
def weight(factor,name,d):
    if 'Side gate' in name and d==1:factor=1.57
    if 'Glass' in name or 'Cover' in name:factor=1.46
    return factor
def describe(scene,base):
    scene['paint']='RA2 unittem.pal | FV chassis 23 | team 16 to 31 | fixed lenses'
    base['guide']='Use one scene per turret. Positive X forward, positive Z up. Roll each tyre on local Y.'
    scene['revision']='FV   /   01'
build_model(define,binding,weight,describe,tuple(range(16,32)))
