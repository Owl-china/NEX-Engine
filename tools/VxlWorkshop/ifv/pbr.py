from config import *
from material_builder import finish
def describe(scene):
    scene['Team paint']='Hull and each turret have Allied_Blue. 0 charcoal / 1 blue.'
    scene['Variant']='IFV 01   |   FV, FVTUR, FVTUR1, FVTUR2, FVTUR3 + unittem.pal'
    scene['Articulation']='Rest +X, turret yaw around local Z, positive elevation about -Y. Wheel roll around Y and steering around Z.'
owner={'Body':'Hull',**{k:k for k in MODES}}
exports=[(tag,('Hull',role))for tag,role in zip(tags,MODES)]
finish('FV   /   Assembly   •   01',exports,(64,71,78),(48,91,156),roles,owner,describe)
