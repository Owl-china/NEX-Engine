"""Camera response confined to the Emission pass. Blender 5.1."""
import bpy

def install(s):
    s.view_layers[0].use_pass_emit=True
    s.render.use_compositing=True
    group=bpy.data.node_groups.new('CMIN   /   Chrono light','CompositorNodeTree')
    s.compositing_node_group=group
    group.interface.new_socket(name='Image',in_out='OUTPUT',socket_type='NodeSocketColor')
    def node(code,label,x,y):
        n=group.nodes.new(code)
        n.location=(x,y);n.label=n.name=label
        return n
    wire=group.links.new
    layers=node('CompositorNodeRLayers','Cycles   |   发光通道',-640,235)
    comb=layers.outputs['Image']
    for j,(kind,size,gain,tint) in enumerate([
        ('Fog Glow',.3,.459,(.4,.85,1.,1.)),
        ('Bloom',.462,.171,(.16,.68,1.,1.))]):
        glare=node('CompositorNodeGlare',kind+'   /   辉光',-325,25-505*j)
        for name,value in [('Type',kind),('Quality','High'),('Threshold',.603),('Smoothness',.382),
                           ('Tint',tint),('Strength',1.),('Size',size)]:
            glare.inputs[name].default_value=value
        wire(layers.outputs['Emission'],glare.inputs['Image'])
        add=node('ShaderNodeMix','Add   /   '+kind,-38+228*j,237)
        add.data_type='RGBA';add.blend_type='ADD';add.clamp_result=False
        add.inputs[0].default_value=gain
        wire(comb,add.inputs[6]);wire(glare.outputs['Glare'],add.inputs[7])
        comb=add.outputs[2]
    sink=node('NodeGroupOutput','Composite',480,229)
    wire(comb,sink.inputs['Image'])
    s['Chrono effect']='Cycles indirect emission + Fog Glow / Bloom restricted to Emission. No glow painted onto the armour.'
