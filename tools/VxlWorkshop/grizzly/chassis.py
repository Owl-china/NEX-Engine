from parts import *
from config import revised,mounted
def hull(key,cn,at='Chassis',layer='Detail'):
    return part('Hull',key,cn,at,layer)
def wing(s):
    ext= (' L' if s==1 else ' R')
    zt=('左翼' if s==1 else '右翼')
    def y(o):return 15+s*o
    dy=(0,s,0)
    def side(n,a,b,c,d,th,t,m,r=.143,be=.036,ang=0):
        plate(n,((a+b)*.5,y(t),(c+d)*.5),(b-a,th,d-c),m,r,be,ang,axis='y')
    n=hull('Shield | Lockboxes'+ext,zt+'主裙板与铰链')
    if revised:
        from aft import lip
        lip(n,s)
    for i,x in enumerate((4.31,8.746,13.174,17.611)):
        if revised and i<2:continue
        side(n,x-2.205,x+2.205,4.9,9.793,.163,15.043,94,.175)
        side(n,x-2.151,x+2.151,5.065,9.726,.282,15.182,90 if i!=1 else 91,.201,.057)
        side(n,x-2.023,x+2.023,4.78,5.409,.161,15.212,58,.116)
        # Separate stamped top and bottom beds avoid a row of plain cuboids.
        side(n,x-1.87,x+1.87,5.909,8.942,.105,15.316,92,.234,.023)
        side(n,x-1.793,x+1.793,6.018,8.886,.107,15.374,90 if not i%2 else 91,.222,.025)
        for z in (6.563,8.077):
            side(n,x-1.625,x+1.625,z-.112,z+.112,.122,15.453,89,.089,.033)
        for a in [-1,1]:
            u=x+1.337*a
            box(n,(u,y(15.41),9.078),(.399,.139,.803),93,.049)
            box(n,(u,y(15.425),9.119),(.259,.174,.497),55,.024)
            hinge(n,(u-.39,y(15.408),9.468),(u+.39,y(15.408),9.468),.129,91)
            for z in (5.277,8.924):fastener(n,(u,y(15.465 if z>6 else 15.318),z),dy,.106,100,None)
        plate(n,(x,y(14.78),9.914),(4.347,1.044,.242),89,.116,.037)
        if i in (0,3):
            handle(n,(x-.842,y(15.457),7.448),(x+.842,y(15.457),7.448),dy,.202,.061,100)
    n=hull('Shield | Code 23'+ext,zt+'可换色识别板')
    for k,(u,v,a,b) in enumerate([(19.95,23.81,15,15),(23.88,27.44,15,14)]):
        for delta,m in ((.0,25),(.115,23)):
            loft(n,[[(x,y(offset+delta+q),z) for q,z in [(-.042,5.63+delta),(.113,5.93+delta),(.151,9.07),(-.044,9.73),(-.205,9.66),(-.236,5.63+delta)]] for x,offset in [(u+delta*.48,a),(v-delta*.48,b)]],m,.042)
        for x,off in [(u+.29,a),(v-.29,b)]:
            for z in (6.078,8.853):
                adj=off+(.23 if z<7 else .264)+(0 if a==b else (-.081 if off==a else .081))
                fastener(n,(x,y(adj),z),dy,.112,92,25)
        side(n,u+.081,v-.081,5.19,5.765,.217,(a+b)*.5-.225,58,.093,.02) if k==0 else None
    for x in (21.42,21.97):
        loft(n,[[(x+dx,y(f+q),z) for dx,q in [(-.118,-.019),(.118,-.019),(.118,.012),(-.118,.012)]] for f,z in [(15.223,5.981),(15.27,9.052),(15.066,9.706)]],110,0)
    n=hull('Shield | Bow'+ext,zt+'前斜裙与牵引索')
    side(n,27.542,38.214,5.816,8.873,.159,14.046,94,.28,.046)
    for a,b in [(27.637,34.478),(34.565,38.234)]:
        side(n,a,b,5.89,8.982,.27,14.193,90,.234,.06)
        side(n,a+.097,b-.097,5.553,6.13,.174,14.122,58,.086)
        for x in (a+.313,b-.313):
            for z in (6.284,8.789):fastener(n,(x,y(14.332),z),dy,.123,100,94)
    # A trio of recessed slots in the original diagonal location.
    for j in range(3):
        x=35.58+.744*j
        side(n,x-.24,x+.24,6.313,8.625,.139,14.33,55,.149,.035,-17)
        side(n,x-.155,x+.155,6.451,8.497,.082,14.414,62,.119,.021,-17)
        for z in [6.92,7.35,7.78,8.211]:
            side(n,x-.15+(z-7.464)*.301,x+.15+(z-7.464)*.301,z-.052,z+.046,.111,14.446,100,.03,.01)
    for x in (28.742,33.41):
        side(n,x-.424,x+.424,7.294,8.52,.208,14.351,93,.139)
        disk(n,(x,y(14.37),8.011),dy,0,.30,.245,100,16,.025)
        torus(n,(x,y(14.671),8.011),dy,.308,.072,101,24,8)
        disk(n,(x,y(14.671),8.011),dy,-.026,.087,.144,94,8,.019)
    pts=np.array([(28.743,y(14.662),7.753),(29.632,y(14.698),7.186),(30.6,y(14.703),6.955),(31.719,y(14.698),6.947),(32.7,y(14.701),7.249),(33.42,y(14.661),7.736)])
    flex(n,pts,.079,55,10,5)
    # Helical strands run along the outside of the cable.
    for j in range(3):
        helix=[]
        for t in np.linspace(.0,1.,99):
            a=t*2*pi*14+2*pi*j/3
            x=28.745+4.66*t
            helix.append((x,y(14.68+.068*sin(a)),6.918+3.342*(t-.498)**2+.066*cos(a)))
        tube(n,helix,.026,100,6)
    for h in (0,1):
        a=pts[-1] if h else pts[0];b=pts[-2] if h else pts[1]
        cyl(n,a+.201*(b-a),a+.642*(b-a),.14,101,.019,12)
    for x in (28.46,33.39,35.59):
        hinge(n,(x-.55,y(13.932),9.368),(x+.55,y(13.932),9.368),.144,91)
    # Resin mud curtain, two retaining bars and fasteners.
    n=hull('Curtains'+ext,zt+'挡泥帘')
    for x,sign,wide in [(38.082,1,4.896),(.164 if revised else .979,-1,4.519)]:
        yy=y(10.47);sh=sign*.256
        plate(n,(x,yy,5.232),(.223,wide,2.234),58,.136,.03,axis='x')
        box(n,(x+sign*.119,yy,5.807),(.151,wide-.142,.43),92,.046)
        for j in range(5):fastener(n,(x+.199*sign,yy+(j-2)*.937,5.816),(sign,0,0),.092,100,None)
        for j in [-1,0,1]:box(n,(x+.12*sign,yy+j*1.311,4.886),(.066,.165,1.235),57,.016)
