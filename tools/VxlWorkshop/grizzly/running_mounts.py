"""Inboard running gear, expressed in the same axle frame as the shoe path."""
from parts import *
from trackpath import wheel_centers

def build(s):
    def name(key,cn):
        return part('Hull','Mount | '+key+(' L' if s>0 else ' R'),('左' if s>0 else '右')+cn,'Running')
    def y(o):return 15+s*o
    def p(x,o,z):return np.array([x,y(o),z])
    def web(n,profile,lo,hi,m,bevel=.038):
        prism(n,'y',profile,y(lo),y(hi),m,bevel)
    inward=np.array([0,-s,0])
    up=np.array([0,0,1])
    def turned(n,c,prof,m,seg=32):
        lathe(n,c,inward,prof,m,seg,b=.012)
    def eye(n,c,r,d,m=90,pins=0):
        disk(n,c,inward,-d*.59,d*.54,r,m,28,.029)
        rim(n,c,inward,d*.46,d*.61,r*.92,r*.67,100,28,.012)
        disk(n,c,inward,d*.54,d*.74,r*.669,55,20,.012)
        disk(n,c,inward,d*.697,d*.84,r*.443,101,8,.012)
        disk(n,c,inward,d*.825,d*.857,r*.197,60,6,.0)
        if pins:
            screws(n,c+inward*d*.618,inward,.806*r,pins,r*.099,101,None,pi/pins)
    # Outside cheeks of the fixed drive bearing. The visible cover is bolted
    # to the triangular web carrying the sprocket shaft, not to the moving arm.
    x,z,_=wheel_centers[0]
    n=name('Final drive','终传动固定轴承座与加强筋')
    c=p(x,6.498,z)
    disk(n,c,inward,-1.311,.215,.612,55,32,.043)
    turned(n,c,[(-.244,.982),(-.016,.997),(.115,.903),(.246,.746),(.269,.697),(.313,.684)],92)
    rim(n,c,inward,.118,.213,.924,.729,100,40,.018)
    rim(n,c,inward,.249,.324,.681,.622,55,36,.014)
    disk(n,c,inward,.268,.37,.579,90,28,.028)
    disk(n,c,inward,.351,.404,.247,94,12,.012)
    fastener(n,c+inward*.403,inward,.14,101,55)
    screws(n,c+inward*.22,inward,.826,9,.085,101,None,.1)
    web(n,[(1.746,7.367),(2.881,5.391),(3.287,5.491),(5.341,6.968),
           (5.743,7.432),(5.054,7.644),(2.029,7.611)],6.53,6.753,91,.054)
    web(n,[(2.399,7.237),(2.939,5.811),(3.407,5.823),(4.93,7.129),(4.471,7.267)],6.45,6.586,93,.044)
    for q,r in [((1.987,7.517),(2.749,5.057)),((5.974,7.432),(3.92,5.018))]:
        link(n,p(q[0],6.524,q[1]),p(r[0],6.491,r[1]),.245,.221,90,.045)
    for x0 in (2.325,3.683,5.28):fastener(n,p(x0,6.429,7.157),inward,.118,101,93)

    # The torsion carrier continues forward into the existing transverse floor.
    # A second cheek and gussets support the loaded, exposed rear journal.
    x,z,r=wheel_centers[1]
    u=x+2.363;h=z+1.986
    n=name('Carrier','后悬挂箱梁与扭杆支座')
    web(n,[(5.494,7.629),(5.494,6.615),(6.416,6.075),(8.871,5.779),
           (9.278,4.418),(9.975,3.668),(11.313,3.761),(12.646,5.08),
           (12.647,7.711)],6.239,7.667,92,.081)
    web(n,[(5.802,7.573),(6.094,6.446),(9.358,6.115),(10.437,5.513),
           (10.647,6.87),(9.34,7.52)],5.981,6.397,91,.058)
    link(n,p(9.761,6.193,4.867),p(9.177,6.194,6.412),.382,.545,90,.049)
    web(n,[(9.235,5.567),(9.465,4.169),(10.012,3.626),(10.864,3.788),
           (11.249,4.871),(10.412,6.063),(9.448,6.2)],6.073,6.424,90)
    for j in range(3):
        fastener(n,p(7.399+j*1.085,5.949,6.674-j*.118),inward,.112,101,94)
    c=p(u,6.315,h)
    disk(n,c,inward,-1.116,.471,1.008,93,32,.053)
    rim(n,c,inward,.298,.499,.961,.689,100,36,.022)
    screws(n,c+inward*.523,inward,.84,9,.089,101,None,.35)
    # Forged arm between the rocker and the wheel spindle, with an open central
    # space above the tyre. The pivots remain readable at the rear 3/4 angle.
    n=name('Rocker','后负重轮扭杆摆臂和轮心套筒')
    a=p(x,6.022,z);b=p(u,6.022,h)
    disk(n,a,inward,-1.929,.281,.536,55,28,.029)
    turned(n,a,[(-1.239,.662),(-1.109,.776),(-.881,.769),(-.46,.565),(-.232,.571)],92)
    rim(n,a,inward,-1.107,-.952,.817,.633,100,36,.027)
    disk(n,b,inward,-.739,.286,.552,55,28,.027)
    def strip(a,b,offset,r0,r1,width,m):
        d=unit(b-a);v=unit(np.cross(d,inward))
        loft(n,[[pt+inward*(offset+i*width)+v*k*r for i,k in
                [(-1,-.75),(-.71,-1),(.71,-1),(1,-.75),(1,.75),(.71,1),(-.71,1),(-1,.75)]]
              for pt,r in [(a,r0),(a+.365*(b-a),.826*r0),(b,r1)]],m,.029)
    strip(a,b,0,.519,.683,.236,89)
    strip(a+.431*unit(b-a),b-.455*unit(b-a),.218,.329,.454,.082,93)
    for i in [-1,1]:
        v=unit(np.cross(b-a,inward))
        link(n,a+unit(b-a)*.118+inward*.217+i*.364*v,
            b-unit(b-a)*.149+inward*.217+i*.511*v,.126,.144,90,.023)
    eye(n,a,.704,.702,90,7)
    eye(n,b,.718,.738,90,7)

    # Coaxial telescopic damper, floating bushings at each end and a boot
    # protecting the rod. Its upper eye is through-pinned to a frame clevis.
    n=name('Damper','后负重轮减振器与防尘套')
    low=p(x+.571,5.389,z+.515);high=p(6.436,5.389,6.628)
    d=unit(high-low);length=float(np.linalg.norm(high-low))
    for pt,r in [(low,.343),(high,.41)]:
        disk(n,pt,inward,-.91,.071,r*.79,55,24,.024)
        eye(n,pt,r,.46,91)
    for off in (5.097,5.699):
        web(n,[(5.904,7.73),(5.968,6.604),(6.139,6.296),(6.538,6.109),(6.946,6.358),
               (7.126,7.591)],off-.093,off+.093,90,.039)
    plate(n,p(6.467,5.767,7.608),(1.458,1.859,.305),92,.15,.04)
    disk(n,low,d,.168,length-.19,.163,101,20,.017)
    disk(n,low,d,.243,.558,.241,93,20,.023)
    for j in range(5):
        disk(n,low,d,.549+j*.082,.618+j*.082,.225-.005*j,102,16,.012)
    lathe(n,high,-d,[(.218,.156),(.469,.309),(.574,.338),(1.999,.338),(2.12,.295),
                      (2.25,.295),(2.303,.214)],89,28,b=.017)
    for d1,d2,r,m in [(.544,.717,.371,55),(.64,.731,.38,100),(1.837,1.996,.366,93),
                       (1.981,2.082,.352,100),(2.233,2.324,.283,55)]:
        disk(n,high,-d,d1,d2,r,m,22,.012)
    flex(n,[high+[.042,0,.122],high+[.471,s*.12,.325],p(7.442,5.861,7.171),
            p(8.009,5.963,6.87),p(8.479,6.214,6.424)],.061,102,8,4)
    # Additional inboard axle links, continued into the buried hull-side mounts.
    n=name('Trailing arms','中前段负重轮扭杆摆臂')
    for k,(x,z,r) in enumerate(wheel_centers[2:-1],2):
        a=p(x,7.393,z);b=p(x+1.741,7.393,z+1.676)
        link(n,a,b,.465,.677,92,.042)
        disk(n,a,inward,-.566,.236,.487,92,22,.047)
        disk(n,b,inward,-.43,.829,.651,93,22,.042)
        for pt in (a,b):fastener(n,pt+inward*.24,inward,.226,100,55)
