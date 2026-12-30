"""The open C silhouette is kept. Bearings, service loops and wear shoes explain how the jaws meet."""
from fixtures import *
from modules import arm_frame
def cap(n,p,d,r,m=91):
    u=unit(d)
    disk(n,p,d,-.268*r,.065*r,r,94,40,.032)
    disk(n,p,d,.029*r,.156*r,.905*r,m,40,.052)
    rim(n,p,d,.106*r,.238*r,.824*r,.477*r,103,40,.026)
    disk(n,p,d,.119*r,.267*r,.502*r,100,28,.036)
    disk(n,p,d,.245*r,.345*r,.373*r,93,10,.045)
    disk(n,p,d,.329*r,.375*r,.263*r,101,8,.021)
    screws(n,p+u*.243*r,d,.644*r,10,r*.079,101,None,.271)
def hydraulics(n,x1,x2,y,z):
    # Telescoping sleeves fitted entirely to the parent link. No fixed hose crosses a rotating joint.
    c=(0,y,z);length=x2-x1;a=x1+length*.544
    disk(n,c,X,x1,a,.485,93,22,.023)
    disk(n,c,X,a-.214,x2,.277,101,22,.019)
    for t in [x1+.244,a-.449,a-.056,x2-.24]:
        disk(n,c,X,t-.129,t+.134,.529 if t<a else .451,100,22,.026)
    for x in (x1,x2):
        disk(n,(x,y,z),Y,-.542,.542,.555,92,24,.034)
        disk(n,(x,y,z),Y,-.681,.681,.261,103,16,.02)
        for s in [-1,1]:
            disk(n,(x,y,z),Y,.641*s,.722*s,.226,100,8,.015)
def lower():
    rotor_detail('Recovery')
    n=component('Recovery','Swivel locks','维修臂回转座与限位盘')
    for s in [-1,1]:
        cap(n,SHOULDER+[0,4.878*s,0],(0,s,0),1.729,91)
        for x in [-.186,2.352]:
            plate(n,(x,4.778*s,19.64),(1.184,.313,1.547),92,.249,.041,axis='y')
            fastener(n,(x,4.923*s,19.674),(0,s,0),.232,101,103)
    with frame_at(n,(4.144,0,19.416)):
        plate_face(n,(0,0,0),5.907,1.878,1.31,93,.271,.061)
        with frame_at(n,(.725,0,.006)):louver(n,4.527,1.514,4,91,94)
    n=component('Arm.Lower','Ram assembly','下臂推杆、防护套与限位座')
    with arm_frame(n,SHOULDER,ELBOW) as length:
        for s in [1,-1]:
            # Side doubler leaves the recognizable team-colour rail visible.
            with frame_at(n,(0,s*2.542,0),yaw=0):
                outline=[(2.879,-2.473),(length-2.42,-2.452),(length-1.566,0.016),(length-2.612,2.531),(3.533,2.842),(2.98,2.31),(1.66,.09)]
                prism(n,'y',outline,*sorted([-.061*s,.208*s]),26,.058)
                outline=[(3.164,-1.832),(length-3.084,-1.839),(length-2.427,.041),(length-3.097,1.604),(3.179,1.744),(2.498,.089)]
                prism(n,'y',outline,*sorted([.194*s,.307*s]),23,.032)
                for x in (3.363,length-3.322):
                    for z in [-2.117,1.986]:
                        fastener(n,(x,.221*s,z),(0,s,0),.137,101,None)
                for x in np.linspace(4.316,length-4.186,4):
                    plate(n,(x,s*.257,.218),(.335,.247,3.113),25,.086,.028,angle=-25,axis='y')
            for x in [4.739,length-4.275]:
                plate(n,(x,s*1.422,1.611),(1.142,2.355,.802),92,.149,.041)
                fastener(n,(x,s*2.441,2.014),Z,.134,100,None)
        hydraulics(n,1.974,length-1.749,0,-1.694)
        for x in (1.983,length-1.747):
            plate(n,(x,0,-1.634),(1.246,3.846,1.058),27,.219,.061)
            disk(n,(x,0,-1.645),Y,-2.477,2.477,.327,100,22,.032)
        n0=component('Arm.Lower','Conduits','下臂沟槽双管、液压接头与束卡')
        with arm_frame(n0,SHOULDER,ELBOW):
            for s in [-1,1]:
                y=s*.611
                cable(n0,[(1.74,1.686*s,.491),(2.412,y,2.337),(4.531,y,2.418),
                          (11.72,y,2.344),(length-1.479,y,1.912),(length-.259,y,1.31)],.15)
                for x in [4.197,11.544]:
                    box(n0,(x,y,2.172),(.441,.527,.659),93,.041)
                    fastener(n0,(x,y,2.478),Z,.091,101,None)
            for x in [1.85,length-1.91]:
                box(n0,(x,0,.691),(1.278,3.761,2.56),93,.091)
    # Side pressure line retained on the moving link, with a pair of removable guard clamps.
    n=component('Arm.Lower','Ram guards','随臂压力管、保护箍与接头')
    with arm_frame(n,SHOULDER,ELBOW) as length:
        for s in [-1,1]:
            d=(0,s,0)
            for a in (4.431,length-4.679):
                disk(n,(a,s*2.507,2.318),d,-.15,.87,.419,94,16,.038)
                disk(n,(a,s*2.507,2.318),d,.28,.678,.522,100,8,.023)
                disk(n,(a,s*2.507,2.318),d,.819,1.077,.422,103,14,.029)
            cable(n,[(4.431,3.392*s,2.318),(4.73,3.644*s,2.585),(5.181,3.659*s,2.753),
                     (length-5.698,3.596*s,2.702),(length-4.997,3.574*s,2.628),
                     (length-4.679,3.339*s,2.318)],.19)
            for a in (6.274,length-6.492):
                plate(n,(a,3.148*s,2.149),(.537,1.399,1.471),26,.1,.036,axis='y')
                box(n,(a,3.828*s,2.447),(.496,.264,1.082),100,.045)
                fastener(n,(a,3.939*s,2.162),d,.132,101,None)
