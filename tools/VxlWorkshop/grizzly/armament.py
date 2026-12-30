from bore import *
def pivots():
    n=part('Turret','Mantle | Pivot','炮盾固定支承与两侧轴盖','Turret')
    for s in (-1,1):
        # Fixed bearing centres remain where the rotating group starts.
        y=8.046+s*2.901;d=(0,s,0)
        c=(23.732,y,1.928)
        lathe(n,c,d,[(-.17,1.39),(.119,1.284),(.288,1.147),(.324,1.031)],91,28,b=.029)
        rim(n,c,d,.281,.379,.946,.762,55,28,.023)
        disk(n,c,d,.296,.421,.721,92,24,.028)
        screws(n,(c[0],y+s*.426,c[2]),d,.517,8,.087,100,94)
        disk(n,c,d,.411,.493,.293,55,16,.024)
        fastener(n,(c[0],y+s*.503,c[2]),d,.164,100,None)
        # Reinforced cover leading the fixed cheek to the flexible seal.
        prism(n,'y',[(22.574,3.721),(23.626,3.612),(27.839,2.699),(27.816,3.132),(24.23,4.14),(22.606,4.041)],8.046+s*2.208,8.046+s*2.942,89,.06)
        handle(n,(23.176,8.046+s*2.436,4.027),(25.221,8.046+s*2.436,3.821),Z,.247,.071,100)
def gaiter():
    n=barrel('Boot | Canvas','炮根柔性防尘罩及压环')
    # Soft, intentionally uneven folds are anchored to two circular steel clamping rings.
    a=np.arange(56)*pi/28
    loops=[]
    for t in np.linspace(.0,1.,41):
        x=2.961+t*3.748
        phase=t*8*pi+.344*np.sin(3*a+.1)+.186*np.sin(7*a-2*t)
        fold=np.sin(phase)*.134+.041*np.sin(phase*2+.5)
        r=2.069-.637*t+np.sin(t*pi)*(.146+fold+.051*np.cos(9*a+6*t))
        u=x+.057*np.sin(5*a+2*t)*sin(t*pi)
        loops.append(np.column_stack([u,cy+r*np.cos(a)*st[2]/st[1],2.+r*np.sin(a)]))
    loft(n,loops,118,.0)
    # A stitched seam follows the compressed bellows and vanishes beneath the clamps.
    for j in (9,19):
        tube(n,[row[j] for row in loops],.023,121,6)
    for x,r in [(2.711,2.169),(6.393,1.599)]:
        band(n,x,x+.392,r,r-.31,92)
        band(n,x+.05,x+.144,r+.023,r-.1,100)
        for j in range(10):
            t=j*pi/5
            p=(x+.256,cy+r*cos(t),2.+r*sin(t))
            fastener(n,p,(0,cos(t),sin(t)),.085,100,94)
    band(n,6.741,7.188,1.409,1.197,55)
    for i in range(5):
        band(n,7.002+i*.229,7.116+i*.229,1.36-.014*i,1.208,93)
def sleeve():
    n=barrel('Bands | Thermal','圆形护套卡箍、密封圈与压片')
    for x,r in [(8.172,1.331),(10.499,1.289),(12.749,1.254),(18.725,1.166),(21.729,1.123),(23.984,1.067)]:
        band(n,x-.192,x+.196,r,.792 if x>17 else .896,55)
        band(n,x-.133,x+.129,r+.049,r-.074,100)
        band(n,x-.065,x+.055,r+.061,r-.041,92)
        for j in (0,1):
            t=.326+pi*j
            p=(x,cy+r*cos(t),2.+r*sin(t))
            box(n,p,(.442,.172,.416),93,.042,(math.degrees(t),0,0))
            fastener(n,(x,p[1]+.075*cos(t),p[2]+.075*sin(t)),(0,cos(t),sin(t)),.089,101,94)
    # Clamp seam along the upper oblique generator of each cylindrical jacket.
    for x1,x2,r,r2 in [(8.011,10.396,1.241,1.175),(10.671,12.841,1.151,1.117),(18.665,21.659,1.054,1.007),(21.824,23.889,1.003,.938)]:
        for t in (.823,2.323):
            p=np.array([x1,cy+r*cos(t),2+r*sin(t)])
            q=np.array([x2,cy+r2*cos(t),2+r2*sin(t)])
            d=np.array([0,cos(t),sin(t)])
            link(n,p,q,.125,.084,55,.015,d)
            for u in (.173,.785):fastener(n,p+(q-p)*u+.046*d,d,.047,100,None)
    n=barrel('Bands | Evacuator','抽气筒封边与保养口')
    for a,r in ((13.614,1.509),(17.22,1.483)):
        band(n,a-.144,a+.142,r,r-.196,55)
        band(n,a-.053,a+.047,r+.023,r-.083,100)
    for t in (.188,pi-.188):
        r=1.407
        p=np.array([14.081,cy+r*cos(t),2+r*sin(t)])
        d=np.array([0,cos(t),sin(t)])
        disk(n,p,d,-.104,.096,.226,94,16,.027)
        fastener(n,p+d*.102,d,.141,100,55)
    # Exterior muzzle collar and a tiny lens housing mounted above the muzzle.
    n=barrel('Muzzle | Crown','圆形炮口、内壁和校准镜')
    for j in range(3):band(n,24.251+j*.224,24.359+j*.224,.841,.73,55)
    band(n,25.036,25.248,.927,.823,100)
    band(n,25.476,25.812,.921,.822,94)
    band(n,25.889,26.021,.84,.669,100)
    # Limit to circular interior. This is a smooth, dark bore without a filled cap at the lip.
    band(n,18.076,25.831,.529,.502,62,res=48)
    plate(n,(25.342,cy,2.932),(.715,.539,.299),93,.087,.024,axis='x')
    disk(n,(25.314,cy,3.132),X,-.334,.417,.217,55,20,.02)
    disk(n,(25.314,cy,3.132),X,-.364,-.302,.162,105,16,.016)
    rim(n,(25.314,cy,3.132),X,-.431,-.32,.207,.161,100,18,.012)
pivots();gaiter();sleeve()
