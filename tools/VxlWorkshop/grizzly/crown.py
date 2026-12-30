from parts import *
def turret(key,cn,kit='Turret',layer='Detail'):
    return part('Turret',key,cn,kit,layer)
def cheek(s):
    end=' L' if s>0 else ' R'
    loc='左' if s>0 else '右'
    n=turret('Mantle | Shoulder'+end,loc+'炮塔复合装甲')
    y=lambda offset:7.5+s*offset
    a=(0,s,0)
    def cheek_plate(n,sections,m,b=.06):
        rows=[]
        for x,q,t,e,h in sections:
            if x>21.:t=max(t,3.264 if s>0 else 2.842)
            inner=max(2.87 if s>0 else 2.64,t-.879) if x>21. else t-.879
            rows.append([(x,y(w),z)for w,z in [(q-1.421,e+.104),(q-.237,e),(q+.149,e+.345),(q+.191,e+.919),(q+.012,e+1.429),(t+.437,h-.104),(t,h),(inner+.15,h),(inner,h-.25),(q-1.458,e+1.093)]])
        loft(n,rows,m,b)
    # Different thickness at the turret's bustle and the forward facet. Paired panels on each prow.
    cheek_plate(n,[(14.843,7.196,5.641,.913,4.131),(15.843,7.759,6.151,.891,4.273),(19.699,7.801,6.06,.871,4.272),(20.805,7.656,5.581,.98,4.138)],91)
    cheek_plate(n,[(20.911,7.621,5.586,.958,4.107),(22.345,7.133,4.979,.96,4.072),(24.194,6.389,3.783,1.032,3.949)],89)
    cheek_plate(n,[(24.287,6.336,3.774,1.034,3.937),(26.319,5.388,3.017,1.098,3.747),(28.172,4.451,2.394,1.119,3.422)],90)
    n=turret('Mantle | Lips'+end,loc+'装甲压条与连接销')
    for k,(x1,x2,y1,y2,z,m) in enumerate([(15.691,20.687,7.988,7.918,1.751,92),(20.971,24.057,7.817,6.499,1.807,92),(24.349,28.058,6.391,4.685,1.91,92)]):
        p=np.array((x1,y(y1),z));q=np.array((x2,y(y2),z));nor=unit([y1-y2,s*(x2-x1),0])
        link(n,p,q,.213,.414,m,.037)
        link(n,p+[0,0,-.163]+.072*nor,q+[0,0,-.163]+.072*nor,.144,.083,100,.012)
        for t in (.107,.883):fastener(n,p+(q-p)*t+.108*nor,nor,.112,100,94)
    for x in (15.974,19.317):
        hinge(n,(x-.37,y(6.273),4.197),(x+.37,y(6.273),4.197),.142,92)
        box(n,(x,y(6.513),3.954),(.49,.216,.627),92,.036,(s*38,0,0))
        fastener(n,(x,y(6.754),3.847),(0,s*.803,.6),.087,100)
    # Backing plates join all three cheeks to the outside of each trunnion wall.
    for x0,x1,u,w in [(22.6,25.33,4.381,1.816),(25.14,27.476,3.737,1.732)]:
        y0=y(u)
        plate(n,((x0+x1)/2,y0,2.179),(x1-x0,w,1.961),92,.244,.044,axis='x',taper=(.48,.29))
    # Small reinforced opening over the side of the cheek, forward lift eyes.
    handle(n,(16.383,y(5.848),4.262),(18.588,y(5.848),4.262),Z,.313,.073,93)
    for q in (22.74,25.42):
        h=3.931 if q<24 else 3.384
        t=5.397 if q<24 else 4.418
        disk(n,(q,y(t),h),(0,.8*s,.6),-.131,.091,.226,93,14,.03)
        fastener(n,(q,y(t+.047),h+.039),(0,.8*s,.6),.109,100)
    # Smoke projector support with angled, capped individual cans. Each bank is attached at two lugs.
    n=turret('Bank | Projectors'+end,loc+'斜置筒组及挂架','Systems')
    plate(n,(12.909,y(6.539),2.122),(3.876,.429,1.531),92,.263,.049,axis='y')
    link(n,(11.398,y(6.983),1.866),(14.43,y(6.983),1.866),.455,.34,55,.046)
    for i in range(3):
        vec=unit([.396+.159*i,s*(.811-.113*i),.54+.081*i])
        c=np.array([11.483+i*1.056,y(6.767),1.952])
        disk(n,c,vec,-.143,.503,.38,94,20,.033)
        disk(n,c,vec,.324,.817,.429,55,20,.025)
        disk(n,c,vec,.44,.758,.451,92,20,.023)
        disk(n,c,vec,.758,1.346,.394,93,20,.015)
        rim(n,c,vec,1.14,1.367,.44,.359,100,24,.022)
        disk(n,c,vec,1.336,1.377,.354,59,20,.011)
        disk(n,c,vec,1.373,1.397,.258,57,20,.011)
        disk(n,c,vec,1.394,1.418,.061,100,10,.011)
        fastener(n,(c[0]+.027,y(7.232),1.768),a,.11,100,94)
    flex(n,[(11.63,y(6.792),1.902),(11.013,y(7.079),2.19),(11.513,y(6.681),3.004),(12.457,y(5.436),3.76)],.072,102,9,4)
    # Shield colour sampled from original body of each side, m23 only on the turret.
    n=turret('Insignia | Wing'+end,loc+'炮塔所属色装甲与翼徽')
    plate(n,(7.828,y(5.572),2.321),(6.24,.368,3.339),94,.304,.051,axis='y')
    plate(n,(7.828,y(5.759),2.331),(6.074,.27,3.223),23,.264,.057,axis='y')
    plate(n,(7.863,y(5.867),2.319),(5.853,.201,3.016),23,.259,.052,axis='y')
    plate(n,(7.899,y(4.313),3.994),(6.061,2.184,.196),23,.229,.04)
    for i in (-1,1):
        x=7.814+2.621*i
        for z in (1.151,3.479):fastener(n,(x,y(5.978),z),a,.095,93,23)
        hinge(n,(x-.378,y(5.438),3.994),(x+.378,y(5.438),3.994),.131,23)
    from config import revised
    if revised:
        from insignia import allied_eagle
        allied_eagle(n,(7.817,y(5.968),2.454),a,4.273)
    else:
        badge(n,(7.817,y(5.974),2.469),a,1.956,3.987)
    # Chamfered aft equipment plate, strap, grille and bus.
    n=turret('Bustle | Side'+end,loc+'尾舱检修盒')
    loft(n,[[(x,y(q),z)for q,z in [(d-1.618,.865),(d-.384,.87),(d+.143,1.213),(d+.176,2.409),(d-.286,3.167),(d-1.001,3.624),(d-1.725,3.483)]]for x,d in [(.114,4.732),(2.715,5.38),(4.523,5.541)]],90,.051)
    plate(n,(3.342,y(5.612),1.924),(1.885,.323,1.433),92,.206,.038,axis='y')
    for i in range(3):box(n,(3.325,y(5.798),1.525+i*.389),(1.456,.152,.18),55,.019,(14*s,0,0))
    handle(n,(2.929,y(4.621),3.471),(4.229,y(4.762),3.624),Z,.269,.054,100)
    n=turret('Bustle | Comms'+end,loc+'天线座与短鞭','Systems','Field kit')
    c=np.array([3.759,y(3.206),4.018])
    disk(n,c,Z,-.203,.196,.491,93,16,.033)
    screws(n,c+[0,0,.19],Z,.348,5,.071,100)
    lathe(n,c,Z,[(.17,.283),(.318,.284),(.397,.144),(.496,.166),(.868,.154),(1.012,.095)],55,16)
    for i in range(4):disk(n,c,Z,.47+.09*i,.526+.09*i,.207,100,14,.0)
    length=5.787 if s==-1 else 4.138
    flex(n,[c+v for v in [(0,0,.86),(-.12,.03*s,1.636),(-.442,.122*s,length*.71),(-.72,.179*s,length)]],.031,59,8,4)
    disk(n,c+[-.72,.179*s,length],Z,-.09,.042,.054,55,10,.009)
