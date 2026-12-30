"""Material-ID proof for mounting and undercut inspection."""
from views import *
from colors import colors
from rig import stroke
bpy.ops.wm.open_mainfile(filepath=str(build/'draft.blend'))
s=bpy.context.scene;setup(s);studio(0)
ground=floor();ground.location.z=-.033
mats={}
def mat(i):
    if i not in mats:
        m=bpy.data.materials.new('ID %d'%i);m.use_nodes=True
        p=m.node_tree.nodes.get('Principled BSDF')
        c=[max(0.,(float(v)/255+.055)/1.055)**2.4 for v in colors[i]]
        p.inputs['Base Color'].default_value=(*c,1.)
        p.inputs['Metallic'].default_value=.636 if i in (55,100,101,144)else .253
        p.inputs['Roughness'].default_value=.193 if i in (140,141,144,105)else .46
        mats[i]=m
    return mats[i]
for ob in s.objects:
    if not ob.get('Assembly'):continue
    me=ob.data;val=np.empty(len(me.polygons),'i')
    me.polygons.foreach_get('material_index',val)
    ids,ii=np.unique(val,return_inverse=True)
    for i in ids:me.materials.append(mat(i))
    me.polygons.foreach_set('material_index',ii.astype('i'))
    me.update()
print('COLORS',list(map(int,mats)))
s.view_settings.exposure=.014
for v in sys.argv[sys.argv.index('--')+2:]:
    if v=='tip':
        tilt=44.;ang,_=stroke(tilt)
        for k,a in [('Hopper',tilt),('Cylinder',ang),('Piston',ang-tilt)]:
            bpy.data.objects[k].rotation_euler.y=-math.radians(a)
        bpy.context.view_layer.update()
    else:shoot(v,tmp/('Clay_'+v+'.png'),1280,800,16,0)
