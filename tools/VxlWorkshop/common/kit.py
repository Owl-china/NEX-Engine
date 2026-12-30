from geo import *
# Geometry utilities for the Cyclops display model. Coordinates are in the supplied voxel frame.
def loft(name,sections,mat,b=.02,loop=False):
    count=len(sections); step=len(sections[0])
    assert all(len(pts)==step for pts in sections)
    ends=[] if loop else [tuple(range(step))[::-1],tuple(range((count-1)*step,count*step))]
    for j in range(count if loop else count-1):
        lo=j*step;hi=((j+1)%count)*step
        ends.extend((lo+i,lo+(i+1)%step,hi+(i+1)%step,hi+i) for i in range(step))
    mesh(name,np.vstack(sections),ends,mat,b)
def lathe(name,point,axis,profile,mat,seg=48,closed=False,b=.0):
    ez=unit(axis);u=np.eye(3)[np.argmin(np.abs(ez))]
    v=unit(np.cross(ez,u));u=unit(np.cross(v,ez))
    angles=np.linspace(0.,2*pi,seg,endpoint=False)
    cc=np.outer(np.cos(angles),u)+np.outer(np.sin(angles),v)
    loft(name,[np.asarray(point)+ez*dist+r*cc for dist,r in profile],mat,b,closed)
def flex(name,pts,r,m=102,sides=10,steps=3):
    a=[np.array(p,dtype=float) for p in pts]
    a=[a[0]*2-a[1]]+a+[a[-1]*2-a[-2]]
    path=[]
    for p,q,u,v in zip(a[:-3],a[1:-2],a[2:-1],a[3:]):
        for t in np.arange(steps)/steps:
            path.append(.5*(2*q+(u-p)*t+(2*p-5*q+4*u-v)*t*t+(3*(q-u)+v-p)*t*t*t))
    tube(name,path+[a[-2]],r,m,sides)
def fastener(name,center,direction,r,mat=100,seat=103,depth=.62):
    n=unit(direction);c=np.array(center,float)
    if seat is not None:
        cyl(name,c-.20*r*n,c+.14*r*n,1.34*r,seat,.05*r,10)
    cyl(name,c-.14*r*n,c+depth*r*n,r,mat,min(.028,r*.14),6)
def trim_arc(name,center,axis,r1,r2,d0,d1,t0,t1,m,steps=10,b=.015):
    normal=unit(axis);u=np.eye(3)[np.argmin(abs(normal))]
    v=unit(np.cross(normal,u));u=unit(np.cross(v,normal))
    def pt(t,d,r):return center+normal*d+(u*cos(t)+v*sin(t))*r
    loft(name,[[pt(t,d0,r1),pt(t,d0,r2),pt(t,d1,r2),pt(t,d1,r1)] for t in np.linspace(t0,t1,steps+1)],m,b)
def torus(name,center,axis,r1,tube_radius,m,steps=40,profile=8):
    lathe(name,center,axis,[(sin(t)*tube_radius,r1+cos(t)*tube_radius) for t in np.arange(profile)*2*pi/profile],m,steps,True)
def link(name,p1,p2,width,height,mat,b=.06,up=(0,0,1)):
    d=unit(np.array(p2)-p1)
    if not np.any(d):raise ValueError('Link needs distinct endpoints')
    # A vertical strut must not collapse to a line when its axis equals up.
    if np.linalg.norm(np.cross(d,up))<1.e-7:up=np.eye(3)[np.argmin(abs(d))]
    n=unit(np.cross(d,up));up=unit(np.cross(n,d))
    loft(name,[[np.array(p)+u*width*n/2+v*height*up/2 for u,v in [(-1,-1),(-1,1),(1,1),(1,-1)]] for p in [p1,p2]],mat,b)
