from config import MODES
from occlusion import bake
def arrange(objects):
    for role in MODES:objects[role].location.z+=55
def exclude(ob,part):
    if ob['Assembly']!='Hull' and ob['Assembly']!=part:return True
    return part=='Axles' and ob['atlas']!='Axles'
bake(arrange,exclude)
