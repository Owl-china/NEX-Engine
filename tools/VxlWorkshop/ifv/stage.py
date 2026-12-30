from pathlib import Path
import bpy,sys,math
sys.path.insert(0,str(Path(__file__).resolve().parent))
from lighting import *
import yard
args=sys.argv[sys.argv.index('--')+2:]
from views import setup_shots,fit_view
bpy.ops.wm.open_mainfile(filepath=str(build/'painted.blend'))
s=bpy.context.scene
for im in bpy.data.images:
    if im.name.startswith(tuple(t+'_' for t in ATLASES)):
        assert tuple(im.size)==(4096,4096) and im.packed_file,im.name
def lighting(style):
    setup(s)
    s.render.film_transparent=False
    rig=bpy.data.collections.new('08   Lighting   /   摄影棚')
    s.collection.children.link(rig)
    before=set(s.objects)
    if style=='soft':
        studio(0);ground=floor();ground.location.z=-.005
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
    s.camera.name=s.camera.data.name="FV   /   Camera"
    return rig


def setteam(value=0):
    for k in roles:
        ob=bpy.data.objects[k];ob['Allied_Blue']=float(value);ob.update_tag()
    bpy.context.view_layer.update()
def variant(k):
    for o in s.objects:
        if o.type=='MESH' and 'Assembly' in o:
            o.hide_render=o['Assembly'] not in ['Hull',MODES[k] if k>=0 else 'Hull']
    setup_shots('FV'+str(k) if k>=0 else 'Hull')
def pose(yaw=0,elevation=0,steer=0,grab=0):
    for role in MODES:bpy.data.objects[role].rotation_euler.z=math.radians(yaw)
    for key in ('Pods.Pitch','Gimbal.Pitch'):bpy.data.objects[key].rotation_euler.y=math.radians(-elevation)
    for key in ('Steer.L1','Steer.R1'):bpy.data.objects[key].rotation_euler.z=math.radians(steer)
    for key in ['Jaw.Top','Jaw.Bottom']:bpy.data.objects[key].rotation_euler.y=math.radians(grab if key.endswith('Top') else -grab)
    bpy.context.view_layer.update()
def camera(cam,k,scene):
    setup_shots('FV'+str(k) if k>=0 else 'Hull')
    fit_view('front',scene)
    direction,t,span,f=shots['front']
    cam.data.type='PERSP';cam.data.lens=f;cam.data.sensor_width=36
    cam.location=Vector(t)+Vector(direction).normalized()*(f*span/36)
    look(cam,t)
    cam.data.dof.use_dof=False