def shackle(n,x,y,z,a=1):
    ax=(a,0,0)
    plate(n,(x,y,z),(.259,1.363,1.123),92,.212,.043,axis='x')
    for d in [-1,1]:
        yy=y+d*.367
        plate(n,(x+.36*a,yy,z),(.713,.229,.867),93,.169,.052,axis='y')
        disk(n,(x+.572*a,yy,z),Y,-.207,.206,.204,100,16,.023)
    cyl(n,(x+.556*a,y-.655,z),(x+.556*a,y+.655,z),.127,101,.017,12)
    # Forged bow curving forward and down.
    flex(n,[(x+.587*a,y+q,z+h) for q,h in [(-.202,.031),(-.382,-.324),(-.48,-.84),(-.311,-1.051),(0,-1.121),(.311,-1.051),(.48,-.84),(.382,-.324),(.202,.031)]],.119,100,10,3)
def lamp(n,x,y,z):
    plate(n,(x,y,z),(.64,2.023,.906),94,.236,.053,axis='x')
    for j in [-1,1]:
        c=(x+.272,y+j*.447,z)
        disk(n,c,X,-.05,.136,.389,55,20,.019)
        rim(n,c,X,.056,.249,.344,.282,100,20,.015)
        disk(n,c,X,.122,.183,.282,112 if j<0 else 115,20,.016)
        squash(n,(c[0]+.181,c[1],z),(.072,.264,.264),112 if j<0 else 115,16,8)
        for k in [-1,0,1]:
            box(n,(x+.527,c[1]+.136*k,z),(.028,.025,.437),101,.002)
    for j in (-1,1):
        yy=y+.91*j
        tube(n,[(x-.361,yy,z+.127),(x-.271,yy,z+.536),(x-.059,yy,z+.675),(x+.489,yy,z+.675),(x+.721,yy,z+.445),(x+.721,yy,z-.317),(x+.527,yy,z-.508),(x+.169,yy,z-.508)],.065,91,10)
    for x1,h in [(x+.72,.321),(x+.72,-.195),(x+.206,.675)]:
        cyl(n,(x1,y-.924,z+h),(x1,y+.924,z+h),.043,100,.012,9)