def aft():
    n=turret('Bustle | Heat shield','后防护板、格栅与防撞杆')
    plate(n,(.029,7.382,2.077),(.353,8.453,2.287),92,.228,.061,axis='x')
    for a in (-1,1):
        y=7.429+a*1.998
        plate(n,(-.17,y,1.916),(.174,3.88,1.846),62,.192,.037,axis='x')
        for j in range(5):box(n,(-.321,y,1.212+j*.348),(.33,3.736,.18),55,.029,(0,24,0))
        for j in (-1,1):
            box(n,(-.382,y+j*1.705,1.921),(.239,.186,2.151),90,.033)
            for z in (1.,2.83):fastener(n,(-.492,y+j*1.705,z),(-1,0,0),.103,100,None)
        plate(n,(2.923,y,4.039),(3.109,3.456,.16),93,.249,.032)
        for i in range(8):
            box(n,(1.704+.349*i,y,4.138),(.162,3.059,.152),91,.017,(0,19,0))
    # Rear stowage rail, with supports that terminate on the mounting plates.
    for z in (1.435,2.79):
        handle(n,(-.176,3.304,z),(-.176,11.585,z),(-1,0,0),.762,.087,100,92)
    for y in (3.699,7.393,11.1):cyl(n,(-.928,y,1.435),(-.928,y,2.79),.063,55,0,10)
    box(n,(-.524,7.393,1.881),(.768,.257,.468),93,.031)
for s in (-1,1):cheek(s)
aft()
