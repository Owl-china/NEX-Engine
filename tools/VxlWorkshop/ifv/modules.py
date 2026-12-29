"""Four original FV modes. Each sits on the same collar. Nothing here changes game behavior."""
from fixtures import *
TILT=31.
ETA=6.035
def battery():
    rotor('Missile')
    n=component('Missile','Yoke','发射架中央耳轴座',main=True)
    # Peak tapers inside the two canisters, including the elevation bearings.
    disk(n,(0,0,18.19),Z,-.18,.215,4.46,94,56,.046,4.08)
    prism(n,'y',[(-3.68,18.233),(-3.48,20.59),(-1.78,26.04),(-.81,26.648),
                 (1.49,26.69),(2.32,25.83),(2.17,22.58),(3.77,20.14),(3.8,18.233)],-1.247,1.247,93,.11)
    n=component('Missile','Trunnion','发射架横向耳轴',main=True)
    disk(n,PIVOT,Y,-2.1,2.1,1.885,100,44,.08)
    for s,k in [(-1,'R'),(1,'L')]:
        n=component('Pods.Pitch','Canister '+k,'发射舱外壳 '+k,main=True)
        with frame_at(n,PIVOT,TILT):
            y=ETA*s
            plate(n,(.06,y,0),(14.31,8.91,9.74),92,.773,.136,axis='x')
            plate(n,(-7.212,y,0),(1.015,8.84,9.54),93,.748,.085,axis='x')
            plate(n,(7.125,y,0),(.821,9.1,10.01),91,.686,.058,axis='x')
        n=component('Pods.Pitch','Paint strap '+k,'舱体中段所属色 '+k,main=True)
        with frame_at(n,PIVOT,TILT):
            plate(n,(.038,y,0),(3.37,9.09,9.934),23,.776,.058,axis='x')
        n=component('Pods.Pitch','Tube array '+k,'四分区筒口 '+k,main=True)
        with frame_at(n,PIVOT,TILT):
            plate_face(n,(7.612,y,0),8.593,9.502,.38,94,.626,.047)
            for i in [-1,1]:
                for j in [-1,1]:
                    c=(7.703,y+2.062*i,2.284*j)
                    plate_face(n,c,4.01,4.417,.467,93,.374,.046)
                    rim(n,c,X,.094,.812,1.867,1.48,100,52,.065)
                    disk(n,c,X,.104,.286,1.521,62,52,.022)
    # The high central electro-optic head follows the launcher instead of hovering above it.
    n=component('Pods.Pitch','Tracker','上视光电跟踪器',main=True)
    with frame_at(n,PIVOT,TILT):
        plate(n,(-1.24,0,3.657),(4.38,2.31,4.664),94,.48,.079)
        plate(n,(-3.48,0,5.506),(7.78,6.88,.713),93,.47,.063)
        plate(n,(-4.355,0,7.249),(7.794,6.57,3.863),92,.691,.084,axis='x')
        plate(n,(-.499,0,7.28),(.687,6.73,3.994),91,.645,.063,axis='x')

def cut_shell(n,profile,paint,w=3.85):
    """Saddle for the mantlet. Corresponding contours create side faces of the recess."""
    rows=[]
    for z,r in profile:
        start=math.asin(w/r)
        path=[(r*cos(t),r*sin(t),z) for t in np.linspace(start,2*pi-start,67)]
        path.extend([(3.981,-w,z),(3.981,w,z)])
        rows.append(path)
    loft(n,rows,paint,.045)
def cannon():
    rotor('Cannon')
    n=component('Cannon','Ring fairing','机枪座圈与分段识别色',main=True)
    disk(n,(0,0,0),Z,18.12,18.64,9.79,94,72,.066,10.24)
    cut_shell(n,[(18.586,10.402),(20.64,10.505)],31)
    cut_shell(n,[(20.58,10.49),(21.083,10.214)],23)
    n=component('Cannon','Cast housing','装甲炮塔与炮盾座',main=True)
    cut_shell(n,[(20.998,10.161),(21.79,10.092),(22.467,9.711),(24.54,7.856),(26.21,5.849)],94)
    lathe(n,(0,0,0),Z,[(26.184,5.803),(26.33,5.626),(27.56,3.487),(27.794,3.06)],94,64,False,.048)
    disk(n,(0,0,27.71),Z,-.331,.61,3.152,92,52,.078,2.877)
    for s in [-1,1]:
        with frame_at(n,(0,0,0),yaw=90*s):
            prism(n,'y',[(3.12,26.406),(4.989,26.344),(8.57,24.042),(10.67,21.174),
                    (10.37,18.447),(7.677,18.373),(2.693,24.693)],-2.346,2.346,91,.106)
    g=component('Cannon','Gimbal bearing','机枪俯仰轴承与侧墙',main=True)
    disk(g,GUN,Y,-4.611,4.611,.917,103,40,.046)
    for d in [-1,1]:
        disk(g,GUN,(0,d,0),3.305,4.743,2.531,93,44,.051)
        plate(g,(7.832,d*4.021,22.064),(5.531,.652,6.941),93,.643,.074,axis='y')
    n=component('Gimbal.Pitch','Mantlet','转轴护罩',main=True)
    disk(n,GUN,Y,-3.332,3.332,2.77,94,48,.079)
    plate(n,(9.292,0,22.336),(4.217,6.026,5.5),93,.88,.137,axis='x')
    disk(n,GUN,X,3.67,5.438,2.688,94,48,.131,2.397)
    n=component('Gimbal.Pitch','Bore','机枪身管与防护套',main=True)
    disk(n,GUN,X,4.36,7.16,1.877,58,48,.06,1.651)
    rim(n,GUN,X,6.91,8.41,1.773,.784,103,44,.064)
    disk(n,GUN,X,6.033,7.304,.856,62,36,.021)
    rim(n,GUN,X,7.031,10.846,1.221,.715,56,48,.057)
    rim(n,GUN,X,9.434,11.086,1.568,1.156,94,48,.047)
    rim(n,GUN,X,11,11.33,1.611,.773,100,44,.048)

