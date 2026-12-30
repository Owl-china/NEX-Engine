from parts import *
from config import revised,mounted
from trackpath import route,wheel_centers
def running(name,cn,s):
    return part('Hull',name+(' L' if s==1 else ' R'),('左' if s==1 else '右')+cn,'Running')
def axle(s,k,x,z,r,drive=False,idler=False):
    n=running(('Sprocket' if drive else 'Idler' if idler else 'Wheel')+f' {k:02}',('主动轮' if drive else '诱导轮' if idler else '负重轮')+str(k),s)
    # Outer tyre, two retaining lips, cast rim, recessed dish and removable hub.
    y=15+s*11.7;c=np.array([x,y,z]);ax=np.array([0,s,0])
    def turn(prof,m,closed=False,seg=32):lathe(n,c,ax,[(d,t*r)for d,t in prof],m,seg,closed)
    if not drive:
        turn([(-.35,.74),(-.35,.945),(-.26,1.),(.88,1.),(.965,.962),(.975,.914),(.94,.896),(.935,.72)],102,True,36)
        turn([(.938,.877),(.958,.868),(.967,.837),(.947,.821)],58,True)
        turn([(.88,.821),(.984,.861),(1.044,.842),(1.044,.80),(.98,.779),(.926,.770)],100,True)
    else:
        for i in range(14):
            t=i*2*pi/14
            box(n,c+np.array([r*.963*cos(t),.49*s,r*.963*sin(t)]),(.35,1.06,.345),60,.058,(0,-math.degrees(t),0))
        turn([(-.4,.61),(-.4,.88),(.87,.88),(.938,.85),(.938,.788)],100,True)
        turn([(.89,.864),(.95,.839),(.976,.795),(.941,.784)],55,True)
    turn([(-.44,.811),(.95,.805),(.991,.762),(.95,.72),(.773,.662),(.72,.605),(.71,.479),(.73,.415),(.884,.342),(.964,.286),(.985,.25)],92,False,36)
    turn([(.768,.718),(.96,.727),(1.02,.712),(1.015,.679),(.87,.651),(.797,.646)],55,True,36)
    turn([(.711,.429),(.819,.438),(.887,.40),(.815,.367)],93,True)
    if drive or idler:
        for i in range(8):
            t=i*pi/4
            off=np.array([r*.532*cos(t),s*.715,r*.532*sin(t)])
            disk(n,c+off,ax,-.03,.066,r*.105,100,12,.012)
            disk(n,c+off,ax,.061,.082,r*.078,62,12,0)
            t+=pi/8
            fastener(n,c+np.array([r*.53*cos(t),.733*s,r*.53*sin(t)]),ax,.099,101,94)
    else:
        screws(n,c+.735*ax,ax,r*.525,10,.099,100,94,pi*k/10)
        for u in range(5):
            a=u*2*pi/5+pi*(k+1)/10
            pt=c+np.array([r*.61*cos(a),s*.75,r*.61*sin(a)])
            disk(n,pt,ax,-.024,.038,.078,60,9,0)
    turn([(.833,.354),(.954,.355),(.997,.337),(1.014,.283),(1.10,.264),(1.23,.25),(1.284,.206)],90)
    turn([(1.207,.251),(1.245,.257),(1.26,.253),(1.271,.226)],100,True)
    disk(n,c,ax,1.266,1.307,r*.166,92,20,.02)
    screws(n,c+1.001*ax,ax,r*.302,6,.067,101)
    if drive or idler:
        disk(n,c,ax,1.30,1.37,.205,100,8,.02)
        disk(n,c,ax,1.369,1.38,.097,60,6,0)
    else:fastener(n,c+1.302*ax,ax,.102,54,93)
    # Torsion arm and inner rim on the return side.
    inner=c-ax*3.84
    disk(n,inner,ax,-.085,1.274,r*.778,59,20,.025)
    disk(n,inner,ax,-.116,.13,r*.62,55,20,.035)
    disk(n,inner,ax,-.154,.14,r*.313,94,16,.034)
    if not mounted or idler:link(n,inner-.06*ax,inner+[-1.6,0,1.47],.43,.56,59,.052)
def belt(s):
    # Continuous arclength distribution. Pads turn onto the idler and are not stamped in X.
    y=15+s*10.5
    path=route()
    seg=np.linalg.norm(np.diff(path,axis=0),axis=1)
    points=np.r_[0,np.cumsum(seg)]
    length=points[-1];count=round(length/1.064);pitch=length/count
    def pos(d):
        return np.array([np.interp(d%length,points,path[:,k]) for k in (0,1)])
    n=running('Track | Links','履带与铰链',s)
    for j in range(count):
        p=pos((j+.5)*pitch)
        tx,tz=unit(pos((j+.92)*pitch)-pos((j+.08)*pitch))
        # Clockwise in X/Z, tread contact outward.
        a=math.degrees(math.atan2(tz,tx))
        def pt(t=0,q=0,r=0):return np.array([p[0]+tx*t+tz*r,y+q*s,p[1]+tz*t-tx*r])
        def pad(t,q,r,dims,m,b=.015):
            box(n,pt(t,q,r),dims,m,b,(0,-a,0))
        pad(0,0,.007,(pitch*.906,5.045,.425),60,.039)
        if p[1]<5.3 or (revised and p[0]<9.72):
            for o in (-1,1):
                pad(-.03,1.212*o,.212,(pitch*.73,1.914,.196),102,.036)
                pad(-.194,2.337*o,.174,(pitch*.28,.43,.234),100,.028)
                pad(.05,0,.212,(pitch*.52,.308,.202),55,.022) if o==1 else None
            # Centre guide horn on the return path.
            if p[1]>1.6 and (p[0]<5 or p[0]>35):pad(0,0,-.391,(pitch*.59,.34,.492),60,.038)
        for o in [-1,1]:
            cyl(n,pt(.461,o*2.053,.0),pt(.461,o*2.563,.0),.186,55,0,9)
            if o==1:
                cyl(n,pt(.461,2.54,0),pt(.461,2.61,0),.107,101,0,8)
                pad(-.026,2.538,.006,(pitch*.571,.134,.365),55,.043)
                pad(-.069,2.603,.005,(pitch*.301,.039,.13),103,0)
for s in (-1,1):
    belt(s)
    for k,(x,z,r) in enumerate(wheel_centers):
        axle(s,k,x,z,r,k==0,k==7)
