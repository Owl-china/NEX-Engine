from pathlib import Path
import bpy,sys,time,numpy as np
W=Path(__file__).resolve().parent
sys.path.insert(0,str(W))
from config import tmp as T,build
def bake(arrange,exclude):
    bpy.ops.wm.open_mainfile(filepath=str(build/'geometry.blend'))
    s=bpy.context.scene
    s.render.engine='CYCLES'
    if 'cpu' not in sys.argv:
        prefs=bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type='HIP'
        dev=prefs.get_devices_for_type('HIP')
        if any(d.type=='HIP' for d in dev):
            for d in dev:d.use=(d.type=='HIP')
            s.cycles.device='GPU'
    s.cycles.samples=5
    T.mkdir(parents=True,exist_ok=True)
    s.cycles.use_adaptive_sampling=False
    s.cycles.use_denoising=False
    s.render.bake.margin=4
    s.render.bake.margin_type='EXTEND'
    mat=bpy.data.materials.new('AO')
    mat.use_nodes=True
    n=mat.node_tree.nodes;l=mat.node_tree.links.new
    n.clear()
    tex=n.new('ShaderNodeTexImage')
    img=bpy.data.images.new('AO',4096,4096,alpha=True,float_buffer=False,is_data=True)
    img.colorspace_settings.name='Non-Color'
    tex.image=img
    ao=n.new('ShaderNodeAmbientOcclusion');ao.inputs['Distance'].default_value=2.1;ao.samples=24
    out=n.new('ShaderNodeOutputMaterial')
    em=n.new('ShaderNodeEmission')
    l(ao.outputs['AO'],em.inputs[0]);l(em.outputs[0],out.inputs['Surface'])
    for node in n:node.select=False
    tex.select=True;n.active=tex
    bpy.ops.object.select_all(action='DESELECT')
    # Isolate the assemblies while baking so that turning the turret never leaves a painted shadow.
    part=sys.argv[-1]
    arrange(bpy.data.objects)
    bpy.context.view_layer.update()
    for ob in s.objects:
        if ob.type!='MESH':continue
        if exclude(ob,part):ob.hide_render=True
        if ob['atlas']!=part:continue
        ob.data.materials.append(mat)
        ob.select_set(True)
        bpy.context.view_layer.objects.active=ob
    bpy.ops.object.convert(target='MESH')
    bpy.ops.object.join()
    print('AO bake',len(bpy.context.object.data.polygons),flush=True)
    start=time.time()
    bpy.ops.object.bake(type='EMIT',margin=4,margin_type='EXTEND',use_clear=True)
    img.filepath_raw=str(T/(part+'_ao.png'))
    img.file_format='PNG'
    img.save()
    print('Baked AO in',time.time()-start,flush=True)