def save():
    """Expose four working assemblies and the bare hull as separate scenes, sharing the same hull datablocks."""
    setteam(0);pose()
    groups={}
    for role,zh in zip(roles,titles):
        groups[role]=bpy.data.collections.new(role+'  /  '+zh)
    layers={};controls={}
    for o in list(s.objects):
        role=o.get('Assembly',o.get('Module'))
        if role not in roles:continue
        o.hide_render=False
        if o.type=='MESH':
            col=tuple(o.users_collection)[0]
            if col not in layers:
                groups[role].children.link(col);s.collection.children.unlink(col)
                layers[col]=role
        else:
            if role not in controls:
                controls[role]=bpy.data.collections.new(role+'  /  轴心')
                groups[role].children.link(controls[role])
            for col in list(o.users_collection):col.objects.unlink(o)
            controls[role].objects.link(o)
    for col in list(s.collection.children):
        if col.name.startswith('00   FV'):s.collection.children.unlink(col)
    for col in list(s.collection.children):
        if col.name.startswith(('08   Lighting','04  /  PROVING GROUND')):col.hide_viewport=True
        if col.name.startswith('04  /  PROVING GROUND'):col.name='09   Studio   /   场地'
    cam=s.camera
    for col in list(cam.users_collection):col.objects.unlink(cam)
    stage=list(s.collection.children)
    s.name='00   FV   /   '+titles[1]
    for k in [0,1,2,3,-1]:
        scene=s if k==0 else bpy.data.scenes.new(f'{k if k>=0 else 4:02}   FV   /   '+titles[k+1])
        if k!=0:
            scene.world=s.world
            for col in stage:scene.collection.children.link(col)
            scene.render.engine='CYCLES'
            scene.cycles.device=s.cycles.device
            scene.cycles.use_denoising=True;scene.cycles.max_bounces=4
            scene.cycles.diffuse_bounces=2;scene.cycles.glossy_bounces=2
            scene.cycles.adaptive_threshold=.02
            scene.view_settings.view_transform=s.view_settings.view_transform
            scene.view_settings.look=s.view_settings.look;scene.view_settings.exposure=s.view_settings.exposure
        scene.collection.children.link(groups['Hull'])
        if k>=0:scene.collection.children.link(groups[MODES[k]])
        view=cam if k==0 else bpy.data.objects.new('FV Camera '+str(k),cam.data.copy())
        scene.collection.objects.link(view);view.hide_viewport=True
        scene.camera=view;camera(view,k,scene)
        scene.render.resolution_x=3200;scene.render.resolution_y=2400;scene.render.resolution_percentage=100
        scene.render.image_settings.file_format='PNG'
        scene.render.filepath='//Renders/'+('IFV_'+tags[k] if k>=0 else 'IFV_Hull')+'_'
        scene.cycles.samples=84
        scene['Unit']='FV';scene['Mode']=k
        scene['Source']=stems[k+1]+'.vxl'
        scene['Team paint']='Select Hull or the turret root. Set Allied_Blue to 0 for charcoal or 1 for blue.'
    for o in bpy.data.objects:
        if o.type=='EMPTY' and o.get('Module') in roles:o.empty_display_size=.36
    bpy.ops.object.select_all(action='DESELECT')
    ob=bpy.data.objects['Hull'];ob.select_set(True);bpy.context.view_layer.objects.active=ob
    txt=bpy.data.texts.new('00   FV   /   使用说明')
    txt.write('多功能步兵车  /  FV 01\n\n用右上角场景菜单选择 00 导弹、01 机枪、02 维修、03 高科技、04 裸车。\n五个场景共用同一底盘。编辑车体会同步影响所有场景。\n选中 Hull 与上装根物体，在自定义属性中把 Allied_Blue 设为 0 或 1，切换炭黑与盟军蓝。\n所属色需要材质预览或渲染模式。所有 PBR 贴图及摄影棚环境图已内嵌。\n\n车头 +X，车顶 +Z。上装根绕 Z 旋转。发射舱 Pods.Pitch 和机枪 Gimbal.Pitch 绕负 Y 抬升。\n维修臂 Arm.Lower / Arm.Upper / Arm.Wrist 和两片 Jaw 分开。张合夹爪时，上爪绕 Y 为正，下爪取相反角度。\nRoll 各轮绕 Y，Steer 两前轮绕 Z。各轴为展示姿态控制，未接游戏逻辑。\n')
    for a in bpy.context.screen.areas:
        if a.type=='VIEW_3D':
            sp=a.spaces.active;sp.overlay.show_overlays=False;sp.clip_end=3000
            sp.region_3d.view_location=(0,0,16.14);sp.region_3d.view_distance=82.
            sp.region_3d.view_rotation=cam.rotation_euler.to_quaternion()
            sp.shading.type='SOLID';sp.shading.color_type='TEXTURE';sp.shading.light='STUDIO'
            sp.shading.show_cavity=True
    bpy.context.preferences.filepaths.save_version=0
    bpy.context.preferences.filepaths.file_preview_type='NONE'
    bpy.ops.wm.save_as_mainfile(filepath=str(pkg/'IFV_01.blend'),compress=True,relative_remap=False)
def run():
    style=args.pop(0);lighting(style)
    res=int(args.pop(0));samples=int(args.pop(0))
    mode=0;variant(0)
    ratio=.75
    for arg in args:
        if arg=='blue':setteam(1)
        elif arg=='black':setteam(0)
        elif arg.startswith('mode'):mode=int(arg[4:]);variant(mode)
        elif arg.startswith('yaw'):pose(*map(float,arg[3:].split('_')))
        elif arg.startswith('ratio'):ratio=float(arg[5:])
        elif arg=='save':save();return
        else:
            dest=out if arg.startswith('!') else tmp
            view=arg.lstrip('!')
            stem='form_'+str(mode)+'_'+style+'_'+view if ':' not in view else view.split(':')[1]
            view=view.split(':')[0]
            path=dest/(stem+'.png');path.parent.mkdir(parents=True,exist_ok=True)
            setup_shots('FV'+str(mode) if mode>=0 else 'Hull')
            fit_view(view,s,ratio)
            shoot(view,path,res,round(res*ratio),samples,.71 if shots[view][2]>30 else 1.44)
if __name__=='__main__':run()
