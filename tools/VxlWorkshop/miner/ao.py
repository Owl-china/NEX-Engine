from occlusion import bake
def arrange(objects):
    # Remove transient contact shadows where the container changes elevation.
    objects['Hopper'].location.z+=45.
    objects['Rotor'].location.x+=28.
def exclude(ob,part):return False
bake(arrange,exclude)
