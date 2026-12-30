import bpy,math,sys,numpy as np,time,os
from pathlib import Path
from mathutils import Vector,Quaternion
W=Path(__file__).resolve().parent
sys.path.insert(0,str(W))
from lighting import *
def finish(title,exports,base_rgb,team_rgb,remap,owner,describe,emission=None):
    O=pkg
    import yard
    D=out; T=tmp
    args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else ['test']
    bpy.ops.wm.open_mainfile(filepath=str(build/'geometry.blend'))
    scene=bpy.context.scene
    scene.name=title
    bpy.context.preferences.filepaths.save_version=0
    start=time.time()
    def stamp(*a):print('%.1f'%(time.time()-start),*a,flush=True)
    model=[o for o in scene.objects if o.type=='MESH']
    images=[]
    finishes=[]

    for part in ATLASES:
        mat=bpy.data.materials.new(part+'   |   Field finish')
        mat.use_nodes=True
        nd=mat.node_tree.nodes;link=mat.node_tree.links.new
        p=nd.get('Principled BSDF');p.location=(200,350)
        nd.get('Material Output').location=(555,350)
        def texture(name,y,data=False):
            im=bpy.data.images.load(str(D/'Textures'/(part+'_'+name+'.png')))
            if data:im.colorspace_settings.name='Non-Color'
            t=nd.new('ShaderNodeTexImage');t.image=im;t.label=name;t.location=(-620,y)
            t.interpolation='Linear'
            return t
        color=texture('BaseColor',730)
        mr=texture('ORM',390,True)
        em=texture('Emission',30)
        normal=texture('NormalGL',-320,True)
        mask=texture('TeamMask',-680,True);mask.label='Team mask  |  White = remappable paint'
        split=nd.new('ShaderNodeSeparateColor');split.location=(-200,405)
        norm=nd.new('ShaderNodeNormalMap');norm.location=(-160,-295)
        norm.inputs['Strength'].default_value=.791
        link(color.outputs[0],p.inputs['Base Color']);link(mr.outputs[0],split.inputs[0])
        link(split.outputs[1],p.inputs['Roughness']);link(split.outputs[2],p.inputs['Metallic'])
        ao=nd.new('ShaderNodeGroup')
        if part==ATLASES[0]:
            ao.node_tree=aoGroup=bpy.data.node_groups.new('glTF Material Output','ShaderNodeTree')
            aoGroup.interface.new_socket(name='Occlusion',in_out='INPUT',socket_type='NodeSocketFloat')
            aoGroup.nodes.new('NodeGroupInput')
        else:ao.node_tree=aoGroup
        ao.location=(60,620)
        link(split.outputs[0],ao.inputs['Occlusion'])
        link(normal.outputs[0],norm.inputs['Color']);link(norm.outputs[0],p.inputs['Normal'])
        link(em.outputs[0],p.inputs['Emission Color']);p.inputs['Emission Strength'].default_value=(emission or {}).get(part,.596)
        for n in nd:n.select=False
        nd.active=color;color.select=True

        images.extend([color,mr,em,normal,mask])
        finishes.append((mat,color,mask,p))
        for ob in model:
            if ob['atlas']==part:ob.data.materials.append(mat)
            ob.select_set(False)
    assert all(len(o.data.materials)==1 for o in model)
    stamp('Material ready')
    bpy.context.view_layer.update()


    if 'export' in args:
        bpy.ops.object.select_all(action='DESELECT')
        for ob in model:
            tri=ob.modifiers.new('glTF compatibility','TRIANGULATE')
            if hasattr(tri,'keep_custom_normals'):tri.keep_custom_normals=True
            tri.quad_method='BEAUTY';tri.ngon_method='BEAUTY'
        for tag,enabled in exports:
            bpy.ops.object.select_all(action='DESELECT')
            for o in scene.objects:
                if enabled is None or o.get('Assembly',o.get('Module')) in enabled:o.select_set(True)
            bpy.context.view_layer.objects.active=bpy.data.objects['Hull']
            stamp('exporting',tag,sum(o.select_get() for o in scene.objects))
            bpy.ops.export_scene.gltf(filepath=str(build/(tag+'_raw.glb')),export_format='GLB',export_texcoords=True,export_normals=True,export_tangents=True,export_animations=False,export_yup=True,export_apply=True,export_extras=True,export_lights=False,export_cameras=False,export_keep_originals=False,export_image_format='AUTO',use_selection=True)
        for ob in model:ob.modifiers.remove(ob.modifiers.get('glTF compatibility'))
        bpy.ops.object.select_all(action='DESELECT')
        stamp('exported GLB')
    # The color changer keeps exactly the same PBR maps and hue-independent defects for both variants.
    group=bpy.data.node_groups.new(title+'   /   所属色','ShaderNodeTree')
    group.interface.new_socket(name='Painted steel',in_out='INPUT',socket_type='NodeSocketColor')
    group.interface.new_socket(name='Team mask',in_out='INPUT',socket_type='NodeSocketFloat')
    group.interface.new_socket(name='Albedo',in_out='OUTPUT',socket_type='NodeSocketColor')
    wire=group.links.new
    def node(typ,name,x,y):
        n=group.nodes.new(typ); n.name=n.label=name;n.location=(x,y)
        return n
    inp=node('NodeGroupInput','Paint and mask',-453,278)
    output=node('NodeGroupOutput','Albedo',713,246)
    swatch=node('ShaderNodeRGB','A   /   炭黑',-842,10)
    game=node('ShaderNodeRGB','B   /   游戏蓝',-842,-320)
    for p,c in [(swatch,base_rgb),(game,team_rgb)]:
        p.width=235
        p.use_custom_color=True;p.color=(.14,.226,.381)
        ref=tuple(((x/255+.055)/1.055)**2.4 for x in c)
        p.outputs[0].default_value=(*ref,1.)
    ref=tuple(swatch.outputs[0].default_value[:3])
    selector=node('ShaderNodeValue','Livery',-825,206);selector.width=276
    selector.label='所属色切换     0 炭黑   /   1 游戏蓝'
    selector.use_custom_color=True;selector.color=(.38,.205,.065)
    selector.outputs[0].default_value=0.
    selected=node('ShaderNodeMixRGB','A / B',-430,-28)
    wire(selector.outputs[0],selected.inputs[0]);wire(swatch.outputs[0],selected.inputs[1]);wire(game.outputs[0],selected.inputs[2])
    ratio=node('ShaderNodeVectorMath','Reference swatch',43,8)
    ratio.operation='DIVIDE';ratio.inputs[1].default_value=ref
    tint=node('ShaderNodeVectorMath','Weathered paint',-192,22)
    tint.operation='MULTIPLY'
    wire(inp.outputs[0],tint.inputs[0]);wire(selected.outputs[0],tint.inputs[1])
    wire(tint.outputs[0],ratio.inputs[0])
    mix=node('ShaderNodeMixRGB','Preserve stencils and wear',330,246)
    mix.use_clamp=True
    wire(inp.outputs[1],mix.inputs[0]);wire(inp.outputs[0],mix.inputs[1]);wire(ratio.outputs[0],mix.inputs[2])
    wire(mix.outputs[0],output.inputs[0])
    switches={}
    for role in remap:
        controller=bpy.data.objects[role]
        controller['Allied_Blue']=0.0
        controller.id_properties_ui("Allied_Blue").update(min=0.,max=1.,default=0.,description='所属色 0 炭黑 1 盟军蓝')
        active=group if role=='Hull' else group.copy()
        active.name=role+'   /   所属色'
        selector=active.nodes.get('Livery')
        dr=selector.outputs[0].driver_add('default_value').driver
        dr.type='AVERAGE'
        v=dr.variables.new();v.type='SINGLE_PROP';v.name='livery'
        v.targets[0].id=controller;v.targets[0].data_path='["Allied_Blue"]'
        switches[role]=active
    for mat,color,mask,principled in finishes:
        code=mat.name.split()[0]
        if code not in owner:continue
        group=switches[owner[code]]
        paint=mat.node_tree.nodes.new('ShaderNodeGroup');paint.node_tree=group
        paint.location=(-225,846);paint.width=220
        paint.name=paint.label='TEAM  |  所属色'
        paint.use_custom_color=True;paint.color=(.08,.22,.361)
        link=mat.node_tree.links.new
        link(color.outputs[0],paint.inputs[0]);link(mask.outputs[0],paint.inputs[1])
        link(paint.outputs[0],principled.inputs['Base Color'])
        mat.node_tree.nodes.active=color;color.select=True;paint.select=False
    describe(scene)
    bpy.context.view_layer.update()
    if 'save' in args:
        for t in images:
            t.image.pack()
            t.image.filepath_raw='//Textures/'+Path(t.image.filepath).name
        bpy.context.preferences.filepaths.file_preview_type='NONE'
        bpy.ops.wm.save_as_mainfile(filepath=str(build/'painted.blend'),compress=True,relative_remap=False)
        stamp('Saved self-contained model')
