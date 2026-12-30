from config import *
from mesh_builder import build_model
def define(root,newcol):
    master=newcol('00   CHRONO MINER   /   超时空矿车')
    piv={}
    for role,p in joints.items():
        owner='Hopper' if role=='Piston' else 'Hull' if role!='Hull' else None
        v=piv[role]=root(role,master,piv.get(owner))
        v.location=p-(joints[owner] if owner else 0)
        v['reference']='cmin.vxl + cmin.hva / cmon.vxl + cmon.hva'
    return piv
def binding(label,role):
    return {'Skip':'Hopper','Roll':'Rotor','Rod':'Piston','Lift':'Cylinder'}.get(label.split(' | ')[1],role)
def weight(factor,name,d):
    if any(k in name for k in ('Crest','Canopy','Cheek','Glass','End plates','Doors','Warning','Stripe')):factor*=1.38
    if 'Track | Pin' in name:factor*=.78
    return factor
def describe(scene,base):
    scene['revision']=base_name
    if chrono:scene['front']='C062 / GACSPH · stationary, deployed shell. Vehicle adaptation.'
    scene['registration']='Raw matrices recorded in History. Common lower tread plane. CMON validated separately.'
    scene['paint']='unittem.pal / CMIN painted bands 23, 26, 28 / lenses fixed'
    base['guide']='Move Hull. Hopper, Rotor and the two halves of the lift have individual axes.'
build_model(define,binding,weight,describe,(23,26,28))
