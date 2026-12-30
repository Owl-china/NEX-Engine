"""CMIN / 02. Deployed Chronosphere module, following Westwood plate C062.
X = forward. Geometric openings reveal a recessed dielectric. The outer cowl
is locked in its retracted pose. The collector still runs on its original axle.
"""
from mkit import *
from cockpit import cab, optical_bar
from field import ORIGIN,SLOTS
C=np.array(ORIGIN)

def ball(t,v,r):
    a,b=map(radians,(t,v))
    return C+r*np.array([cos(a)*cos(b),cos(a)*sin(b),sin(a)])

def cap(n,v0,v1,rows,m,sub=40,bevel=0):
    # Annular solid on a double-curved cap. t,r pairs form the section.
    loft(n,[[ball(t,v,r) for t,r in rows] for v in np.linspace(v0,v1,sub+1)],m,bevel)

def quarter(n,r0,r1,z0,z1,m,b=.03):
    trim_arc(n,C,Z,r0,r1,z0,z1,radians(-90.6),radians(90.6),m,72,b)

def hoop(n,x0,x1,r0,r1,m,a=0,b=180,k=56,edge=.034):
    # Stepped guide seats taper inboard where the casing meets the trunnions.
    loft(n,[[spoke(x0,t,r0),spoke(x0,t,r1),spoke(x1,t,r1),spoke(x1,t,r0)]
            for t in np.linspace(a,b,k+1)],m,edge)

def spoke(x,t,r):
    a=radians(t)
    u=min(1.,max(0.,(min(t,180.-t)-1.5)/16.))
    seat=r-max(0.,r-8.96)*.767*(1.-u*u*(3.-2.*u))
    return np.array([x,C[1]+seat*cos(a),C[2]+r*sin(a)])

def ray(t):
    a=radians(t)
    return np.array([0,cos(a),sin(a)])

