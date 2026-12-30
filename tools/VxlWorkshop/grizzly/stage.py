from pathlib import Path
import bpy,sys,math
sys.path.insert(0,str(Path(__file__).resolve().parent))
from lighting import *
import yard
from config import stem
shots.update({
    'spring':((-.777,1,.214),(-17.338,-6.681,4.603),12.511,92),
    'spring2':((-.823,-1,.228),(-17.419,6.21,4.635),12.24,91),
    'axle':((-1,.527,.179),(-17.712,-6.176,4.909),18.664,94),
    'service':((-.838,.815,.38),(-17.258,-6.947,6.003),16.741,93),
    'eagle':((.14,-1,.116),(-7.966,-6.113,13.309),7.914,114),
    'eagleL':((.04,1,.078),(-7.966,5.221,13.309),8.091,114),
    'arch':((-.48,1,.244),(-17.242,11.793,6.121),19.413,102),
    'archL':((-.34,-1,.252),(-17.962,-11.991,5.831),19.662,99),
    'bay':((-.496,1,.741),(-17.553,9.657,9.304),19.271,91),
    'both':((-1,.311,1.044),(-13.998,0,8.412),40.812,89),
    'quarter':((-.93,.88,.451),(-3.53,.193,8.09),58.593,79),
    'broadside':((-.095,1,.188),(2.789,0,8.337),64.337,96),
})
args=sys.argv[sys.argv.index('--')+2:]
base=args.pop(0)
legacy=False
if base!='v6':raise ValueError('Use v6 for the production render')
bpy.ops.wm.open_mainfile(filepath=str(build/'painted.blend'))
s=bpy.context.scene
for im in bpy.data.images:
    if im.name.startswith(tuple(t+'_' for t in ATLASES)):
        assert tuple(im.size)==(4096,4096) and im.packed_file,im.name
def lighting(style):
    setup(s)
    s.render.film_transparent=False
    rig=bpy.data.collections.new('07   Lighting   /   摄影棚')
    s.collection.children.link(rig)
    before=set(s.objects)
    if style=='soft':
        studio(0);ground=floor();ground.location.z=-.026
        s.view_settings.exposure=.02
    else:
        field,sun=yard.yard(s,rig)
        light('North wall',(33,-21,57),(0,0,6),29100,45,(.73,.849,1),27)
        light('Rim',(-19,42,42),(0,0,4),19800,35,(.93,.963,1.),25)
        light('Yard',(46,29,15),(0,0,6),9520,30,(.987,.865,.746),12)
        s.world.node_tree.nodes['Background'].inputs['Strength'].default_value=.527
        sun.data.energy=4.63
        sun.rotation_euler=Vector((.435,-.794,1.12)).to_track_quat('Z','Y').to_euler()
        s.view_settings.exposure=-.215
        if style=='evening':
            sun.rotation_euler=Vector((-.782,.183,.765)).to_track_quat('Z','Y').to_euler()
            sun.data.energy=5.62
            s.world.node_tree.nodes['Background'].inputs['Strength'].default_value=.449
            s.view_settings.exposure=-.007
    for ob in s.objects:
        if (ob not in before and ob.type=='LIGHT' or ob==s.camera or ob.name=='Studio ground') and rig not in ob.users_collection:
            for co in list(ob.users_collection):co.objects.unlink(ob)
            rig.objects.link(ob)
    return rig
def setteam(value=0):
    if not legacy:
        for k in ('Hull','Turret'):
            ob=bpy.data.objects[k];ob['Allied_Blue']=float(value);ob.update_tag()
        bpy.context.view_layer.update()
def pose(yaw=0,elevation=0):
    if legacy:return
    bpy.data.objects['Turret'].rotation_euler.z=math.radians(yaw)
    bpy.data.objects['Barrel'].rotation_euler.y=math.radians(-elevation)
    bpy.context.view_layer.update()
def save():
    setteam(0);pose()
    s.render.resolution_x=3200;s.render.resolution_y=2000;s.cycles.samples=96
    s.render.filepath=str(out/(stem+'_ReRender.png'))
    bpy.context.preferences.filepaths.save_version=0
    bpy.context.preferences.filepaths.file_preview_type='NONE'
    bpy.ops.object.select_all(action='DESELECT')
    ob=bpy.data.objects['Hull'];ob.select_set(True);bpy.context.view_layer.objects.active=ob
    for a in bpy.context.screen.areas:
        if a.type=='VIEW_3D':
            sp=a.spaces.active;v=sp.region_3d
            sp.overlay.show_overlays=False;v.view_distance=57;v.view_location=(2.1,0,8.2)
            v.view_rotation=s.camera.rotation_euler.to_quaternion()
            sp.shading.type='SOLID';sp.shading.color_type='TEXTURE';sp.shading.light='STUDIO'
            for col in bpy.data.collections:
                if col.name.startswith(('07   Lighting','04  /  PROVING GROUND')):col.hide_viewport=True
    bpy.ops.wm.save_as_mainfile(filepath=str(pkg/(stem+'.blend')),compress=True,relative_remap=False)
def run():
    style=args.pop(0);rig=lighting(style)
    res=int(args.pop(0));samples=int(args.pop(0))
    tag=base+'_'+style
    for arg in args:
        if arg=='blue':setteam(1);tag=base+'_'+style+'_blue'
        elif arg=='black':setteam(0);tag=base+'_'+style
        elif arg.startswith('yaw'):
            yaw,tilt=map(float,arg[3:].split('_'));pose(yaw,tilt)
        elif arg=='save':save()
        else:
            dest=out if arg.startswith('!') else tmp
            view=arg.lstrip('!')
            stem=tag+'_'+view if ':' not in view else view.split(':')[1]
            view=view.split(':')[0]
            shoot(view,dest/(stem+'.png'),res,round(res/1.6),samples,.57 if shots[view][2]>30 else 1.061)
if __name__=='__main__':run()
