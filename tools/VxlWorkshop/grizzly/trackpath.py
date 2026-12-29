"""Reference-frame continuous, tangent track routes reused by liners and by individual shoelinks."""
from parts import *
wheel_centers=[(3.24,4.351,1.979)]+[(7.84+4.58*i,2.675,2.175) for i in range(6)]+[(35.45,4.345,1.862)]
def route():
    # Clockwise image orientation when viewed from the port side.
    c=[np.array([x,z]) for x,z,r in wheel_centers]
    r=np.array([q+.213 for _,_,q in wheel_centers]);r[0]+=.097
    ang=[]
    for i,j in [(0,1),(1,6),(6,7)]:
        d=c[j]-c[i]
        ang.append(math.atan2(d[1],d[0])-math.acos((r[i]-r[j])/np.linalg.norm(d)))
    path=[]
    def arc(k,q1,q2,n):
        for u in np.linspace(q1,q2,n):path.append(c[k]+r[k]*np.array([cos(u),sin(u)]))
    arc(0,-pi*1.5,ang[0],17)
    arc(1,ang[0],ang[1],5)
    arc(6,ang[1],ang[2],5)
    arc(7,ang[2],pi/2,17)
    for x in np.linspace(33,6,10):path.append(np.array([x,6.198+.031*cos(x*1.25)]))
    return np.array(path+[path[0]])
def liner(n,cy):
    p=route()[:-1]
    tangent=np.roll(p,-1,axis=0)-p
    tangent/=np.linalg.norm(tangent,axis=1)[:,None]
    a=tangent+np.roll(tangent,1,axis=0);a/=np.linalg.norm(a,axis=1)[:,None]
    normal=np.c_[a[:,1],-a[:,0]]
    # Thin running backbone, with surface recesses for the pads and articulated pins.
    loft(n,[[(x,cy+d,z) for x,z in p+normal*t] for d,t in [(-2.436,.138),(2.436,.138),(2.436,-.16),(-2.436,-.16)]],60,.012,True)
    for i,(x,z,r)in enumerate(wheel_centers):
        # Recessed wheel core. Outboard dished covers and tires are added in suspension.py.
        lathe(n,(x,cy,z),Y,[(-1.677,r*.914),(-1.408,r),(-.466,r),(-.373,r*.835),(.357,r*.835),(.446,r),(1.494,r),(1.615,r*.871)],102,28)
    # Recessed torsion housing above the wheel axes.
    prism(n,'y',[(1.956,4.158),(5.779,3.569),(7.574,2.546),(31.02,2.546),(35.916,4.352),(35.807,5.771),(2.512,5.796)],cy-.68,cy+.68,59,.058)
