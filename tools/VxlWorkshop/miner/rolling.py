"""Four large wheel stations under each short, broad track."""
from mkit import *
CY=(4.125,24.09)
R=3.561
Z0=4.175
NR=66
def path(l):
    # Continuous wrap with exactly one shoe per arc-length cell.
    u,v=WHEELS[0],WHEELS[-1];w=v-u;t=l%(w*2+2*R*pi)
    if t<w:return u+t,Z0-R,0.
    if t<w+pi*R:
        a=(t-w)/R;return v+R*sin(a),Z0-R*cos(a),a
    if t<2*w+pi*R:return v-(t-w-pi*R),Z0+R,pi
    a=(t-2*w-pi*R)/R+pi;return u+R*sin(a),Z0-R*cos(a),a
def length():return ((WHEELS[-1]-WHEELS[0])*2+2*pi*R)
def primary():
    for s,cy in zip((-1,1),CY):
        end,zh=flank(s)
        n=group('Track','Belt'+end,zh+'履带内带','Tracks',True)
        points=[path(x*length()/NR) for x in range(NR)]
        loft(n,[[(x+sin(t)*r,cy+h,z-cos(t)*r) for h,r in [(-3.632,.232),(3.632,.232),(3.632,-.151),(-3.632,-.151)]]
            for x,z,t in points],60,.017,True)
        side(n,[(10.435,3.831),(16.247,2.026),(30.243,2.052),(36.035,3.776),(33.082,6.837),(13.366,6.886)],cy,2.04,59,.113)
        for k,x in enumerate(WHEELS):
            n=group('Wheel','Core '+str(k+1)+end,zh+str(k+1)+' 号轮芯','Tracks',True)
            disk(n,(x,cy,Z0),Y,-2.919,2.919,3.158,60 if k==0 else 102,40,.112)
        side(n,[(8.18,7.93),(9.286,8.054),(10.454,8.396),(35.681,8.457),(37.453,7.925),
          (38.026,8.411),(36.05,9.092),(10.208,9.066),(8.094,8.497)],cy,7.9,93,.057)
