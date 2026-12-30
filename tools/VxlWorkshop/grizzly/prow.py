from parts import *
def front(n,lamp,shackle):
    slope=math.atan2(4.009,8.647);cs=cos(slope);sn=sin(slope)
    d=np.array([sn,0,cs]);dn=np.array([.529,0,-.849]);u=np.array([cs,0,-sn]);rot=(0,math.degrees(slope),0)
    def surf(x,y,z=0):return np.array([x,y,10.201-(x-32.35)*4.009/8.647])+z*d
    def pad(x,y,l,w,h,t,m,b=.039):box(n,surf(x,y,t),(l,w,h),m,b,rot)
    # Bevelled glacis, held by short seams and a continuous rub strip.
    for j in [-1,0,1]:
        x=36.534;y=15+j*5.051
        m=25 if not j else 90
        pad(x,y,9.117,4.92,.137,.031,94)
        pad(x+.018,y,8.994,4.821,.188,.137,m,.052)
        if not j:pad(x-.026,y,8.52,4.413,.058,.241,25,.019)
        for a in (-1,1):
            for i in range(4):
                f=33.056+i*2.345
                fastener(n,surf(f,y+a*2.219,.219),d,.09,100,None)
        if j==1:
            # A low driver's blister under a protected bank of vision blocks.
            yy=y-.327
            c=surf(34.279,yy,.217)
            lathe(n,c,d,[(.0,2.101),(.145,2.069),(.243,1.928)],94,28)
            lathe(n,c,d,[(.218,1.93),(.331,1.914),(.43,1.763)],90,28)
            screws(n,c+d*.333,d,1.857,12,.094,100)
            for i in (-1,0,1):
                ctr=surf(34.614,yy+1.022*i,.841)
                box(n,ctr,(1.328,.972,.895),92,.088,(0,14.8,i*12.))
                box(n,ctr+[.648,.106*i,.019],(.202,.832,.502),62,.056,(0,-7.5,i*12.))
                box(n,ctr+[.788,.118*i,.033],(.084,.691,.316),105,.021,(0,-7.5,i*12.))
                box(n,ctr+[.163,.01*i,.378],(1.715,1.022,.159),89,.047,(0,6.1,i*12.))
            handle(n,surf(33.08,yy-.536,.575),surf(33.08,yy+.536,.575),d,.189,.054,100)
        if j==-1:
            pad(35.461,y,3.48,3.622,.153,.261,92)
            pad(35.506,y,3.281,3.411,.127,.351,117)
            for a in [-1,1]:
                hinge(n,surf(34.134,y+.893*a-.477,.499),surf(34.134,y+.893*a+.477,.499),.123,90)
            handle(n,surf(36.611,y-.612,.414),surf(36.611,y+.612,.414),d,.212,.051,100)
    for s in [-1,1]:
        # A stowed set of spare track shoes on the lower glacis, with a locking bar.
        y=15+5.277*s
        for j in range(3):
            x=37.71+j*.893; p=surf(x,y,.312)
            box(n,p,(.781,3.921,.264),55,.04,rot)
            for a in [-1,1]:
                box(n,p+[0,a*.942,0]+d*.153,(.559,1.531,.141),59,.027,rot)
                for b in [-1,1]:
                    off=np.array((0,(1.638+.155*b)*a,0))
                    cyl(n,p+u*.408+off,p+u*.408+off+[0,.287*a,0],.172,100,.017,12)
        center=surf(38.633,y,.559)
        box(n,center,(3.26,.351,.204),91,.023,rot)
        for a in [-1,1]:
            disk(n,center+.931*a*u,d,-.318,.037,.154,100,12,.014)
        for a in [-1,1]:
            fastener(n,center+u*1.352*a+.092*d,d,.145,100,94)
        yy=15+s*4.19
        # The two real anchor pads bridge the lower hull and the towing saddles.
        prism(n,'y',[(37.333,3.324),(38.364,3.452),(39.416,4.114),(39.382,5.012),(37.676,5.168)],yy-.827,yy+.827,92,.072)
        shackle(n,39.316,yy,4.342,1)
    plate(n,(40.853,15,5.986),(.432,14.883,.692),94,.153,.046,axis='x')
    plate(n,(41.083,15,5.978),(.107,13.164,.55),92,.122,.021,axis='x')
    for i in (-1,1):
        for j in range(3):
            box(n,(41.142,15+i*(4.533+j*.69),5.977),(.052,.32,.428),111,.012,(-24*i,0,0))
    # A lower sloping weldment follows the belly rather than a vertical bumper.
    box(n,(38.236,15,4.002),(.246,14.69,5.206),92,.108,(0,58.071,0))
    for i in [-1,1]:
        for j in range(7):fastener(n,np.array((38.236,15+(j-3)*2.056,4.002))+1.971*i*np.array([.849,0,.529])+dn*.117,dn,.126,100)
    for s in [-1,1]:
        y=15+s*10.683
        # Wing trays with a rolled leading edge and rubber lip. Top and side relation defined by one slope.
        ang=math.atan2(1.067,4.977)
        def deck(x,y,h):return np.array([x,y,10.021-(x-33.191)*math.tan(ang)])+np.array([sin(ang),0,cos(ang)])*h
        def tray(x,y,lenx,w,h,z,m,b=.035):
            box(n,deck(x,y,z),(lenx,w,h),m,b,(0,math.degrees(ang),0))
        tray(35.69,y,5.18,6.735,.218,.063,89)
        tray(35.411,y,3.686,5.777,.128,.199,90)
        tray(35.027,y,2.527,4.363,.113,.294,117)
        for i in range(6):
            tray(34.013+i*.392,y+.267*s,.158,3.344,.11,.363,92,.014)
        for j in [-1,1]:
            tray(35.642,y+2.887*j,4.83,.217,.206,.257,93)
            for i in [33.689,35.641,37.45]:fastener(n,deck(i,y+2.887*j,.346),(.21,0,.979),.112,100,94)
        handle(n,deck(34.177,y+2.263*s,.283),deck(35.94,y+2.263*s,.283),(.21,0,.978),.256,.066,100)
        box(n,(38.93,y,8.172),(.246,6.695,2.589),91,.049,(0,-42,0))
        box(n,(39.581,y,7.492),(.269,6.419,.385),55,.043,(0,-42,0))
        box(n,(39.505,y,6.821),(.184,6.148,1.27),58,.046,(0,-6,0))
        for a in (-1,1):
            for k in range(3):
                p=(39.669,y+a*(1.346+k*.683),7.398)
                fastener(n,p,(.736,0,.676),.137,100,None)
            for i in (-1,1):
                x=38.956+i*.362
                box(n,(x,y+a*2.55,8.221-i*.403),(.239,.363,.612),92,.047,(0,-42,0))
        # A real light carrier with a cable passing into the wing plate.
        plate(n,(38.167,y,9.074),(2.036,2.785,.248),93,.231,.042)
        prism(n,'y',[(37.236,8.982),(38.163,8.076),(39.029,8.819),(39.029,9.182),(37.29,9.182)],y-1.184,y+1.184,92,.048)
        lamp(n,38.697,y,9.617)
        flex(n,[(38.68,y-.716*s,9.424),(37.826,y-1.544*s,9.361),(37.611,y-1.923*s,9.562),(36.975,y-1.979*s,9.426)],.081,102,9,4)
        for j in [-1,1]:
            handle(n,(37.532,y+1.123*j,9.142),(38.954,y+1.123*j,9.143),Z,.836,.058,93)
    # Front-facing protective V-strip and a short identification code area.
    for s in [-1,1]:
        link(n,surf(37.71,15,.328),surf(36.831,15+s*2.28,.32),.148,.144,93,.018,d)
    pad(39.169,15,1.396,3.479,.071,.291,25,.02)
