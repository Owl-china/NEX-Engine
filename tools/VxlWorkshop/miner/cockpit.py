"""Faceted but convex dark canopy. Belt, ribs and glass share the same loft."""
from mkit import *
def cab(name,cn,p=False):return group('Cab',name,cn,'Cab',p)
# X, lower belt, half-width, crown. The glazing is a compound surface.
stations=[(37.13,11.393,7.32,19.811),(38.829,10.707,9.127,22.169),
    (41.94,10.428,10.809,22.891),(45.31,10.464,10.996,22.768),
    (49.15,10.732,9.145,19.771),(51.985,10.883,6.933,15.223)]
def arch(x,t,lift=0.0):
    xx=np.array(stations).T
    b,w,h=[np.interp(x,xx[0],a) for a in xx[1:]]
    a=radians(t);q=sin(a);z=cos(a)
    return np.array([x,14.177+(w+lift)*np.sign(q)*abs(q)**.865,b+(h-b+lift)*max(0,z)**.822])
def dome(n,xx,t0,t1,r1,r2,m,count=7,b=.0):
    ts=np.linspace(t0,t1,count+1)
    loft(n,[[arch(x,t,r1)for t in ts]+[arch(x,t,r2)for t in ts[::-1]]for x in xx],m,b)
def primary():
    n=cab('Cab shell','拱形驾驶舱骨架',True)
    loft(n,[[arch(x,t,-.14)for t in np.linspace(-90,90,31)]for x,b,w,h in stations],95,.056)
    n=cab('Canopy','曲面分区玻璃',True)
    for a,b in zip(stations[1:-1],stations[2:]):
        x0=a[0]+.073;x1=b[0]-.073
        for j,(t0,t1) in enumerate([(-86,-53),(-53,-18),(-18,18),(18,53),(53,86)]):
            dome(n,np.linspace(x0,x1,4),t0+.65,t1-.65,-.175,.018,141 if j in (0,4) else 140,6)
    n=cab('Nose glass','前窗与仪表下缘',True)
    plate(n,(51.613,14.176,12.373),(1.13,13.644,3.939),95,1.037,.142,axis='x',taper=(1.927,.541))
    plate(n,(45.21,14.171,10.764),(13.877,17.936,1.24),95,2.276,.158,taper=(-.285,-1.416))
    side(n,[(37.086,10.295),(39.372,8.125),(45.906,7.53),(49.641,9.363),(50.196,10.674),(37.115,14.418)],14.164,15.372,94,.123)