def upper():
    n=component('Arm.Upper','Shoulder plates','上臂加强片、肘部转轴盖与检修孔')
    for s in [-1,1]:
        cap(n,ELBOW+[0,4.419*s,0],(0,s,0),2.222,27)
        cap(n,HAND+[0,4.496*s,0],(0,s,0),1.812,92)
    with arm_frame(n,ELBOW,HAND)as length:
        for s in [-1,1]:
            v=(0,s,0)
            outline=[(1.771,-.374),(2.817,-1.918),(length-2.641,-2.658),(length-1.686,-1.171),
                     (length-1.642,.985),(length-2.843,2.74),(3.431,3.254),(2.513,2.214),(1.677,.696)]
            prism(n,'y',outline,*sorted([4.328*s,4.553*s]),27,.063)
            outline=[(2.354,-.397),(3.133,-1.33),(length-2.97,-1.916),(length-2.183,-.869),
                     (length-2.228,.741),(length-3.098,2.227),(3.739,2.651),(3.129,1.809),(2.278,.633)]
            prism(n,'y',outline,*sorted([4.518*s,4.694*s]),23,.051)
            for x,z in [(2.711,1.906),(2.914,-1.417),(length-2.717,-1.956),(length-2.692,2.132),(8.822,2.491)]:
                fastener(n,(x,4.532*s,z),v,.135,100,103)
            with frame_at(n,(12.716,4.671*s,.124),yaw=90*s):
                plate_face(n,(.018,0,0),2.613,2.626,.17,26,.236,.032)
                four(n,.115,0,0,2.218,2.193,.093)
                port(n,(.092,0,0),X,.938,105 if s>0 else 114,93)
                rim(n,(.089,0,0),X,.191,.465,.893,.766,93,28,.027)
            for x in [4.75,9.616]:
                plate(n,(x,s*4.701,.054),(.421,.218,2.689),26,.085,.038,axis='y')
                for z in [-1.109,1.101]:fastener(n,(x,s*4.817,z),v,.11,100,None)
            # Cable trunk on the inner side.
            cable(n,[(.84,3.319*s,1.456),(2.27,s*2.577,2.681),(5.629,s*2.41,2.825),
                     (12.44,s*2.411,2.811),(14.67,2.644*s,2.744),(length-.438,2.566*s,1.39)],.157,102)
            for x in [3.69,8.27,13.294]:
                plate(n,(x,s*2.415,2.677),(.451,.812,1.033),94,.108,.022)
                fastener(n,(x,s*2.404,3.183),Z,.142,101,None)
        plate(n,(7.601,0,2.416),(12.077,3.684,.657),93,.272,.065)
        plate(n,(7.679,0,2.728),(11.376,3.033,.279),92,.211,.042)
        grid4(n,7.594,0,2.857,10.686,2.429,.139)
        with frame_at(n,(10.591,0,2.894),pitch=90):
            louver(n,2.277,3.789,8)
        handle(n,(3.748,-.839,2.873),(3.748,.839,2.873),Z,.337,.084,100,94)
        for y in [-1.213,1.213]:
            hydraulics(n,6.171,length-3.242,y,-2.44)
            for x in [6.111,length-3.233]:
                box(n,(x,y,-1.799),(1.573,1.517,1.497),93,.068)
