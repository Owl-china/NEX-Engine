"""Hardware shared across the four assemblies, expressed in neutral local coordinates."""
from parts import *
from config import *
from contextlib import contextmanager
controls={}
def component(node,label,zh,atlas=None,main=False):
    role=roleof(node)
    n=part(role,label,zh,atlas or role,'Main' if main else 'Detail')
    assert controls.setdefault(n,node)==node
    return n
def shell(label,zh,atlas='Body',main=False):
    return component('Hull',label,zh,atlas,main)
def elbow(n,c,vec,r=1.,m=92):
    d=unit(vec)
    disk(n,c,d,-.14*r,.09*r,r,94,24,.045*r)
    disk(n,c,d,.04*r,.27*r,r*.86,m,28,.048*r,r*.75)
    disk(n,c,d,.25*r,.34*r,r*.44,103,20,.022*r)
    disk(n,c,d,.31*r,.39*r,r*.28,100,8,.016*r)
    screws(n,np.array(c)+d*.266*r,d,.604*r,6,.076*r,101,None,.21)
@contextmanager
def frame_at(n,p=(0.,0.,0.),pitch=0.,yaw=0.,roll=0.,matrix=None):
    """Rotate new solids in this group around its local origin, then translate."""
    k=len(groups[n])
    yield
    if matrix is None:
        t,h,r=np.radians([pitch,yaw,roll])
        a=np.array([[cos(t),0,-sin(t)],[0,1,0],[sin(t),0,cos(t)]])
        b=np.array([[cos(h),-sin(h),0],[sin(h),cos(h),0],[0,0,1]])
        c=np.array([[1,0,0],[0,cos(r),-sin(r)],[0,sin(r),cos(r)]])
        matrix=b@a@c
    for v,f,m,w in groups[n][k:]:
        v[:]=v@matrix.T+p
def plate_face(n,c,w,h,th,m=92,r=.11,b=.02):
    plate(n,c,(th,w,h),m,r,b,axis='x')
def four(n,x,y,z,w,h,r=.065,m=100,seat=None):
    for i in [-1,1]:
        for j in [-1,1]:fastener(n,(x,y+i*w/2,z+j*h/2),X,r,m,seat)
def grid4(n,x,y,z,w,h,r=.079,m=100):
    for i in [-1,1]:
        for j in [-1,1]:fastener(n,(x+i*w/2,y+j*h/2,z),Z,r,m,None)
def safety_loop(n,center,d,r,thick=.065,m=91):
    torus(n,center,d,r,thick,m,24,8)
def rail(n,p,q,r=.052,m=100):
    cyl(n,np.array(p),np.array(q),r,m,0,9)
def cable(n,pts,r=.08,m=102):
    flex(n,pts,r,m,9,4)
    for i,j in [(0,1),(-1,-2)]:
        a=np.array(pts[i]);u=unit(np.array(pts[j])-a)
        disk(n,a,u,-r*.55,2.38*r,1.5*r,103,10,.01)
        disk(n,a,u,1.22*r,1.78*r,1.66*r,100,10,.012)
def port(n,c,d,r,kind=105,m=100):
    axis=unit(d)
    disk(n,c,axis,-.11*r,.16*r,1.1*r,94,24,.02*r)
    rim(n,c,axis,.06*r,.4*r,.97*r,.775*r,m,24,.034*r)
    disk(n,c,axis,.08*r,.32*r,.8*r,kind,28,.054*r)
    rim(n,c,axis,.34*r,.425*r,.96*r,.88*r,103,26,.016*r)
def facebox(n,w,h,base=92,cap=91):
    plate_face(n,(.1,0,0),w,h,.34,94,.18,.043)
    plate_face(n,(.33,0,0),w-.16,h-.18,.22,cap,.16,.023)
    four(n,.44,0,0,w-.56,h-.6,.083)
def louver(n,w,h,count,m=92,lip=93):
    plate_face(n,(0,0,0),w,h,.19,lip,.16,.034)
    plate_face(n,(.09,0,0),w-.24,h-.24,.098,62,.075,.017)
    spacing=(h-.32)/count
    for k in range(count):
        z=-h/2+.16+spacing*(k+.5)
        box(n,(.188,0,z),(.259,w-.31,spacing*.38),m,.018,(0,24,0))
    if w>3.2:
        for s in [-1,1]:
            box(n,(.236,w*.254*s,0),(.133,.113,h-.17),lip,.025)
            for a in [-1,1]:fastener(n,(.299,w*.254*s,(h/2-.23)*a),X,.05,101,None)
def footstep(n,p,q,reach=.48,down=.36,r=.084):
    a,b=np.array(p),np.array(q);d=unit(b-a)
    u=np.array([0,reach,-down])
    tube(n,[a,a+u*.82,a+u+d*.127,b+u-d*.127,b+u*.82,b],r,100,10)
    for v in [a,b]:disk(n,v,u,-.14,.078,r*1.92,94,16,.02)
    for t in np.linspace(.18,.82,10):
        disk(n,a+u+d*np.linalg.norm(b-a)*t,d,-.029,.029,r+.02,103,8,0)
def rotor(role):
    v=component(role,'Rotary plug','座圈上盖与换装插座',main=True)
    small=role in ('Recovery','Missile')
    r=5.373 if small else 6.1
    if small:
        z=12.466 if role=='Missile' else 13.317
        disk(v,(0,0,0),Z,z,17.83,2.636 if role=='Missile' else 3.312,58,52,.086,4.319)
        for level in (15.63,16.99):
            disk(v,(0,0,0),Z,level,level+.391,4.935,103,64,.071)
        disk(v,(0,0,0),Z,17.243,17.895,4.835,94,64,.058)
    disk(v,(0,0,RACE),Z,-.023,.31,r,59,64,.049)
    disk(v,(0,0,RACE),Z,.24,.62,r+.407,93,64,.06,r+.2)
    disk(v,(0,0,RACE),Z,.601,.81,r+.136,92,64,.038)
    return v
def rotor_detail(role):
    n=component(role,'Race hardware','接合齿环与锁销')
    r=5.624 if role in ('Recovery','Missile') else 6.35
    torus(n,(0,0,18.04),Z,r+.038,.065,100,72,6)
    screws(n,(0,0,18.196),Z,r-.057,24,.076,101,None,.06)
    return n
