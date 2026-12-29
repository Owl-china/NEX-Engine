import numpy as np,math,bpy,sys
from mathutils import Vector
from config import *
def look(o,p):
    o.rotation_euler=(Vector(p)-o.location).to_track_quat('-Z','Y').to_euler()
def setup(scene):
    s=scene
    s.render.engine='CYCLES'
    prefs=bpy.context.preferences.addons['cycles'].preferences
    try:
        prefs.compute_device_type='HIP';dev=prefs.get_devices_for_type('HIP')
        if any(d.type=='HIP' for d in dev):
            for d in dev:d.use=(d.type=='HIP')
            s.cycles.device='GPU'
    except:pass
    s.render.image_settings.file_format='PNG'
    s.render.image_settings.color_mode='RGB'
    s.cycles.samples=13
    s.cycles.max_bounces=4;s.cycles.diffuse_bounces=2;s.cycles.glossy_bounces=2
    s.cycles.use_denoising=True;s.cycles.use_adaptive_sampling=True
    s.cycles.adaptive_threshold=.026
    s.render.resolution_percentage=100
    s.render.use_persistent_data=True
    s.view_settings.view_transform='AgX'
    s.view_settings.look='AgX - Medium High Contrast'
    s.view_settings.exposure=.3
    s.world=bpy.data.worlds.new('Range | ambient')
    s.world.use_nodes=True
    bg=s.world.node_tree.nodes['Background']
    bg.inputs[0].default_value=(.639,.761,1.,1.)
    bg.inputs[1].default_value=.425
    cam=bpy.data.cameras.new('Workshop / Camera')
    ob=bpy.data.objects.new('Workshop / Camera',cam);s.collection.objects.link(ob)
    ob.data.clip_start=.12;ob.data.clip_end=3000
    s.camera=ob
def light(key,p,target,w,size,rgb,y=0,kind='AREA'):
    data=bpy.data.lights.new(key,kind);data.energy=w;data.color=rgb
    if kind=='AREA':
        if y:data.shape='RECTANGLE';data.size_y=y
        else:data.shape='DISK'
        data.size=size
    if kind=='SUN':data.angle=math.radians(size)
    obj=bpy.data.objects.new(key,data);obj.location=p;look(obj,target)
    bpy.context.scene.collection.objects.link(obj)
    return obj
def studio(mode=0):
    q=(0,0,5)
    if mode==0:
        light('Soft north',(-4,-31,47),q,35900,34,(1.,.911,.819),21)
        light('Fill',(33,18,19),q,12200,26,(.795,.88,1))
        light('Edge',(-38,16,31),(-8,0,8),29500,32,(.93,.96,1),8)
        light('Sill',(42,-19,6),q,5460,20,(1.,.89,.784),7)
    else:
        light('Sun',(26,-31,33),q,3.11,4,(1.,.862,.714),kind='SUN')
        light('Sky',(-23,37,41),q,24100,42,(.76,.849,1))
        light('Wall',(-48,-21,23),q,9200,34,(1.,.923,.847))
def floor():
    bpy.ops.mesh.primitive_plane_add(size=2800,location=(0,0,-.16))
    o=bpy.context.object;o.name='Studio ground'
    m=bpy.data.materials.new('Slate');m.use_nodes=True
    p=m.node_tree.nodes['Principled BSDF']
    p.inputs['Base Color'].default_value=(.152,.161,.17,1.)
    p.inputs['Roughness'].default_value=.78
    o.data.materials.append(m)
    return o
# camera eye, pivot, full width in world units at pivot, lens
shots={
    'front':((.81,1,.499),(2.76,0,7.93),65.52,66),
    'rear':((-1,-.77,.673),(-4,0,7.86),65,69),
    'wheels':((.15,1,.136),(-5,11.8,4.13),42,100),
    'aft':((-.7,1,.91),(-16,8,9.977),21,87),
    'roof':((1,-.73,.646),(-2,-.55,15.4),24,78),
    'mantle':((.639,1,.353),(6,3,13.526),21,85),
    'nose':((1,.468,.388),(13,8.4,7.6),23,83),
    'high':((.75,-1,.935),(3,0,7.81),65,79),
    'side':((-.27,1,.253),(.3,0,8),64,79),
    'low':((1,.78,.227),(3,0,7.981),61,65),
    'arc':((.697,-1,.42),(.25,.44,8.801),66,67),
    'pivot':((.876,.696,.491),(10.64,2.06,12.599),16.6,82),
    'muzzle':((1,.547,.318),(28,-.4,12.7),12,85)
}
def shoot(view,path,w,h,samples=15,dof=0):
    s=bpy.context.scene;cam=s.camera
    direction,t,span,f=shots[view]
    cam.data.type='PERSP';cam.data.lens=f;cam.data.sensor_width=36
    dist=f*span/36;cam.location=Vector(t)+Vector(direction).normalized()*dist;look(cam,t)
    cam.data.dof.use_dof=dof>0;cam.data.dof.focus_distance=dist;cam.data.dof.aperture_fstop=max(.12,dof)
    s.cycles.samples=samples;s.render.resolution_x=w;s.render.resolution_y=h
    s.render.filepath=str(path)
    bpy.ops.render.render(write_still=True)