def ends():
    n=hull('Prow | Glacis','首上装甲与牵引点','Deck')
    from prow import front
    front(n,lamp,shackle)
    n=hull('Aft | Grille','车尾排气总成和拖车座','Deck')
    plate(n,(10.934,15,7.042),(.278,11.234,5.018),94,.246,.037,axis='x')
    for i in (-1,1):
        y=15+2.52*i
        plate(n,(10.745,y,7.301),(.22,4.832,3.965),61,.26,.035,axis='x')
        for k in range(9):box(n,(10.568,y,5.604+k*.422),(.544,4.722,.163),55,.024,(0,27,0))
        for j in (-1,1):
            box(n,(10.458,y+j*2.255,7.311),(.302,.215,4.196),93,.031)
            for z in (5.44,9.09):fastener(n,(10.296,y+j*2.255,z),(-1,0,0),.117,100)
        shackle(n,11.009,15+i*4.11,3.872,-1)
    plate(n,(10.776,15,9.659),(.633,10.682,.448),23,.111,.029)
    plate(n,(10.341,15,7.321),(.241,.358,4.466),92,.111,.026)
    for y in (10.352,15,19.648):handle(n,(11.517,y-.803,10.01),(11.517,y+.803,10.01),Z,.29,.066)
    for s in (-1,1):
        y=15+s*10.67
        plate(n,(.041,y,7.923),(.31,6.632,1.763),91,.214,.04,axis='x')
        for j in (-1,1):
            yy=y+j*2.104
            plate(n,(-.163,yy,7.976),(.239,1.247,.853),94,.113,.033,axis='x')
            for k in (-1,1):
                c=(-.251,yy+k*.259,7.991)
                disk(n,c,(-1,0,0),-.056,.134,.234,100,16,.024)
                disk(n,c,(-1,0,0),.119,.185,.185,113 if k==-1 else 116,16,.018)
            box(n,(-.277,yy,8.385),(.574,1.421,.104),90,.027)
        for j in range(3):box(n,(-.174,y,7.486+j*.433),(.214,2.146,.217),55,.03)
        if revised:
            plate(n,(.179,y,6.799),(.29,4.689,1.361),92,.129,.041,axis='x')
            hinge(n,(.011,y-2.343,6.243),(.011,y+2.343,6.243),.119,94,7)
            for j in range(7):box(n,(-.011,y+(j-3)*.555,6.793),(.127,.25,.548),94,.033,(16*s,0,0))
            continue
        plate(n,(.905,y,6.084),(.324,4.652,1.92),92,.228,.039,axis='x')
        for j in range(7):box(n,(.711,y+(j-3)*.555,6.382),(.159,.278,.845),94,.036,(16*s,0,0))
def suspension_ring():
    n=hull('Race | Gasket','座圈齿环与止口','Chassis')
    for z,r,h,m in [(10.374,7.844,.117,92),(10.537,7.291,.127,100),(10.684,6.966,.212,58),(10.917,6.879,.154,55)]:
        rim(n,(25,15,z),Z,-h/2,h/2,r,r-.226,m,56,.022)
    disk(n,(25,15,10.943),Z,-.063,.281,6.174,94,48,.025)
    screws(n,(25,15,10.552),Z,7.078,38,.108,100,94)
for s in (-1,1):wing(s)
ends();suspension_ring()
def carriage(s):
    # Visible negative space between tyre faces, spring arms and return rollers.
    n=hull('Truck | Brackets '+str(s),'内侧托带轮和摇臂','Running')
    y=lambda d:15+s*d
    axis=(0,s,0)
    for k in range(5):
        x=10.127+4.58*k
        c=(x,y(11.756),4.68)
        disk(n,c,axis,-.11,.532,.735,102,22,.023)
        disk(n,c,axis,.518,.593,.554,92,20,.024)
        disk(n,c,axis,.582,.644,.349,55,16,.015)
        fastener(n,(x,y(12.413),4.68),axis,.16,100,94)
        link(n,(x-.231,y(11.982),4.231),(x-1.878,y(12.072),2.812),.32,.478,59,.052)
        if k%2==0:
            box(n,(x,y(11.946),3.556),(.66,.215,1.063),94,.065)
            cyl(n,(x-.193,y(12.101),3.677),(x+.185,y(12.101),3.677),.113,100,.016,10)
    # Continue the aft wheel faces back into the visible notch between the engine and the sponsons.
    n=hull('Aft | Inner plate '+str(s),'后舱内侧护板和回油管','Deck')
    from trackpath import wheel_centers
    if mounted:
        from running_mounts import build
        build(s)
    for i,x in enumerate([3.355,7.797]):
        z=4.26 if not i else 2.79
        if mounted:x,z,_=wheel_centers[i]
        r=1.782 if not i else 1.94
        c=(x,y(7.62),z);d=(0,-s,0)
        disk(n,c,d,-.647,.125,r,60,28,.047)
        disk(n,c,d,.103,.237,r*.827,55,24,.046)
        rim(n,c,d,.131,.301,r*.754,r*.589,100,24,.02)
        disk(n,c,d,.224,.35,r*.414,94,20,.023)
        screws(n,(x,y(7.394),z),d,r*.494,7,.114,100)
    for j in (1,-1):
        flex(n,[(1.45,y(7.25),8.338+j*.201),(3.257,y(7.122),8.28+j*.201),(7.19,y(6.06),7.63+j*.201),(9.517,y(5.336),7.213+j*.201),(10.926,y(5.416),7.995+j*.201)],.122,55 if j==1 else 59,10)
    for x,q in [(2.775,7.117),(6.746,6.052),(9.312,5.391)]:
        box(n,(x,y(q),8.335-.171*(x-2.775)),(.337,.486,1.377),92,.041,(0,0,-13*s))
for s in [-1,1]:carriage(s)
