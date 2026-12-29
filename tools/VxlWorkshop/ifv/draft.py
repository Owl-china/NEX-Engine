import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import bpy
from lighting import *
from colors import *
from framing import *
from mathutils import Matrix
args=sys.argv[sys.argv.index('--')+2:]
q=args.pop(0)
bpy.ops.wm.open_mainfile(filepath=str(build/(q+'.blend')))
s=bpy.context.scene;setup(s)
mats={}
for i,col in enumerate(colors):
    if 'blue' in args and i in allied:col=allied[i]
    m=bpy.data.materials.new('draft '+str(i));m.use_nodes=True
    p=m.node_tree.nodes['Principled BSDF']
    p.inputs['Base Color'].default_value=(*np.power(np.array(col)/255.,2.2),1.)
    p.inputs['Roughness'].default_value=.185 if i in [105,112,113,114,115,116] else .59
    p.inputs['Metallic'].default_value=.72 if i in (55,100,101) else .18
    mats[i]=m
for ob in s.objects:
    if ob.type!='MESH':continue
    me=ob.data
    ids=np.empty(len(me.polygons),np.int32);me.polygons.foreach_get('material_index',ids)
    a,b=np.unique(ids,return_inverse=True)
    for i in a:me.materials.append(mats[i])
    me.polygons.foreach_set('material_index',b.ravel().astype(np.int32))
studio()
if 'orthos' not in args:floor()
s.view_settings.exposure=.53
for v in args:
    if v in SCANS:
        for ob in s.objects:
            if ob.type=='MESH' and 'Assembly' in ob:
                ob.hide_render=roles.index(ob['Assembly']) not in select(v)
        if 'orthos' in args:
            s.render.film_transparent=True;s.render.image_settings.color_mode='RGBA'
            s.cycles.samples=6;s.cycles.max_bounces=2
            s.render.resolution_x=1500;s.render.resolution_y=1080
            for direction in range(3):
                A,p,span=layout(v,direction);cam=s.camera
                cam.data.type='ORTHO';cam.data.ortho_scale=float(span)
                cam.location=Vector(p+100*A[:,2]);cam.rotation_euler=Matrix(A.tolist()).to_euler()
                s.render.filepath=str(tmp/f'{q}_{v}{direction}.png')
                bpy.ops.render.render(write_still=True)
            continue
        from views import setup_shots
        setup_shots(v)
        for a in args:
            if a in shots:shoot(a,tmp/f'{q}_{v}_{a}.png',1420,1050,13)