def trim():
    for s,cy in zip((-1,1),CY):
        end,zh=flank(s)
        def node(key,title,cn):
            return group(key,title+end,zh+cn,'Tracks')
        axis=np.array([0,s,0])
        n=node('Track','Shoe','履带节和双人字筋')
        pin=node('Track','Pin','铰链、销轴与导向齿')
        pitch=length()/NR
        for i in range(NR):
            x,z,a=path(i*pitch+pitch*.5);c=cos(a);q=sin(a)
            def point(u,v,t):return np.array([x+c*u+q*t,cy+s*v,z+q*u-c*t])
            def block(n,u,v,t,sz,m,b=.026):
                box(n,point(u,v,t),sz,m,b,(0,-math.degrees(a),0))
            block(n,0,0,.131,(pitch*.931,7.404,.517),60,.056)
            # A staggered steel chevron. Raised strips meet the floor tangentially.
            for j in [-1,1]:
                block(n,.004,1.753*j,.426,(pitch*.761,3.251,.137),58,.022)
                loft(n,[[point(u+dx,j*v,h)for dx,h in [(-.141,.443),(.138,.443),(.071,.614),(-.128,.614)]]
                      for u,v in [(-.233,.053),(.071,1.864),(.155,3.211)]],100,.026)
                block(n,-.078,3.53*j,.4,(.457,.319,.245),55,.034)
                cyl(pin,point(.492,2.251*j,.0),point(.492,3.811*j,.0),.229,55,.016,10)
                block(pin,.046,3.777*j,-.031,(.667,.241,.49),100,.072)
                cyl(pin,point(.394,3.785*j,.016),point(.394,3.934*j,.016),.151,101,.009,10)
                cyl(pin,point(.394,3.928*j,.016),point(.394,3.952*j,.016),.079,59,.006,6)
                if s*j>0 and z<7:fastener(pin,point(-.114,3.892*j,-.006),axis*j,.083,55,None)
            block(n,.0,.0,.447,(.304,.289,.248),100,.031)
            # Guide horns run between the paired wheels.
            loft(pin,[[point(h*k,v*.235,r)for k,v in [(-1,-1),(-1,1),(1,1),(1,-1)]]
                      for h,r in [(.324,-.115),(.136,-.67)]],55,.022)
        for k,x in enumerate(WHEELS):
            n=node('Wheel','Dish %02d'%(k+1),'第 %d 轮组与检修盖'%(k+1))
            c=np.array([x,cy,Z0])
            def turn(prof,m,loop=False,seg=40):lathe(n,c,axis,prof,m,seg,loop)
            def cp(t,r,u):return c+[r*cos(t),s*u,r*sin(t)]
            if k==0:
                turn([(2.721,2.801),(2.806,3.02),(3.172,3.021),(3.277,2.873),
                      (3.272,2.663),(3.111,2.603),(2.856,2.616)],100,True,48)
                for j in range(20):
                    t=2*pi*j/20+.03
                    box(n,cp(t,3.098,3.166),(.489,.489,.41),55,.063,(0,-math.degrees(t),0))
            else:
                turn([(2.31,2.73),(2.514,3.204),(3.011,3.235),(3.169,3.103),(3.168,2.771),
                      (3.105,2.714),(2.877,2.638)],102,True,48)
                for rr in (2.91,3.071):
                    torus(n,c+axis*3.165,axis,rr,.022,58,44,6)
            turn([(2.795,2.672),(3.113,2.805),(3.274,2.762),(3.316,2.657),
                (3.308,2.404),(3.245,2.318),(3.064,2.042),(3.043,1.73),
                (3.071,1.403),(3.247,1.094),(3.283,.957),(3.294,.689)],91 if k!=0 else 93,seg=48)
            turn([(3.286,2.651),(3.345,2.684),(3.377,2.604),(3.345,2.517),(3.281,2.483)],100,True)
            turn([(3.134,1.302),(3.215,1.382),(3.269,1.246),(3.23,1.132)],55,True)
            turn([(3.143,1.09),(3.413,1.014),(3.506,.842),(3.588,.827),(3.637,.736),(3.713,.679)],89)
            torus(n,c+axis*3.576,axis,.81,.055,100,32,7)
            disk(n,c,axis,3.686,3.772,.549,90,20,.021)
            fastener(n,c+axis*3.759,axis,.262,100,94)
            screws(n,c+axis*3.331,axis,.987,8,.093,101,None,pi/8)
            for j in range(10):
                t=j*2*pi/10+k*.374
                # Cast ribs fading into the pressed steel dish.
                rr=unit([cos(t),0,sin(t)]);ed=np.cross(rr,axis)
                loft(n,[[c+rr*rad+axis*dist+ed*half*sign for dist,sign in
                     [(3.029,-1),(3.029,1),(u,1),(u,-1)]]
                     for rad,u,half in [(1.198,3.244,.109),(1.685,3.219,.173),(2.377,3.369,.149)]],90,.042)
                fastener(n,cp(t,2.112,3.245),axis,.108,101,55)
                a=t+pi/10
                if k in (0,3):
                    disk(n,cp(a,1.824,3.043),axis,-.036,.042,.248,100,16,.013)
                    disk(n,cp(a,1.824,3.043),axis,.031,.061,.203,62,16,.013)
                else:
                    fastener(n,cp(a,1.566,3.086),axis,.118,55,94)
            n=node('Axle','Swing %02d'%k,'第 %d 轮内侧摆臂'%(k+1))
            a=c-3.572*axis
            b=a+[1.733 if k!=3 else -1.534,-s*.127,1.563]
            disk(n,c,-axis,2.808,3.827,.998,93,28,.038)
            disk(n,c,-axis,2.831,3.159,2.396,92,32,.052)
            link(n,a,b,.695,.884,91,.073)
            lug(n,b,axis,1.587,.842,93)
            lug(n,a,axis,.705,.607,90)
            if k<3:
                u=(x+WHEELS[k+1])/2
                n=node('Axle','Guide '+str(k+1),'托带轮和摇臂 '+str(k+1))
                p=np.array([u,cy+2.594*s,6.209])
                disk(n,p,axis,-1.926,.811,1.068,102,28,.054)
                rim(n,p,axis,.739,.878,.954,.719,55,24,.026)
                disk(n,p,axis,.783,.967,.71,93,24,.032)
                screws(n,p+axis*.974,axis,.498,5,.089,100,None)
                fastener(n,p+axis*.964,axis,.181,100,55)
                link(n,p-axis*1.31,p-axis*1.31+[0,0,-2.874],.585,.648,100,.045,up=X)
        n=node('Track','Guard','履带上护板与检查踏步')
        for k,(x0,x1)in enumerate([(9.993,16.918),(17.003,23.857),(23.952,30.825),(30.929,36.022)]):
            u=(x0+x1)*.5;length0=x1-x0
            plate(n,(u,cy,9.166),(length0,7.816,.232),91,.26,.053)
            plate(n,(u,cy+s*3.904,8.743),(length0-.023,.179,.804),92,.135,.031,axis='y')
            for t in (-1,1):fastener(n,(u+t*(length0*.5-.401),cy+s*4.001,8.758),axis,.114,100,94)
            plate(n,(u,cy+s*2.955,9.305),(length0-.426,1.31,.094),117,.143,.021)
            if k in (0,3):
                for i in range(int(length0)-1):
                    box(n,(x0+.774+i,cy+s*2.963,9.394),(.151,1.126,.116),92,.032)
        for x,a in [(8.591,-1),(37.575,1)]:
            c=(x,cy,7.691)
            plate(n,c,(.223,7.694,1.448),102,.22,.036,axis='x',shift=(0,.08*a))
            plate(n,(x+a*.15,cy,8.132),(.227,7.837,.406),91,.125,.042,axis='x')
            for k in range(7):
                fastener(n,(x+a*.267,cy+(k-3)*1.124,8.128),(a,0,0),.103,100,None)
