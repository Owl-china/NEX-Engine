import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from lighting import *
from framing import *
from mathutils import Matrix
bpy.ops.wm.open_mainfile(filepath=str(build/'painted.blend'))
s=bpy.context.scene
setup(s);studio()
s.render.film_transparent=True;s.render.image_settings.color_mode='RGBA'
s.view_settings.exposure=.15;s.cycles.samples=11;s.cycles.max_bounces=3
s.render.resolution_x=1500;s.render.resolution_y=1080
for role in ['Vehicle',*roles]:
    for o in s.objects:
        if 'Assembly' in o:
            o.hide_render=role!='Vehicle' and o['Assembly']!=role
    for direction in range(3):
        A,p,span=layout(role,direction);cam=s.camera
        cam.data.type='ORTHO';cam.data.ortho_scale=float(span)
        cam.location=Vector(p+100*A[:,2]);cam.rotation_euler=Matrix(A.tolist()).to_euler()
        s.render.filepath=str(tmp/f'ortho_{role}{direction}.png')
        bpy.ops.render.render(write_still=True)
