"""Yard rig and studio closeups. The user-facing scene opens on the actual reference state."""
from views import *
from config import *
import yard
args=sys.argv[sys.argv.index('--')+2:]
res,ss=int(args.pop(0)),int(args.pop(0))
bpy.ops.wm.open_mainfile(filepath=str(build/'painted.blend'))
s=bpy.context.scene
rig=bpy.data.collections.new('07   Lighting   /   摄影棚')
s.collection.children.link(rig)
before=set(s.objects)
setup(s);s.render.film_transparent=False
if 'soft' in args:
    args.remove('soft');studio();floor().location.z=-.047
    s.view_settings.exposure=.08
else:
    field,sun=yard.yard(s,rig)
    for node in bpy.data.materials['Dust in suspension'].node_tree.nodes:
        if node.type=='VOLUME_SCATTER':node.inputs['Density'].default_value=.00125
    light('North',(-18,-25,62),(0,0,12),33000,43,(.76,.849,1),27)
    light('Rear rim',(-32,41,49),(0,0,13),26300,35,(.93,.963,1.),15)
    light('Facade',(46,28,21),(0,0,12),11600,28,(1.,.89,.743),11)
    light('Canopy strip',(43,-26,41),(14,0,16),7270,37,(.824,.911,1),4)
    s.world.node_tree.nodes['Background'].inputs['Strength'].default_value=.491
    sun.data.energy=5.28
    sun.rotation_euler=Vector((-.73,-.273,.953)).to_track_quat('Z','Y').to_euler()
    s.view_settings.exposure=-.164
    if 'rim' in args:
        args.remove('rim')
        sun.rotation_euler=Vector((.781,.198,.741)).to_track_quat('Z','Y').to_euler()
        sun.data.energy=6.21
        s.view_settings.exposure=-.222
    if 'sun' in args:
        args.remove('sun')
        sun.rotation_euler=Vector((.645,-.491,1.031)).to_track_quat('Z','Y').to_euler()
        sun.data.energy=4.705
if chrono:
    import corona
    corona.install(s)
for ob in s.objects:
    if ob not in before and (ob.type in ('LIGHT','CAMERA') or ob.name=='Studio ground') and rig not in ob.users_collection:
        for co in list(ob.users_collection):co.objects.unlink(ob)
        rig.objects.link(ob)
def control(k,value):
    root=bpy.data.objects['Hull'];root[k]=float(value);root.update_tag()
    bpy.context.view_layer.update()
def save():
    for k in ('Unload','Allied_Blue','Cutter_deg'):control(k,0)
    s.render.resolution_x=3200;s.render.resolution_y=2000;s.cycles.samples=96
    s.render.filepath=str(out/'Chrono_Miner_ReRender.png')
    bpy.context.preferences.filepaths.save_version=0
    bpy.context.preferences.filepaths.file_preview_type='NONE'
    bpy.ops.object.select_all(action='DESELECT')
    ob=bpy.data.objects['Hull'];ob.select_set(True);bpy.context.view_layer.objects.active=ob
    for area in bpy.context.screen.areas:
        if area.type=='VIEW_3D':
            sp=area.spaces.active;v=sp.region_3d
            sp.overlay.show_overlays=False;v.view_distance=69;v.view_location=(.8,0,14.1)
            v.view_rotation=s.camera.rotation_euler.to_quaternion();v.view_perspective='PERSP'
            sp.shading.type='SOLID';sp.shading.color_type='TEXTURE';sp.shading.light='STUDIO'
        if area.type=='PROPERTIES':area.spaces.active.context='OBJECT'
    for col in bpy.data.collections:
        if col.name.startswith(('07   Lighting','04  /  PROVING GROUND')):col.hide_viewport=True
    bpy.ops.wm.save_as_mainfile(filepath=str(pkg/(base_name+'.blend')),compress=True,relative_remap=False)
for arg in args:
    if arg in ('blue','black'):control('Allied_Blue',1 if arg=='blue' else 0)
    elif arg in ('tip','rest'):control('Unload',1 if arg=='tip' else 0)
    elif arg.startswith('set_'):control('Unload',float(arg[4:]))
    elif arg.startswith('roll_'):control('Cutter_deg',float(arg[5:]))
    elif arg=='save':save()
    else:
        key=arg.lstrip('!');view=key.split(':')[0];name=key.split(':')[-1]
        shoot(view,(out if arg[0]=='!' else tmp)/(name+'.png'),res,round(res/1.6),ss,.67 if shots[view][2]>40 else 1.46)
