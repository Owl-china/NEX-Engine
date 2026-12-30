from parts import *
from design import *
from config import world,local
M=14.5
def group(name,title,cn,atlas,primary=False):
    return part('Hull',name+' | '+title,cn,atlas,'Main' if primary else 'Detail')
def flank(side):
    return (' L','左') if side>0 else (' R','右')
def span(n,axis,profile,u,v,m,b=.061):
    prism(n,axis,profile,min(u,v),max(u,v),m,b)
def side(n,pts,cy,w,m,b=.055):
    span(n,'y',pts,cy-w*.5,cy+w*.5,m,b)
def lamp(n,p,axis,r,m=112):
    disk(n,p,axis,-.16,.075,r*1.28,94,20,.021)
    rim(n,p,axis,.067,.21,r*1.224,r*.93,100,24,.02)
    disk(n,p,axis,.066,.188,r,m,20,.013)
    disk(n,p,axis,.178,.214,r*.677,m,18,.009)
def collar(n,p,d,r,m=100):
    disk(n,p,d,-r*.43,r*.43,r,m,14,.013)
    disk(n,p,d,-r*.31,r*.331,r*1.067,55,8,.01)
def weld(n,points,size=.048,mat=100):
    tube(n,points,size,mat,7)
def lug(n,center,axis,depth,r,m=92):
    c=np.array(center);u=unit(axis)
    disk(n,c,u,-depth*.5,depth*.5,r,m,28,.056)
    for h in (-1,1):
        rim(n,c,u*h,depth*.5-.03,depth*.5+.066,r*.897,r*.697,100,24,.016)
        disk(n,c,u*h,depth*.5-.03,depth*.5+.127,r*.493,55,18,.022)
        disk(n,c,u*h,depth*.5+.08,depth*.5+.148,r*.319,101,8,.011)
def bend(n,xz,y,width,h,m):
    # Flat strap following a folded plate edge.
    pts=np.array(xz,float);norm=np.gradient(pts,axis=0)
    norm=norm[:,::-1]*np.array([-1,1]);norm/=np.linalg.norm(norm,axis=1)[:,None]
    loft(n,[[(x+a*u*h*.5,y+b*width*.5,z+a*v*h*.5)for a,b in ((-1,-1),(-1,1),(1,1),(1,-1))]
            for (x,z),(u,v) in zip(pts,norm)],m,.024)
def rail(n,pts,r=.079,m=92):
    flex(n,pts,r,m,10,5)
def vent(n,c,extent,plane,count,m=92):
    # Armoured louvre with a separate, recessed fin bed.
    a=np.array(plane);c=np.asarray(c);t=unit(np.cross(Z,a))
    dim=extent[0]*np.abs(t)+extent[1]*np.array(Z)
    d='x'if a[0] else 'y'
    plate(n,c,dim+.19*abs(a),94,.154,.042,axis=d)
    plate(n,c+a*.117,dim-[.167 if d=='y' else 0,.167 if d=='x' else 0,.166]+.096*abs(a),62,.113,.019,axis=d)
    pitch=(extent[1]-.29)/count
    for k in range(count):
        q=c+a*.192+np.array(Z)*(k-(count-1)/2)*pitch
        box(n,q,np.abs(t)*(extent[0]-.29)+abs(a)*.232+np.array(Z)*pitch*.425,m,.021,tuple(-22*t))
def pins(n,p0,p1,num,normal,r=.094,m=100,seat=94):
    for c in np.linspace(p0,p1,num):fastener(n,c,normal,r,m,seat)