def sphere_plate(n):
    cols=len(SLOTS[0]);rows=len(SLOTS);sub=3
    assert all(len(row)==cols for row in SLOTS)
    assert any(row!=row[::-1] for row in SLOTS)
    for y in range(rows-1):
        for x in range(cols-1):
            patch=SLOTS[y][x:x+2]+SLOTS[y+1][x:x+2]
            if patch in ('#..#','.##.'):
                raise ValueError('Diagonal void produces a non-manifold corner.')
    def gap(i,j):
        return SLOTS[j][i]=='#'
    used={(x,y) for x in range(cols*sub) for y in range(rows*sub) if not gap(x//sub,y//sub)}
    verts=[];faces=[];ids={}
    def corner(x,y,l):
        key=(x,y,l)
        if key not in ids:
            az=-89.22+178.44*x/(cols*sub)
            t=.31+73.6*y/(rows*sub)
            ids[key]=len(verts)
            verts.append(ball(t,az,9.105+l*.385))
        return ids[key]
    for i,j in sorted(used):
        qs=((i,j),(i+1,j),(i+1,j+1),(i,j+1))
        lo=[corner(*p,0)for p in qs];hi=[corner(*p,1)for p in qs]
        faces.extend([hi,lo[::-1]])
        for k,off in enumerate(((0,-1),(1,0),(0,1),(-1,0))):
            if (i+off[0],j+off[1])not in used:
                h=(k+1)%4
                faces.append((lo[k],lo[h],hi[h],hi[k]))
    mesh(n,verts,faces,93,.043)

def primary():
    n=cab('Keel','传送仪下部承力架与采集传感器底座',True)
    side(n,[(37.086,10.295),(39.372,8.125),(45.906,7.53),(49.641,9.363),
            (50.196,10.674),(49.852,12.102),(37.115,14.418)],14.164,15.372,94,.123)
    plate(n,(44.84,14.171,10.804),(13.326,17.493,1.38),95,2.19,.144,taper=(-.218,-1.016))
    plate(n,(48.73,14.174,11.986),(7.517,14.511,2.794),94,1.822,.103,taper=(.17,-.19))
    plate(n,(41.39,14.174,12.421),(8.567,18.374,2.67),93,.866,.083)
    # D-shaped sill below the stationary quarter sphere.
    quarter(n,5.67,9.21,-1.577,-.62,94,.091)
    quarter(n,6.21,9.664,-.822,.221,92,.064)
    n=cab('Reactor','超时空发生器内芯与承托环',True)
    hoop(n,37.306,43.482,.291,8.665,95,-1.5,181.5,64,.045)
    plate(n,(38.441,14.174,15.173),(2.804,13.495,8.362),94,2.517,.129,axis='x')
    # Subsurface removed from the tangent on all sides, with a lip seated in the sill.
    profile=[(-1.45,7.135)]+[(t,9.146)for t in np.linspace(-1.45,88.9,38)]+[(88.9,7.135)]
    cap(n,-90.5,90.5,profile,146,84)
    n=cab('Openwork','整体非对称镂空球罩',True)
    sphere_plate(n)
    n=cab('Crown','球罩顶弧与定位盖',True)
    upper=[(74.19,9.018)]+[(t,9.495)for t in np.linspace(74.19,89.52,11)]+[(89.52,8.865)]
    cap(n,-90.84,90.84,upper,92,48,.019)
    disk(n,C+[.19,0,0],Z,9.12,9.535,.692,94,28,.039)
    n=cab('Travel cover','后收的弧形滑罩与导轨支承',True)
    hoop(n,36.981,39.432,7.169,9.953,92,-1.8,181.8,64,.108)
    hoop(n,37.098,39.113,8.295,10.093,90,10,170,50,.099)
    hoop(n,37.297,39.086,9.432,10.462,89,24,156,46,.094)
    hoop(n,42.422,43.496,7.853,9.768,92,-1.38,181.38,68,.068)
    hoop(n,42.664,43.237,9.432,9.96,90,7,173,62,.061)

def trim():
    optical_bar()
    n=cab('Seal','球罩分界金属密封、挡尘圈及压块')
    for ri,ro,a,b,m in [(9.044,9.718,-.899,-.698,95),(9.384,9.794,-.591,-.244,100),
                         (9.309,9.757,-.154,.066,91),(9.362,9.526,.036,.352,94)]:
        quarter(n,ri,ro,a,b,m,.027)
    for side0 in (-1,1):
        for j in range(7):
            a=side0*(6.128+j*12.71)
            axis=np.array([cos(radians(a)),sin(radians(a)),0])
            base=C+axis*9.674+[0,0,-.419]
            disk(n,base,axis,-.061,.153,.16,94,12,.016)
            fastener(n,base+axis*.16,axis,.1,101,None)
    # Rivets use only the metal lands left by the asymmetrical pattern.
    for x,y in ((0,1),(3,0),(6,1),(10,0),(13,0),(17,0),(20,0),(24,0),
                (0,4),(24,4),(4,6),(15,5),(19,8),(2,10),(14,10),(23,10)):
        assert SLOTS[y][x]=='.'
        center=ball(.31+73.6*(y+.5)/len(SLOTS),-89.22+178.44*(x+.5)/len(SLOTS[0]),9.478)
        fastener(n,center,unit(center-C),.102,100,95)
    # A continuous silver lip, then the field nodes and the stacked sliding cowl.
    n=cab('Shutter guides','滑罩弧形导轨、止口与锁定夹')
    for x0,x1,lo,hi,m in [(37.31,37.55,9.657,10.114,94),(38.64,39.24,9.298,10.113,91),
          (39.053,39.322,9.844,10.24,100),(39.35,39.56,8.55,9.926,95),
          (39.479,39.636,8.961,9.744,145),(42.234,42.536,8.688,9.722,94),
          (42.441,42.658,9.36,9.869,100),(43.22,43.496,9.372,9.846,101),
          (43.411,43.591,9.341,9.633,94)]:
        hoop(n,x0,x1,lo,hi,m,1,179,64,.023)
    for j in range(10):
        a=6.116+j*16.776
        hi=10.632 if 26<a<153 else 10.011
        hoop(n,37.182,39.018,9.503,hi,89 if j%3 else 90,a,a+15.83,8,.063)
        for x in [37.495,38.735]:
            for t in (a+2.244,a+13.62):
                fastener(n,spoke(x,t,hi-.012),ray(t),.094,100,94)
        t=a+8.09
        hoop(n,42.621,43.233,9.583,10.041,91,t-7.78,t+7.78,8,.027)
        fastener(n,spoke(42.923,t,10.029),ray(t),.1,101,94)
    centers=np.linspace(21.,159.,7)
    n=cab('Field bus','能量环内衬、双侧汇流管及陶瓷隔离带')
    for x,r,m,size in [(40.235,8.994,100,.204),(40.976,9.019,146,.336),(41.714,8.994,100,.204)]:
        rail(n,[spoke(x,t,r)for t in np.linspace(2,178,46)],size,m)
    for i,t in enumerate(centers):
        n=cab('Field ball %02d'%(i+1),'弧形放电环节点 %02d'%(i+1))
        axis=ray(t)
        center=spoke(40.98,t,9.456)
        disk(n,center,axis,-1.129,-.194,1.513,94,32,.055)
        rim(n,center,axis,-.523,.036,1.473,1.084,101,36,.045)
        rim(n,center,axis,-.133,.144,1.396,1.149,104,36,.024)
        squash(n,center,(1.167,1.255,1.255),147,32,18)
        # Two thin meridian retaining straps around each glass bulb.
        for a in (0,pi*.5):
            tang=np.array([1.,0,0])
            wing=unit(np.cross(axis,tang))
            plane=tang*cos(a)+wing*sin(a)
            rail(n,[center+axis*(1.277*cos(u))+plane*(1.242*sin(u))for u in np.linspace(-1.566,1.566,17)],.058,100)
        disk(n,center,axis,1.149,1.312,.338,94,20,.026)
        disk(n,center,axis,1.286,1.367,.232,100,16,.017)
    for s in (-1,1):
        suffix,zh=flank(s)
        n=cab('Guide'+suffix,zh+'侧滑轨托座、缓冲杆与电缆')
        y=C[1]+s*8.915
        plate(n,(40.105,y,13.943),(6.108,1.287,1.897),92,.253,.074)
        plate(n,(40.12,y,14.936),(5.891,1.31,.223),100,.212,.033)
        disk(n,(39.13,y,14.282),X,-.892,3.742,.268,93,24,.039)
        for x in (37.86,42.795):
            plate(n,(x,y,14.206),(.735,1.401,1.863),90,.157,.039)
            fastener(n,(x,y,15.135),Z,.181,101,93)
        rail(n,[(36.825,C[1]+s*8.615,12.847),(37.356,y,12.403),(39.48,y,12.692),
                (41.43,y,12.652),(42.114,C[1]+s*8.446,13.516)],.139,102)