def trim():
    n=cab('Window framing','座舱弧形窗框、橡胶压条和紧固件')
    # Each seal uses the same parameter domain as the canopy.
    for i,(x,b,w,h) in enumerate(stations[1:]):
        a=max(37.17,x-.201);e=min(x+.202,51.983)
        dome(n,[a,e],-89.75,89.75,-.301,.096,102,36)
        dome(n,[a+.041,e-.036],-87.811,87.811,.054,.2,94 if i else 91,36)
        for t in [-71,-35,0,35,71]:
            normal=unit(arch(x,t,.879)-arch(x,t,0))
            fastener(n,arch(x,t,.202),normal,.085,100,None)
    for angle0 in (-86,-53,-18,18,53,86):
        xs=np.linspace(38.331,51.964,29)
        dome(n,xs,angle0-1.227,angle0+1.227,-.25,.142,95,3)
        dome(n,xs,angle0-.537,angle0+.537,.124,.22,93,2)
    dome(n,[37.631,38.929],-89.9,89.9,-.36,.25,93,32,.038)
    dome(n,[38.295,38.65],-89.1,89.1,.231,.374,100,32,.031)
    n=cab('Roof','驾驶舱检修顶盖与潜望镜')
    plate(n,(42.487,14.189,22.777),(6.304,5.529,.403),94,.672,.1)
    plate(n,(42.528,14.204,23.028),(5.929,5.217,.229),91,.634,.064)
    c=np.array([42.023,14.197,23.099])
    disk(n,c,Z,-.077,.171,2.212,93,40,.052)
    disk(n,c,Z,.101,.264,2.084,55,40,.042)
    disk(n,c,Z,.238,.393,2.007,90,40,.043)
    rim(n,c,Z,.358,.446,1.911,1.756,100,36,.021)
    screws(n,c+[0,0,.415],Z,1.596,12,.081,100,None)
    handle(n,c+[0,-.75,.406],c+[0,.75,.406],Z,.293,.082,100)
    hinge(n,(40.018,13.26,23.356),(40.018,15.148,23.356),.163,92,5)
    plate(n,(45.093,14.191,23.104),(1.202,4.41,.851),92,.273,.074,shift=(-.261,0),taper=(.087,.489))
    plate(n,(45.594,14.191,23.106),(.107,3.584,.441),95,.106,.038,axis='x')
    for i in range(3):
        plate(n,(45.674,12.995+i*1.191,23.099),(.074,1.042,.31),105,.044,.016,axis='x')
    for s in [-1,1]:
        a=(0,s,0)
        y=lambda off:14.171+s*off
        # Flush hinges at the sides, framed sensor above the triangular boom.
        n=cab('Hinge '+str(s),'驾驶舱侧铰链和雨檐 '+str(s))
        dome(n,[39.371,41.92,45.273],min(70*s,87*s),max(70*s,87*s),-.026,.228,94,7)
        for x1,x2 in [(39.763,41.016),(42.403,44.932)]:
            hinge(n,arch(x1,73*s,.241),arch(x2,73*s,.242),.142,90,3)
        rail(n,[arch(x,59*s,.338) for x in (40.28,40.48,41.84,44.918)],.077,100)
        for x in (40.28,44.918):disk(n,arch(x,59*s),a,-.213,.381,.145,55,12,.016)
        n=cab('Wiper '+str(s),'前窗刮臂与喷嘴 '+str(s))
        # Follow the curve rather than spanning the compound surface by a chord.
        start=arch(49.147,50.721*s,.289)
        u=unit(arch(49.147,50.721*s,1)-start)
        disk(n,start,u,-.283,.104,.209,55,16,.028)
        fastener(n,start+u*.114,u,.113,101,None)
        p=[arch(x,t*s,.366)for x,t in [(49.147,50.721),(49.233,48.121),(49.726,40.214),(50.02,32.83)]]
        rail(n,p,.072,95)
        ts=np.linspace(21.,48.,12)
        tube(n,[arch(50.024,t*s,.248)for t in ts],.088,95,8)
        tube(n,[arch(50.024,t*s,.166)for t in ts],.048,102,7)
    optical_bar()

def optical_bar():
    for s in [-1,1]:
        y=lambda off:14.171+s*off
        n=cab('Brow '+str(s),'采集头前缘与双联工作灯 '+str(s))
        plate(n,(51.977,y(4.702),11.98),(.829,3.825,1.906),92,.348,.08,axis='x')
        plate(n,(52.386,y(4.706),11.999),(.211,3.487,1.565),95,.27,.047,axis='x')
        for j in [-.739,.739]:
            lamp(n,(52.557,y(4.704+j),11.991),X,.507,112 if j<0 else 115)
        for j in [-1.48,-.01,1.48]:
            box(n,(52.861,y(4.704+j),11.99),(.143,.143,1.651),93,.032)
        plate(n,(52.163,y(4.706),12.946),(1.666,3.961,.181),90,.137,.038)
    n=cab('Sensor','中置测距器与采集头监视镜')
    plate(n,(52.203,14.165,12.314),(.587,4.691,1.941),94,.344,.071,axis='x')
    plate(n,(52.478,14.164,12.334),(.338,4.312,1.648),93,.315,.06,axis='x')
    plate(n,(52.696,14.164,12.38),(.218,3.842,1.26),95,.231,.037,axis='x')
    for k,y in enumerate([12.947,14.13,15.335]):
        c=(52.788,y,12.39)
        r=.362 if k!=1 else .524
        rim(n,c,X,-.015,.232,r,r*.77,100,24,.021)
        disk(n,c,X,-.046,.145,r*.757,105,24,.022)
        disk(n,c,X,.124,.16,r*.38,114,22,.012)
    plate(n,(52.854,14.136,13.261),(1.428,4.703,.18),91,.178,.032)
