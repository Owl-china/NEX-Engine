from kit import *
from config import world,local,roles,keys,joints
# Registered, local reference coordinate frames. No extra voxel half-offset.
index={}
def part(role,name,zh,part,layer='Detail'):
    identifier=role+' | '+name
    entry=(role,zh,part,layer)
    assert identifier not in index or index[identifier]==entry
    index[identifier]=entry
    return identifier
def transformed():
    for name,models in groups.items():
        role,zh,atlas,layer=index[name]
        yield name,[(world(role,v),f,m,b) for v,f,m,b in models],(role,zh,atlas,layer)
def frame(center,w,h,r):
    x,y=center
    a=x-w/2;b=y-h/2;e=x+w/2;f=y+h/2
    if r==0:return [(a,b),(e,b),(e,f),(a,f)]
    r=min(r,.475*w,.475*h)
    return [(a+r,b),(e-r,b),(e,b+r),(e,f-r),(e-r,f),(a+r,f),(a,f-r),(a,b+r)]
def plate(n,c,sz,m,r=.12,b=.042,angle=0,axis='z',shift=(0,0),taper=(0.,0.)):
    d='xyz'.index(axis);k,i=[j for j in range(3) if j!=d]
    a=angle*pi/180.; rot=np.array([[cos(a),sin(a)],[-sin(a),cos(a)]])
    def outline(t):
        return np.array(frame((0,0),sz[k]-t*taper[0],sz[i]-t*taper[1],r))@rot+np.array([c[k],c[i]])+np.asarray(shift)*t
    prism(n,axis,outline(0),c[d]-sz[d]/2,c[d]+sz[d]/2,m,b,outline(1))
def squash(n,c,r,m,seg=18,sec=10):
    loft(n,[[(c[0]+r[0]*cos(a)*cos(t),c[1]+r[1]*sin(a)*cos(t),c[2]+r[2]*sin(t)) for a in np.arange(seg)*2*pi/seg] for t in np.linspace(-1.51,1.51,sec)],m,0)
def disk(n,c,axis,start,end,r,m,seg=20,b=.016,r2=None):
    u=unit(axis);p=np.asarray(c)
    cyl(n,p+u*start,p+u*end,r,m,b,seg,r2)
def rim(n,c,axis,start,end,r,inner,m,seg=28,b=.012):
    u=unit(axis);p=np.asarray(c)
    ring(n,p+u*start,p+u*end,r,inner,m,b,seg)
def screws(n,c,axis,radius,count,size,m=101,seat=None,phase=0):
    d=unit(axis);v0=np.eye(3)[np.argmin(abs(d))];v1=unit(np.cross(d,v0))
    for a in phase+np.arange(count)*2*pi/count:
        fastener(n,np.array(c)+radius*(cos(a)*v0+sin(a)*v1),d,size,m,seat)
def handle(n,a,b,up=(0,0,1),reach=.28,r=.056,m=100,foot=93):
    a,b=np.array(a),np.array(b);u=unit(up);v=unit(b-a);dr=min(reach*.51,np.linalg.norm(a-b)*.23)
    for p in [a,b]:disk(n,p,u,-.04,r*.99,r*1.9,foot,10,.011)
    tube(n,[a,a+u*(reach-dr),a+u*(reach-.25*dr)+v*(dr*.24),a+u*reach+v*dr,b+u*reach-v*dr,b+u*(reach-.25*dr)-v*(dr*.24),b+u*(reach-dr),b],r,m,9)
def hinge(n,p,q,r=.138,m=91,count=3):
    p,q=np.array(p),np.array(q)
    t=unit(q-p);l=np.linalg.norm(q-p)
    cyl(n,p-t*r*.3,q+t*r*.3,r*.64,100,.01,12)
    for i in range(count):
        cyl(n,p+t*(i*l/count+.018),p+t*((i+1)*l/count-.018),r,m if i%2==0 else 93,.018,12)
def badge(n,p,d,h,width,depth=.021):
    # Winged echelon of the legacy skin, no external assets.
    at=np.array(p);up=np.array([0,0,1]);nd=unit(d);right=unit(np.cross(up,nd))
    def polygon(outline,m,offset=0):
        loft(n,[[at+width*u*right+h*v*up+nd*x for u,v in outline] for x in [-.014,depth+offset]],m,.0)
    center=[(-.126,.39),(.126,.39),(0,-.51)]
    polygon(center,111)
    polygon([(-.061,.28),(.061,.28),(0,-.10)],109,.006)
    for s in [-1,1]:
        for i in range(3):
            u=.16-.028*i;v=.32-.187*i
            polygon([(s*u,v),(s*(.51-.078*i),v),(s*(.432-.078*i),v-.131),(s*(u-.021),v-.131)],110)
Z=(0,0,1);X=(1,0,0);Y=(0,1,0)
def vented_cylinder(n,start,stop,outer,inner,rows,sectors,pore,m):
    # Perforated curved sheet. Tile corners are shared and each hole has a wall.
    a=np.array(start);b=np.array(stop)
    axis=unit(b-a)
    u=np.eye(3)[np.argmin(abs(axis))];v=unit(np.cross(axis,u));u=unit(np.cross(v,axis))
    width=np.linalg.norm(b-a)/rows;theta=2*pi/sectors
    pts=[];lookup={};fs=[]
    def pt(x,t,r):
        c=a+x*axis+r*(cos(t)*u+sin(t)*v)
        k=tuple(np.round(c,7))
        if k not in lookup:
            lookup[k]=len(pts);pts.append(c)
        return lookup[k]
    def bridge(p,q):
        for k in range(len(p)):
            j=(k+1)%len(p)
            fs.append((p[k],p[j],q[j],q[k]))
    circ=np.arange(16)*2*pi/16
    sq=[(1,j/2)for j in range(2)]+[(1-j/2,1)for j in range(4)]+[(-1,1-j/2)for j in range(4)]+[(-1+j/2,-1)for j in range(4)]+[(1,-1+j/2)for j in range(2)]
    for j in range(rows):
        x=(j+.5)*width
        for h in range(sectors):
            t=h*theta
            surfaces=[]
            for r in [outer,inner]:
                edge=[pt(x+width*.5*q,t+theta*.5*k,r) for q,k in sq]
                circle=[pt(x+pore*cos(g),t+pore*sin(g)/outer,r) for g in circ]
                bridge(edge,circle)
                surfaces.append(circle)
            bridge(*surfaces)
    for x in (0.,width*rows):
        bridge(*[[pt(x,h*theta*.25,r)for h in range(sectors*4)]for r in [outer,inner]])
    mesh(n,pts,fs,m,.0)
