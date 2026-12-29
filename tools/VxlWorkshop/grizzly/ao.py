from occlusion import bake
def arrange(objects):
    objects['Turret'].location.z+=40
    objects['Barrel'].location.x+=32
def exclude(ob,part):
    return ob['Layer']=='Field kit' and ob['atlas']!=part
bake(arrange,exclude)
