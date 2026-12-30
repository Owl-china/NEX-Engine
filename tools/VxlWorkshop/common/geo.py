import numpy as np, math
from math import sin, cos, pi, radians, sqrt
from collections import defaultdict
groups=defaultdict(list)
def mesh(name,verts,faces,mat,b=0):
    v=np.array(verts,dtype=float)
    assert v.shape[1]==3 and np.isfinite(v).all() and 0<=int(mat)<=255
    groups[name].append((v,[tuple(f) for f in faces],int(mat),max(0.,b)))
def prism(name,axis,points,lo,hi,mat,b=.12,top=None):
    k='xyz'.index(axis.lower())
    v1=np.insert(np.array(points,float),k,lo,axis=1)
    v2=np.insert(np.array(points if top is None else top,float),k,hi,axis=1)
    n=len(v1)
    assert len(v2)==n
    fs=[tuple(range(n))[::-1],tuple(range(n,n*2))]+[(i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n)]
    mesh(name,np.vstack((v1,v2)),fs,mat,b)
def box(name,center,size,mat,b=.12,rot=(0,0,0)):
    v=np.array([(-1,-1,-1),(1,-1,-1),(1,1,-1),(-1,1,-1),(-1,-1,1),(1,-1,1),(1,1,1),(-1,1,1)])*(.5*np.array(size))
    if np.any(rot):
        for i,aa in enumerate(rot):
            if aa:
                t=radians(aa);j=(i+1)%3;k=(i+2)%3
                v[:,[j,k]]=v[:,[j,k]]@np.array([[cos(t),sin(t)],[-sin(t),cos(t)]])
    mesh(name,v+center,[(3,2,1,0),(4,5,6,7),(0,1,5,4),(1,2,6,5),(2,3,7,6),(3,0,4,7)],mat,b)
def unit(v):
    v=np.array(v,dtype=float)
    return v/max(1e-12,np.linalg.norm(v))
def _circle(d,n,u=None):
    d=unit(d)
    if u is None:u=np.eye(3)[np.argmin(abs(d))]
    v=unit(np.cross(d,u));u=unit(np.cross(v,d))
    t=np.arange(n).reshape(-1,1)*(2*pi/n)
    return u*np.cos(t)+v*np.sin(t)
def _strip(n,i,j):
    return [(i*n+k,i*n+(k+1)%n,j*n+(k+1)%n,j*n+k) for k in range(n)]
def _segments(n,r):
    if n<12:return n
    if r<.65:return max(n,16)
    if r<1.4:return max(n,20)
    if r<2.4:return max(n,24)
    if r<4:return max(n,32)
    if r<6.4:return max(n,40)
    return max(n,48)
def cyl(name,p1,p2,r,mat,b=.06,n=16,r2=None):
    if r2 is None:r2=r
    n=_segments(n,max(r,r2))
    c=_circle(np.array(p2)-p1,n)
    v=list(np.vstack((p1+r*c,p2+r2*c)))
    f=_strip(n,0,1)
    def cap(start,origin,radius):
        def add(face):f.append(tuple(reversed(face)) if start==0 else tuple(face))
        if radius<.88 or n%4 or n<16:
            add(tuple(range(start,start+n)));return
        # Support loop plus a four-sided Coons patch on broad end caps.
        ringoffset=len(v)
        rad=radius-min(radius*.37,max(.14*radius,b*1.56))
        v.extend(origin+rad*c)
        for i in range(n):
            j=(i+1)%n
            add((start+i,start+j,ringoffset+j,ringoffset+i))
        K=n//4
        q=np.zeros((K+1,K+1),int)
        for i in range(K+1):
            q[i,0]=ringoffset+i
            q[K,i]=ringoffset+K+i
            q[K-i,K]=ringoffset+2*K+i
            q[0,K-i]=ringoffset+(3*K+i)%n
        a,b0,c0,d=[v[q[u,t]] for u,t in [(0,0),(K,0),(K,K),(0,K)]]
        for i in range(1,K):
            x=i/K
            for j in range(1,K):
                y=j/K
                mix=(1-x)*v[q[0,j]]+x*v[q[K,j]]+(1-y)*v[q[i,0]]+y*v[q[i,K]]
                q[i,j]=len(v)
                v.append(mix-(1-y)*((1-x)*a+x*b0)-y*((1-x)*d+x*c0))
        for i in range(K):
            for j in range(K):
                add((q[i,j],q[i+1,j],q[i+1,j+1],q[i,j+1]))
    cap(0,p1,r)
    cap(n,p2,r2)
    mesh(name,v,f,mat,b)
def ring(name,p1,p2,r,ri,mat,b=.04,n=24):
    n=_segments(n,r)
    c=_circle(np.array(p2)-p1,n)
    v=np.vstack([p1+c*r,p2+c*r,p2+c*ri,p1+c*ri])
    mesh(name,v,sum((_strip(n,j,(j+1)%4) for j in range(4)),[]),mat,b)
def sphere(name,center,r,mat,n=16):
    n=max(n,24)
    k=max(n//2,4)
    ang=np.linspace(-pi/2,pi/2,k+1)[1:-1]
    cc=np.arange(n)*2*pi/n
    vs=[np.column_stack((np.cos(cc)*cos(a),np.sin(cc)*cos(a),np.full(n,sin(a)))) for a in ang]
    v=np.vstack(vs+[[0,0,-1],[0,0,1]])*r+center
    f=sum((_strip(n,j,j+1) for j in range(k-2)),[])
    f+=[(len(v)-2,(j+1)%n,j) for j in range(n)]+[(len(v)-1,(k-2)*n+j,(k-2)*n+(j+1)%n) for j in range(n)]
    mesh(name,v,f,mat,0)
def tube(name,points,r,mat,n=8):
    a=np.array(points,float);k=len(a)
    d=[unit(i) for i in np.diff(a,axis=0)]
    u=None;v=[]
    for i,p in enumerate(a):
        direction=d[0] if i==0 else d[-1] if i==k-1 else unit(d[i-1]+d[i])
        c=_circle(direction,n,u); u=c[0]
        v.append(p+r*c)
    f=[tuple(range(n))[::-1],tuple(range((k-1)*n,k*n))]+sum((_strip(n,j,j+1) for j in range(k-1)),[])
    mesh(name,np.vstack(v),f,mat,0)