def recovery():
    rotor('Recovery')
    n=component('Recovery','Pedestal','维修臂回转底座',main=True)
    disk(n,(0,0,18.26),Z,-.127,.486,5.596,94,60,.044,5.318)
    pd=[(-5.333,18.65),(-5.272,20.186),(-4.319,21.719),(-2.608,22.492),(-1.13,22.384),(2.877,21.28),(4.41,19.55),(4.41,18.588)]
    for s in [-1,1]:
        prism(n,'y',pd,*sorted([3.089*s,4.786*s]),94,.122)
    disk(n,SHOULDER,Y,-4.976,4.976,1.72,103,40,.062)
    n=component('Arm.Lower','Inner link','双板下臂',main=True)
    with arm_frame(n,SHOULDER,ELBOW) as length:
        for s in [-1,1]:
            prism(n,'y',[(-.799,-1.516),(1.02,-3.022),(length-1.17,-2.941),(length+.726,-1.654),
                          (length+1.379,-.451),(length+1.118,1.23),(length-.074,2.936),(3.681,3.374),(1.012,1.964),(-.842,.831)],
                  *sorted([s*1.541,s*2.571]),23,.122)
        plate(n,(length*.473,0,.613),(length*.621,3.668,2.55),27,.44,.093,axis='y')
        disk(n,(length,0,0),Y,-4.121,4.121,1.887,94,48,.057)
    n=component('Arm.Upper','Outer link','维修臂上梁与工具头托架',main=True)
    with arm_frame(n,ELBOW,HAND) as l:
        for s in [-1,1]:
            prism(n,'y',[(-1.339,-1.451),(1.45,-2.219),(l-1.97,-3.218),(l+.126,-2.517),
                (l+1.02,-.953),(l+.511,1.667),(l-1.052,3.11),(3.515,3.818),(1.255,2.621),(-1.372,1.551)],
                 *sorted([3.187*s,4.406*s]),23,.102)
        plate(n,(l*.588,0,.091),(l*.536,6.77,4.35),27,.48,.094)
        for s in [-1,1]:disk(n,(l,0,0),(0,s,0),1.91,4.644,1.748,103,40,.062)
    n=component('Arm.Wrist','Coupler','夹爪连接座',main=True)
    for s in [-1,1]:
        plate(n,HAND+[.75,2.343*s,.466],(3.333,1.098,5.407),93,.561,.069,axis='y')
    plate(n,HAND+[-.604,0,.466],(.809,3.834,5.031),94,.268,.067,axis='x')
    for h,k in [(-1,'Bottom'),(1,'Top')]:
        v=FORKS+[0,0,h*1.4]
        disk(n,v,Y,-3.082,3.082,1.053,91,32,.056)
        n2=component('Jaw.'+k,'Arc '+k,'弧形夹爪 '+k,main=True)
        with frame_at(n2,v):
            curve=[(0,-1.04),(1.557,-.868),(2.104,1.582),(2.85,3.512),(4.291,4.36),
                   (6.744,4.08),(8.438,2.332),(9.223,1.454),(9.481,3.113),(8.62,5.086),
                   (6.977,6.284),(4.654,6.638),(2.553,6.556),(.71,5.516),(-.397,3.672),(-.759,1.026)]
            prism(n2,'y',[(x,h*z) for x,z in curve],-1.545,1.545,89,.128)
@contextmanager
def arm_frame(n,a,b):
    d=b-a
    with frame_at(n,a,pitch=np.degrees(np.arctan2(d[2],d[0]))):
        yield np.linalg.norm(d)

def special():
    rotor('Special')
    n=component('Special','Lower ring','高科技塔所属色与基座',main=True)
    disk(n,(0,0,0),Z,18.253,18.86,9.64,94,72,.079,10.115)
    disk(n,(0,0,0),Z,18.83,20.6,10.23,31,72,.068,10.361)
    disk(n,(0,0,0),Z,20.55,21.31,10.298,23,72,.054,9.845)
    n=component('Special','Radome','分瓣式合金半球罩',main=True)
    lathe(n,(0,0,0),Z,[(21.078,9.642),(21.647,9.612),(22.75,9.126),(24.092,8.314),
                     (25.377,7.22),(26.39,5.818),(27.263,4.07),(27.781,2.37),(27.948,1.331)],52,96)
    n=component('Special','Cruciform','十字加强支架',main=True)
    for j in range(4):
        with frame_at(n,yaw=j*90):
            prism(n,'y',[(5.27,25.73),(5.212,27.441),(6.82,27.592),(8.496,26.241),(10.414,22.828),
                        (10.447,19.826),(9.85,19.104),(8.55,21.806),(7.705,24.12)],-2.274,2.274,94,.118)
def make():
    battery();cannon();recovery();special()
