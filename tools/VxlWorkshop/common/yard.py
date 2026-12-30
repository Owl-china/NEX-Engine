import bpy,math,random,os
from pathlib import Path
from mathutils import Vector
rng=random.Random(27)
def surface(name,col,rough=.76,metal=0):
    m=bpy.data.materials.new(name);m.use_nodes=True
    p=m.node_tree.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value=(*col,1)
    p.inputs['Roughness'].default_value=rough;p.inputs['Metallic'].default_value=metal
    return m
def weather(m,scale=.55,paving=False):
    nodes=m.node_tree.nodes;link=m.node_tree.links.new
    p=nodes['Principled BSDF']
    def node(tp,x,y):
        a=nodes.new(tp);a.location=(x,y);return a
    world=node('ShaderNodeNewGeometry',-1910,0).outputs['Position']
    uv=node('ShaderNodeVectorMath',-1620,0);uv.operation='SCALE';uv.inputs[3].default_value=1/4.71
    link(world,uv.inputs[0]);pos=uv.outputs[0]
    def noise(sc,detail,yy,rough=.65):
        t=node('ShaderNodeTexNoise',-1360,yy)
        link(pos,t.inputs['Vector']);t.inputs['Scale'].default_value=sc
        t.inputs['Detail'].default_value=detail;t.inputs['Roughness'].default_value=rough
        return t.outputs['Fac']
    def mathop(op,a,b,x,y):
        t=node('ShaderNodeMath',x,y);t.operation=op
        for i,val in enumerate([a,b]):
            if isinstance(val,(int,float)):t.inputs[i].default_value=val
            else:link(val,t.inputs[i])
        return t.outputs[0]
    n=noise(scale,6,850,.67);q=noise(17,4,470,.71);coarse=noise(120,2,40)
    def ramp(f,l,r,a,b,x,y):
        t=node('ShaderNodeValToRGB',x,y);link(f,t.inputs[0])
        t.color_ramp.elements[0].position=l;t.color_ramp.elements[1].position=r
        t.color_ramp.elements[0].color=(*a,1);t.color_ramp.elements[1].color=(*b,1)
        return t.outputs[0]
    def mix(f,a,b,x,y,blend='MIX'):
        t=node('ShaderNodeMixRGB',x,y);t.blend_type=blend
        for i,val in enumerate([f,a,b]):
            if isinstance(val,(float,tuple)):t.inputs[i].default_value=val
            else:link(val,t.inputs[i])
        return t.outputs[0]
    col=p.inputs['Base Color'].default_value[:3]
    col1=ramp(n,.31,.69,[v*.33 for v in col],[v*1.35 for v in col],-1010,870)
    a=ramp(q,.31,.62,[.2]*3,[1]*3,-1010,500)
    b=ramp(coarse,.29,.59,[.065]*3,[1]*3,-1010,165)
    base=mix(.55,col1,a,-680,850,'MULTIPLY')
    base=mix(.47,base,b,-480,850,'MULTIPLY')
    if paving:
        sep=node('ShaderNodeSeparateXYZ',-1320,-380);link(pos,sep.inputs[0])
        x,y=sep.outputs[0],sep.outputs[1]
        # Worn paint on the edge of an old vehicle bay.
        def line(d,offset,width,y0):
            center=mathop('ADD',d,-offset,-1070,y0)
            center=mathop('ABSOLUTE',center,0,-890,y0)
            return mathop('LESS_THAN',center,width,-710,y0)
        lines=mathop('MAXIMUM',line(y,-4.88,.073,-350),line(y,5.21,.11,-560),-500,-420)
        lines=mathop('MAXIMUM',lines,line(y,5.46,.026,-770),-290,-490)
        wear=mathop('LESS_THAN',mathop('ADD',q,coarse,-710,-20),1.06,-510,-50)
        fade=mathop('MULTIPLY',lines,wear,-200,-130)
        base=mix(fade,base,(.225,.152,.045,1),-235,720)
        # Twin, interrupted scuff marks behind the vehicle.
        yy=mathop('ABSOLUTE',y,0,-1270,-1100)
        yy=mathop('SUBTRACT',yy,2.476,-1090,-1100)
        yy=mathop('ABSOLUTE',yy,0,-910,-1100)
        yd=mathop('MULTIPLY',q,.19,-1290,-1320)
        yy=mathop('ADD',yy,yd,-710,-1100)
        inlane=mathop('LESS_THAN',yy,.742,-530,-1100)
        behind=mathop('LESS_THAN',x,-5.99,-520,-1330)
        trace=mathop('MULTIPLY',inlane,behind,-330,-1120)
        pitch=mathop('MULTIPLY',x,30.876,-1150,-1580)
        pitch=mathop('ADD',pitch,mathop('MULTIPLY',yy,5.,-1130,-1800),-960,-1620)
        band=mathop('SINE',pitch,0,-770,-1620)
        ridge=mathop('GREATER_THAN',band,-.61,-545,-1610)
        trace=mathop('MULTIPLY',trace,ridge,-335,-1410)
        trace=mathop('MULTIPLY',trace,wear,-100,-1370)
        trace=mathop('MULTIPLY',trace,.39,-100,-1150)
        base=mix(trace,base,(.205,.14,.085,1),-60,905,'MULTIPLY')
    link(base,p.inputs['Base Color'])
    matte=ramp(q,.26,.74,[.41]*3,[.98]*3,-420,300);link(matte,p.inputs['Roughness'])
    bump=node('ShaderNodeBump',-105,115)
    h=mathop('ADD',q,coarse,-480,55)
    h=mathop('ADD',h,n,-260,55)
    link(h,bump.inputs['Height'])
    bump.inputs['Strength'].default_value=.51
    bump.inputs['Distance'].default_value=.016 if paving else .009
    link(bump.outputs[0],p.inputs['Normal'])
