"""Cinematic camera and two model joints, with full-range frame checks. No screen-space animation."""
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from stage import *
from math import sin,cos,pi,radians
from mathutils import Vector
import json,time
rig=lighting('evening')
s.cycles.use_animated_seed=False
s.cycles.adaptive_threshold=.048
s.cycles.max_bounces=3
s.cycles.diffuse_bounces=1
s.render.image_settings.compression=14
s.render.resolution_percentage=100
s.render.image_settings.color_depth='8'
s.render.fps=24
dst=tmp/'Reel'
dst.mkdir(exist_ok=True)
N=360
def ease(t):
    return t*t*(3.-2.*t)
def uv(t,lo,hi):return lo+t*(hi-lo)
def rot(p,angle):
    a=radians(angle);x,y,z=p;return Vector((cos(a)*x-sin(a)*y,sin(a)*x+cos(a)*y,z))
def plan(j):
    if j<120:
        # Front three-quarter; slight slew and elevation ease into the stationary chassis.
        t=j/119.;q=ease(t)
        yaw=-8.+15.*q;el=.19+4.812*q
        eye=uv(t,32.,59.);alt=uv(t,28.,17.)
        target=Vector((1.1+1.7*q,.98*q,8.39+.37*q))
        span=uv(t,70.,67.7);f=72.;ap=.58
        full=True
    elif j<192:
        t=(j-120.)/71.
        yaw=7.;el=5.
        eye=uv(t,33.,55.);alt=uv(t,12.,24.)
        x=uv(ease(t),26.86,21.27)
        target=rot((x,0,12.87+(x-7.85)*.08748),yaw)
        span=uv(t,16.,23.2);f=93.;ap=1.31
        full=False
    elif j<264:
        t=(j-192.)/71.;q=ease(t)
        yaw=7.-16.*q;el=5.-3.*q
        eye=uv(t,209.,237.);alt=uv(t,39.,30.)
        target=Vector((-8.9-.46*t,-.87+.6*t,10.66))
        span=uv(t,38.2,42.6);f=83.;ap=.71
        full=False
    else:
        t=(j-264.)/95.;q=ease(t)
        yaw=-9.+9.*q;el=2.-2.*q
        eye=uv(t,71.,43.);alt=uv(t,9.4,14.21)
        target=Vector((2.23-.58*q,-.953+.953*q,8.65))
        span=uv(t,70.4,62.7);f=72.;ap=.485
        full=True
    d=rot((cos(radians(alt)),0,sin(radians(alt))),eye)
    return yaw,el,d,target,span,f,ap,full
def orient(j):
    yaw,el,d,target,span,f,ap,full=plan(j)
    pose(yaw,el)
    camera=s.camera
    camera.data.type='PERSP';camera.data.lens=f;camera.data.sensor_width=36.
    dist=f*span/36;camera.location=target+d*dist;look(camera,target)
    camera.data.dof.use_dof=True;camera.data.dof.focus_distance=dist;camera.data.dof.aperture_fstop=ap
    bpy.context.view_layer.update()
def check():
    # Compute the exact projected bounds for the two wide shots. Macros intentionally crop.
    pts={role:[]for role in roles}
    for ob in s.objects:
        if ob.type=='MESH' and ob.parent and 'Assembly' in ob:
            me=ob.data;p=np.empty(3*len(me.vertices),'f')
            me.vertices.foreach_get('co',p)
            pts[ob['Assembly']].append(p.reshape(-1,3).astype('d'))
    pts={k:np.vstack(v) for k,v in pts.items()}
    stats=[]
    for j in range(N):
        if not plan(j)[-1]:continue
        orient(j);uvs=[]
        for key,p in pts.items():
            x=np.array(s.camera.matrix_world.inverted()@bpy.data.objects[key].matrix_world)
            v=np.einsum('ij,kj->ik',p,x[:3,:3])+x[:3,3]
            uv=v[:,:2]/(-v[:,2:])*s.camera.data.lens/36.*[1,16/9]
            uvs.append(np.r_[uv.min(0),uv.max(0)])
        st=np.array(uvs);stats.append(np.r_[j,st[:,:2].min(0),st[:,2:].max(0)])
    q=np.array(stats);np.savetxt(build/'framing.csv',q,delimiter=',',fmt='%.6f')
    print('min and max screen',q[:,1:3].min(0),q[:,3:].max(0),flush=True)
def render():
    s.render.resolution_x=1920;s.render.resolution_y=1080;s.cycles.samples=19
    for j in range(N):
        p=dst/f'g{j:04}.png'
        if p.is_file() and p.stat().st_size>32000 and p.read_bytes()[-8:-4]==b'IEND':continue
        orient(j);s.render.filepath=str(p)
        bpy.ops.render.render(write_still=True)
if args[0]=='check':
    check()
    s.render.resolution_x=864;s.render.resolution_y=486;s.cycles.samples=9
    for j in (0,62,119,120,191,192,263,264,359):
        orient(j);s.render.filepath=str(tmp/f'qa_{j}.png')
        bpy.ops.render.render(write_still=True)
else:render()
