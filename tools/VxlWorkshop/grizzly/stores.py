"""Adapted fabric roll / anchored rack. Hardware can be hidden separately from painted panels."""
from parts import *
tau=2*pi
def canvas():
    n=part('Turret','Stores | Travel rack','炮塔尾架、软篷布和织带','Turret','Field kit')
    p=np.array([-1.349,7.597,3.648]);ex=np.array(X);ey=np.array(Y);ez=np.array(Z)
    plate(n,(-1.232,7.578,2.853),(2.272,8.958,.213),92,.258,.046)
    for q in [3.482,7.578,11.581]:
        link(n,(-.081,q,1.786),(-2.053,q,2.86),.193,.236,93,.042)
        fastener(n,(-2.241,q,2.892),(-1,0,0),.121,100,94)
        box(n,(-2.204,q,3.137),(.24,.193,.846),100,.022)
    cyl(n,(-2.243,3.382,3.459),(-2.243,11.683,3.459),.082,100,.014,10)
    for s in (-1,1):
        yy=7.597+s*4.061
        tube(n,[(-2.249,yy,3.438),(-1.982,yy,3.857),(-1.673,yy,3.978),(-.432,yy,3.978),(-.168,yy,3.82),(-.051,yy,2.549)],.085,93,10)
    def cv(t,a,k=0):
        q=t*3.926
        f=lambda v:np.sign(v)*abs(v)**.823
        seam=.061*math.exp(-((np.mod(a+pi-.574,tau)-pi)/.141)**2)
        crease=.023*sin(8*a+1.8*t)+.013*cos(12*a+9*t)+.012*cos(21*a+13*t)+.012*sin(19*t-3*a)+.021*sin(8*a+13*abs(t))
        squeeze=sum(.078*math.exp(-((q-j*2.818)/.231)**2)for j in (-1,0,1))
        r=.817+seam+crease-squeeze+k-.028*t*t
        return p+ey*(q+.038*sin(3*a+2.19)*t**4)+ez*(r*f(sin(a))-.019*t*t)+ex*(r*f(cos(a))+.044*cos(t*4.12))
    phases=np.arange(36)*tau/36
    loft(n,[[cv(t,a) for a in phases] for t in np.linspace(-1.,1.,66)],120,.0)
    for j in (-1,1):
        q=p+j*3.944*ey-ez*.019-ex*.021
        tube(n,[cv(j*.967,a,.011)for a in np.linspace(.007,tau,36)],.026,119,7)
        tube(n,[q+(cos(a)*ex+sin(a)*ez)*(.044+.034*a)+j*.018*sin(4.5*a)*ey for a in np.linspace(0,tau*3.153,92)],.068,121,7)
    for j in (-1,0,1):
        t=j*2.818/3.926;b=.0427
        loft(n,[[cv(t-b,q,-.032),cv(t+b,q,-.032),cv(t+b,q,.078),cv(t-b,q,.078)]for q in phases],119,.0,True)
        for sign in (-1,1):
            tube(n,[cv(t+sign*b*.72,a,.082)for a in np.linspace(.011,tau-.01,41)],.014,120,6)
        q=cv(t,pi-.189,.107)
        box(n,q,(.116,.421,.389),100,.034)
        box(n,q-.06*ex,(.052,.263,.211),121,.02)
        box(n,q-.084*ex,(.083,.328,.053),101,.016)
        link(n,q-.077*ex-.129*ez,q+.119*ex-.746*ez,.204,.051,119,.018,up=ex)
def fittings():
    n=part('Hull','Saddles | Rear','尾仓防护角板、锁钩和电缆','Deck')
    for s in (-1,1):
        y=15+10.451*s
        for k in [-1,1]:
            yy=y+k*2.573
            # Support the projecting tail over the return sprocket.
            prism(n,'y',[(.789,4.725),(2.347,5.365),(2.386,7.271),(-.017,7.138),(-.052,6.108)],yy-.153,yy+.153,93,.052)
            link(n,(.026,yy,6.131),(1.211,yy,4.677),.373,.216,55,.027)
            fastener(n,(.688,yy+k*.153,6.364),(0,k,0),.147,100,94)
            tube(n,[(-.073,yy,7.16),(-.531,yy,7.423),(-.542,yy,8.483),(-.218,yy,8.786),(.181,yy,8.927)],.062,93,9)
        handle(n,(.046,y-.96,8.776),(.046,y+.96,8.776),(-1,0,0),.359,.071,100)
        # The shallow outer-end stowage attaches to the aft box, below the fans.
        yy=15+13.763*s
        plate(n,(.795,yy,8.139),(1.506,1.916,2.143),92,.244,.068)
        for x in (.367,1.203):
            cyl(n,(x,yy+s*.647,7.016),(x,yy+s*.647,9.43),.124,100,.013,12)
            disk(n,(x,yy+s*.647,9.449),Z,-.143,.018,.19,93,14,.013)
        handle(n,(.422,yy+.089*s,9.129),(1.344,yy+.089*s,9.129),Z,.297,.049,55)
def weld():
    # Discontinuous, slightly uneven short welds only where plates meet.
    rng=np.random.default_rng(84)
    def bead(n,p,q,r,axis):
        tang=unit(np.array(q)-p);b=unit(np.cross(tang,axis));a=unit(np.cross(b,tang))
        s=np.linspace(0,1,round(np.linalg.norm(np.array(q)-p)*8));t=np.arange(6)*tau/6
        loft(n,[[p+(np.array(q)-p)*u+(b*cos(ph)+a*sin(ph))*(r*(1.034+.136*sin(i*2.386)+rng.uniform(-.055,.055))) for ph in t]for i,u in enumerate(s)],92,0.)
    n=part('Hull','Weld | Bow','首上装甲拼焊缝','Deck')
    for i in [-1,1]:
        y=15+2.508*i
        bead(n,(32.631,y,10.124),(40.596,y,6.431),.067,(0,1,0))
    n=part('Turret','Weld | Roof','顶板短焊缝与安装边','Turret')
    for i in [-1,1]:
        y=7.507+4.985*i
        bead(n,(6.243,y,4.012),(12.991,y,4.009),.061,(0,1,0))
canvas();fittings();weld()