def yard(s,studio):
    col=bpy.data.collections.new('04  /  PROVING GROUND')
    s.collection.children.link(col)
    world=bpy.data.worlds.new('Open sky   /   late afternoon')
    s.world=world;world.use_nodes=True
    nw=world.node_tree.nodes;L=world.node_tree.links.new
    bg=nw.get('Background')
    env=nw.new('ShaderNodeTexEnvironment')
    hdri=Path(bpy.utils.resource_path('SYSTEM'))/'datafiles'/'studiolights'/'world'/'city.exr'
    if not hdri.is_file():hdri=Path(bpy.app.binary_path).parent/'5.1/datafiles/studiolights/world/city.exr'
    env.image=bpy.data.images.load(str(hdri));env.image.pack()
    env.location=(-510,0)
    rot=nw.new('ShaderNodeMapping');rot.location=(-735,0)
    rot.inputs['Rotation'].default_value[2]=math.radians(110)
    v=nw.new('ShaderNodeTexCoord');v.location=(-990,0)
    L(v.outputs['Generated'],rot.inputs['Vector']);L(rot.outputs['Vector'],env.inputs['Vector'])
    bg.inputs['Strength'].default_value=.52
    ray=nw.new('ShaderNodeLightPath');ray.location=(-530,310)
    tint=nw.new('ShaderNodeMixRGB');tint.location=(-230,70)
    L(ray.outputs['Is Camera Ray'],tint.inputs[0]);L(env.outputs[0],tint.inputs[1]);tint.inputs[2].default_value=(3.3,3.65,4.2,1)
    L(tint.outputs[0],bg.inputs['Color'])
    def sunlit(name,v,e,c,angle):
        ld=bpy.data.lights.new(name,'SUN');ld.energy=e;ld.color=c;ld.angle=math.radians(angle)
        ob=bpy.data.objects.new(name,ld);studio.objects.link(ob)
        ob.rotation_euler=Vector(v).to_track_quat('Z','Y').to_euler();ob.location=v
        return ob
    sun=sunlit('Sun through haze',(-6,1.6,5.35),6.1,(1,.843,.694),2.35)
    # Surface batches keep the render rig separate from the exported vehicle.
    def shape(name,mat,boxes,bevel=0):
        vs=[];fs=[]
        for center,dims in boxes:
            x,y,z=center;dx,dy,dz=[d*.5 for d in dims];j=len(vs)
            vs.extend((x+i*dx,y+k*dy,z+l*dz) for i,k,l in ((-1,-1,-1),(1,-1,-1),(1,1,-1),(-1,1,-1),(-1,-1,1),(1,-1,1),(1,1,1),(-1,1,1)))
            fs.extend(tuple(j+a for a in face) for face in [(3,2,1,0),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)])
        g=bpy.data.meshes.new(name);g.from_pydata(vs,[],fs);g.materials.append(mat)
        ob=bpy.data.objects.new(name,g);col.objects.link(ob)
        if bevel>0:
            m=ob.modifiers.new('Edge','BEVEL');m.width=bevel;m.segments=1
        return ob
    floor=surface('Apron | Exposed aggregate',(.144,.150,.154))
    weather(floor,.55,True)
    shape('Pavement',floor,[((x*5.8+1.1,y*5.45-1.27,-.11),(5.785,5.433,.224)) for x in range(-16,17) for y in range(-16,17)],.007)
    base=surface('Expansion joint',(.024,.021,.018))
    shape('Subgrade',base,[((0,0,-.27),(190,190,.49))])
    # Small irregular aggregates cast fine contact shadows at ground level.
    vs=[];fs=[]
    for i in range(23800):
        x=rng.uniform(-13,14);y=rng.uniform(-9,9)
        if (abs(x)<6.9 and abs(y)<3.28) or math.sin(x*1.41+y*.7)+math.sin(x*.29-y*1.43)<-.49:continue
        r=.003+rng.random()**6*.048
        j=len(vs);ny=rng.uniform(.41,1.21)
        for k in range(5):
            rad=r*rng.uniform(.7,1.15)
            vs.append((x+rad*math.cos(k*1.257),y+ny*rad*math.sin(k*1.257),.001))
        vs.append((x+r*.16,y-r*.21,.003+r*rng.uniform(.26,.66)))
        for k in range(5):fs.append((j+k,j+(k+1)%5,j+5))
    g=bpy.data.meshes.new('Loose aggregate');g.from_pydata(vs,[],fs)
    g.materials.append(surface('Dark grit',(.08,.067,.052)));g.materials.append(surface('Pale grit',(.229,.199,.144)))
    for f in g.polygons:f.material_index=(f.index//5)%2
    col.objects.link(bpy.data.objects.new('Scattered gravel',g))
    fence=surface('Barrier | Cast concrete',(.136,.137,.149));weather(fence,.3)
    pale=surface('Warehouse | Zinc',(.152,.172,.182))
    steel=surface('Roof | Weathered steel',(.102,.117,.125))
    dark=surface('Shadows | Hangar',(.039,.053,.059))
    amber=surface('Warning paint',(.345,.235,.094))
    wall=[];fins=[];piers=[];roof=[];pipes=[];doors=[];posts=[];wire=[];flashes=[]
    for vv in [0,1,2,3]:
        def mk(x,y,z,dx,dy,dz):
            if vv==0:return ((x,y,z),(dx,dy,dz))
            if vv==1:return ((-y,x,z),(dy,dx,dz))
            if vv==3:return ((-x,-y,z),(dx,dy,dz))
            return ((y,-x,z),(dy,dx,dz))
        for i in range(-17,18):
            x=i*4.25
            wall.append(mk(x,39,1.52,4.227,.37,3.06))
            posts.append(mk(x-2.1,39,1.99,.14,.51,4.63))
            for j in range(4):wire.append(mk(x,39,3.36+.26*j,4.25,.025,.021))
            if i%5==0:
                for j in (-.5,0,.5):flashes.append(mk(x+j,38.756,2.24,.21,.12,.62))
        for i in range(-3,4):
            x=i*22+rng.uniform(-1,1);h=rng.uniform(5,11.5)
            piers.append(mk(x,52,h*.5,20,15,h))
            roof.append(mk(x,52,h+.14,20.56,15.5,.31))
            for k in range(10):fins.append(mk(x+k*2-9,44.38,h*.5,.15,.37,h))
            doors.append(mk(x,44.02,h*.72,19.04,.25,1.26))
            for k in range(13):fins.append(mk(x+k*1.52-9,43.84,h*.72,.068,.19,1.3))
            for k in range(3):pipes.append(mk(x+rng.uniform(-9,9),51,h+.6,1.7,2.7,1.29))
            if i%3==0:
                for j in range(2):
                    pipes.append(mk(x+j*1.31,55,h+3.4,.73,.73,7.1))
                    roof.append(mk(x+j*1.31,55,h+6.09,.85,.85,.25))
            posts.append(mk(x+4,41,5.2,.11,.11,10.4))
            roof.append(mk(x+4,40.71,10.47,1.81,.89,.28))
    for n,m,b in [('Boundary',fence,wall),('Sheet metal',pale,piers),('Mullions',steel,fins),('Clerestory',dark,doors),('Parapets',steel,roof),('Infrastructure',pale,pipes),('Wire',steel,wire),('Posts',steel,posts),('Marker',amber,flashes)]:shape(n,m,b)
    # A thin, physically lit scattering layer gives the background aerial perspective.
    haze=bpy.data.materials.new('Dust in suspension');haze.use_nodes=True
    tree=haze.node_tree;out=tree.nodes['Material Output'];tree.nodes.remove(tree.nodes['Principled BSDF'])
    scatter=tree.nodes.new('ShaderNodeVolumeScatter')
    scatter.inputs['Color'].default_value=(.66,.78,.98,1);scatter.inputs['Density'].default_value=.024
    scatter.inputs['Anisotropy'].default_value=.21
    tree.links.new(scatter.outputs[0],out.inputs['Volume'])
    shape('Far haze',haze,[((0,54,8),(144,57,19)),((0,-54,8),(144,57,19)),((-54,0,8),(57,50.9,19)),((54,0,8),(57,50.9,19))])
    for obj in col.objects:
        obj.scale=(4.71,4.71,4.71)
        obj.location=(0,0,-.024)
    scatter.inputs['Density'].default_value=.0047
    return col,sun
