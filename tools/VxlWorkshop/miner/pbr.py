from config import *
from material_builder import finish
from rig import stroke
import bpy
def setup_controls(root):
    for name,limit,label in [('Unload',1.,'矿斗举升量 0 行驶 1 卸矿'),('Cutter_deg',360.,'采集滚筒角度')]:
        root[name]=0.
        root.id_properties_ui(name).update(min=0.,max=limit,default=0.,description=label)
    root.update_tag()
    bpy.context.view_layer.update()
    def drive(key,prop,expr):
        ob=bpy.data.objects[key]
        driver=ob.driver_add('rotation_euler',1).driver
        driver.type='SCRIPTED'
        v=driver.variables.new();v.type='SINGLE_PROP';v.name='q'
        v.targets[0].id=root;v.targets[0].data_path='["'+prop+'"]'
        driver.expression=expr
        ob.update_tag()
    # These simple dependency-graph expressions have no external Python handlers.
    # The bracket and rod remain coaxial throughout the hopper rotation.
    p=joints['Hopper'];px,_,pz=joints['Piston']-p;dx,_,dz=p-joints['Cylinder']
    b=math.atan2(dz+pz,dx+px)
    t=f'({math.radians(ANGLE):.11f}*q)'
    a=f'{b:.11f}-atan2({dz:.9f}+{px:.9f}*sin({t})+({pz:.9f})*cos({t}),{dx:.9f}+{px:.9f}*cos({t})-({pz:.9f})*sin({t}))'
    drive('Hopper','Unload','-'+t)
    drive('Cylinder','Unload',a)
    drive('Piston','Unload',a+'+'+t)
    drive('Rotor','Cutter_deg','-0.0174532925199433*q')
def describe(scene):
    scene['Team paint']='Hull > Allied_Blue, 0 charcoal / 1 blue. Fixed ochre, glass and ceramic.'
    scene['Variant']='CMIN / CMON  |  01   |   unittem.pal'
    scene['Articulation']='Hull > Unload raises the shared skip and extends both cylinders. Cutter_deg rotates all five cutters.'
    setup_controls(bpy.data.objects['Hull'])
    bpy.context.view_layer.update()
    for u in [0.,.33,.625,1.,0.]:
        h=bpy.data.objects['Hull'];h['Unload']=u;h.update_tag()
        bpy.context.view_layer.update()
        ang,_=stroke(u*ANGLE)
        for name,deg in [('Hopper',u*ANGLE),('Cylinder',ang),('Piston',ang-u*ANGLE)]:
            obj=bpy.data.objects[name].evaluated_get(bpy.context.evaluated_depsgraph_get())
            dr=bpy.data.objects[name].animation_data.drivers[0].driver
            assert dr.is_valid and dr.is_simple_expression,name
            assert abs(obj.rotation_euler.y+math.radians(deg))<.00002,(name,obj.rotation_euler.y,deg)
owner={'Frame':'Hull','Ring':'Hull'}
finish('CHRONO MINER   /   CMIN + CMON    01',[('material',None)],(60,67,73),(43,85,149),('Hull',),owner,describe)
