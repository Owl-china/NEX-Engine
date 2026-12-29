import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from stage import *
from math import sin,cos,pi,radians
import time
lighting('evening')
for node in bpy.data.materials['Dust in suspension'].node_tree.nodes:
    if node.type=='VOLUME_SCATTER':node.inputs['Density'].default_value=.00038
s.cycles.use_animated_seed=False
s.cycles.adaptive_threshold=.041
s.cycles.max_bounces=3;s.cycles.diffuse_bounces=1
s.render.image_settings.compression=12
s.render.resolution_percentage=100
s.render.image_settings.color_depth='8'
s.render.fps=24
dst=tmp/'Reel';dst.mkdir(exist_ok=True)
N=576
def ease(t):return t*t*(3.-2.*t)
def uv(t,a,b):return a+(b-a)*t
def rot(p,a):
    x,y,z=p;t=radians(a)
    return Vector((cos(t)*x-sin(t)*y,sin(t)*x+cos(t)*y,z))
endpoints=[0,108,168,264,360,420,504,576]
def plan(j):
    k=next(a for a in range(7) if j<endpoints[a+1])
    t=(j-endpoints[k])/(endpoints[k+1]-endpoints[k]-1)
    q=ease(t);el=0.;grab=0.;steer=0.
    if k==0:
        mode=0;yaw=uv(q,-14,11);el=uv(q,-5,5)
        eye=uv(t,36,67);alt=uv(t,29,15)
        p=(.72,.01,uv(q,14.279,16.428))
        span=uv(t,94.,83.48);f=77;ap=.69
    elif k==1:
        mode=0;yaw=11;el=uv(q,5,1)
        eye=uv(t,29,46);alt=uv(t,34,25)
        p=rot((1.,0,27.33),yaw)
        span=uv(t,40.8,45.4);f=91;ap=1.1
    elif k==2:
        mode=1;yaw=uv(q,27,-23);el=uv(q,.1,6.3);steer=-4.
        eye=uv(t,66,38);alt=uv(t,15,29)
        p=(.44,.71,uv(q,12.62,10.881))
        span=uv(t,70.,80.);f=75;ap=.58
    elif k==3:
        mode=2;yaw=uv(q,21.,-6.);grab=0.
        eye=uv(t,115.,65.);alt=uv(t,16.,24.5)
        p=(.828,.36,uv(q,20.171,19.127))
        span=uv(t,98.182,100.);f=85;ap=.79
    elif k==4:
        mode=2;yaw=-6;grab=uv(ease(min(1,t*1.2)),0.,8.4)
        eye=uv(t,64,87);alt=uv(t,17,7)
        p=rot((6.624,0,35.723),yaw)
        span=uv(t,38.4,35.03);f=93;ap=1.62
    elif k==5:
        mode=3;yaw=uv(q,-28.,51.);eye=uv(t,205.,242.);alt=uv(t,41.,28.)
        p=(-.524,-.72,uv(q,9.9,11.37))
        span=uv(t,90.5,80.547);f=83;ap=.8
    else:
        mode=0;yaw=uv(q,13,0);el=uv(q,5.,0)
        eye=uv(t,34.,53.);alt=uv(t,12.5,23.37)
        p=(.672,.221,uv(q,16.688,14.478))
        span=uv(t,80.614,89.33);f=72;ap=.598
    if k in (0,2,3,5,6):
        span*=1.044;p=(p[0],p[1],p[2]-.95)
    d=rot((cos(radians(alt)),0,sin(radians(alt))),eye)
    return mode,yaw,el,steer,grab,d,Vector(p),span,f,ap,k
previous=-1
def orient(j):
    global previous
    mode,yaw,el,steer,grab,d,p,span,f,ap,k=plan(j)
    if previous!=k:
        variant(mode);setteam(int(k==6));previous=k
    pose(yaw,el,steer,grab)
    cam=s.camera;cam.data.type='PERSP';cam.data.lens=f;cam.data.sensor_width=36
    dist=f*span/36;cam.location=p+d*dist;look(cam,p)
    cam.data.dof.use_dof=True;cam.data.dof.focus_distance=dist;cam.data.dof.aperture_fstop=ap
    bpy.context.view_layer.update()
    return k
def check():
    points={}
    for o in s.objects:
        if o.type!='MESH' or 'Assembly'not in o:continue
        v=np.empty((len(o.data.vertices),3),np.float32)
        o.data.vertices.foreach_get('co',v.ravel())
        points.setdefault(o.parent.name,[]).append(v)
    points={n:np.vstack(q)for n,q in points.items()}
    table=[]
    for j in range(N):
        k=orient(j);mode=plan(j)[0];rows=[]
        if k in (1,4):continue
        tocam=s.camera.matrix_world.inverted()
        for name,p in points.items():
            if roleof(name) not in ('Hull',MODES[mode]):continue
            m=np.array(tocam@bpy.data.objects[name].matrix_world)
            v=np.einsum('ij,kj->ik',p,m[:3,:3])+m[:3,3]
            a=v[:,:2]/(-v[:,2:])*s.camera.data.lens/36.*[1.,16/9]
            rows.append(np.r_[a.min(0),a.max(0)])
        a=np.array(rows);table.append([j,k,*a[:,:2].min(0),*a[:,2:].max(0)])
    pts=np.asarray(table);np.savetxt(build/'framing.csv',pts,delimiter=',',fmt='%.6f')
    for k in [0,2,3,5,6]:
        a=pts[pts[:,1]==k];print(k,a[:,2:4].min(0),a[:,4:].max(0),flush=True)
    s.render.resolution_x=864;s.render.resolution_y=486;s.cycles.samples=10
    for j in [0,107,108,167,168,263,264,359,360,419,420,503,504,575]:
        orient(j);s.render.filepath=str(tmp/f'qa_{j}.png')
        bpy.ops.render.render(write_still=True)
def render():
    s.render.resolution_x=1920;s.render.resolution_y=1080;s.cycles.samples=21
    for j in range(N):
        path=dst/f'f{j:04}.png'
        if path.exists() and path.stat().st_size>36000 and path.read_bytes()[-8:-4]==b'IEND':continue
        orient(j);s.render.filepath=str(path)
        bpy.ops.render.render(write_still=True)
if args[0]=='check':check()
else:render()