def pincers():
    n=component('Arm.Wrist','Knuckle','腕节锁销与前照工作灯')
    for s in [-1,1]:
        disk(n,HAND,(0,s,0),2.449,3.794,1.261,94,24,.041)
        for h in [-1,1]:
            center=FORKS+[0.,s*2.927,h*1.4]
            cap(n,center,(0,s,0),1.047,91)
            for t in [-1,1]:
                fastener(n,center+[t*1.173,-s*.042,.12],(0,s,0),.108,100,None)
        with frame_at(n,HAND+[2.312,s*2.445,.464]):
            plate_face(n,(.063,0,0),1.41,2.336,.623,91,.199,.039)
            port(n,(.313,0,.381),X,.543,112,100)
            plate_face(n,(.384,0,-.51),.746,.411,.184,114,.063,.021)
    for h,key in [(-1,'Bottom'),(1,'Top')]:
        c=FORKS+[0,0,h*1.4]
        n=component('Jaw.'+key,'Jaw shoe '+key,'爪指衬板与咬合齿 '+key)
        with frame_at(n,c):
            for s in [-1,1]:
                outline=[(.717,1.396),(1.35,1.397),(2.867,4.337),(4.283,4.95),(6.75,4.57),(8.578,3.04),(7.616,5.259),(5.048,6.082),(2.89,5.809),(1.686,5.171)]
                prism(n,'y',[(x,h*z)for x,z in outline],*sorted([s*1.472,s*1.774]),91,.042)
                for x,z in [(1.272,2.164),(2.563,4.865),(4.439,5.568),(6.737,5.191)]:
                    fastener(n,(x,s*1.769,z*h),(0,s,0),.154,101,103)
                disk(n,(7.979,1.515*s,4.031*h),(0,s,0),-.135,.271,.486,100,16,.021)
                disk(n,(7.979,1.515*s,4.031*h),(0,s,0),.209,.456,.268,103,8,.018)
            shoe=[(6.014,4.347),(7.169,4.311),(9.409,2.743),(9.565,1.148),(8.433,1.266),(7.483,2.69),(6.017,3.536)]
            prism(n,'y',[(x,h*z)for x,z in shoe],-1.646,1.646,100,.094)
            for j in range(4):
                a=6.323+.658*j;b=3.078-.714*j
                prism(n,'y',[(a,h*b),(a+.551,h*(b-.674)),(a+1.012,h*(b+.279)),(a+.422,h*(b+1.075))],-1.483,1.483,103,.047)
            for x,z in [(3.043,3.691),(4.581,4.239)]:
                box(n,(x,0,z*h),(.68,2.865,.509),103,.047,(0,-h*14,0))
            plate(n,(4.9,0,h*6.191),(3.184,2.716,.503),92,.18,.044,angle=5,axis='y')
            for j in range(4):
                box(n,(3.934+j*.631,0,h*(6.581-.054*j)),(.409,2.488,.269),100,.036,(0,h*4,0))
def make():
    lower();upper();pincers()
