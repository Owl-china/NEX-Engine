"""Access fittings. No changes to the five rotating cutters or the dumping sweep."""
from mkit import *
def fit():
    for s in (-1,1):
        end,zh=flank(s)
        a=np.array([0,s,0])
        def y(o):return M+s*o
        # Protected access to the upper machinery and inboard cabin service bay.
        n=group('Pack','Catwalk'+end,zh+'折叠踏梯、踏板和扶手','Frame')
        plate(n,(25.49,y(12.86),10.068),(9.073,3.206,.548),94,.297,.081)
        for q in (21.432,25.352,29.435):
            side(n,[(q-.217,9.216),(q+.226,9.216),(q+.328,9.986),(q-.34,9.986)],y(12.641),2.75,92,.051)
        for k in range(19):
            box(n,(21.662+.426*k,y(13.252),10.39),(.214,2.032,.143),55,.026,(0,14,0))
        plate(n,(25.494,y(14.337),10.458),(8.809,.21,.558),91,.156,.049,axis='y')
        for q in (21.518,23.957,26.918,29.403):
            fastener(n,(q,y(14.472),10.465),a,.113,100,94)
        for q in (21.594,29.481):
            handle(n,(q,y(14.417),14.443),(q,y(14.417),18.215),a,.447,.096,100,94)
            for z in (15.027,17.778):
                disk(n,(q,y(14.854),z),Z,-.175,.177,.104,111,12,.01)
        for q in (24.539,26.493):
            hinge(n,(q-.352,y(14.418),10.53),(q+.352,y(14.418),10.53),.179,100)
            box(n,(q,y(14.669),9.604),(.226,.32,1.749),93,.052,(s*9,0,0))
            fastener(n,(q,y(14.964),8.852),a,.114,100,55)
        plate(n,(25.51,y(14.813),8.784),(2.548,.668,.257),92,.116,.041)
        for j in range(7):box(n,(24.551+j*.32,y(14.815),8.939),(.138,.522,.101),100,.018)
        # Small slatted radiator in the angled shoulder; plate and slats use
        # the same local tangent as the shoulder, not an axis-aligned sticker.
        n=group('Pack','Roof intake'+end,zh+'斜肩进风栅与外部搭扣','Frame')
        u=np.array([0,s*.829,.56]);t=unit([0,-s*.56,.829])
        p=np.array([27.697,y(12.761),23.877])
        def railplate(at,w,h,dep,m,b):
            loft(n,[[at+np.array(X)*w*.5*j+t*h*.5*k+u*dep*.5*l
                 for j,k in ((-1,-1),(-1,1),(1,1),(1,-1))]for l in (-1,1)],m,b)
        railplate(p,4.317,3.679,.333,28,.068)
        railplate(p+u*.183,4.022,3.4,.217,23,.043)
        railplate(p+u*.31,3.558,2.951,.163,61,.021)
        for j in range(8):
            c=p+u*.421+t*.353*(j-3.5)
            railplate(c,3.317,.204,.188,93,.034)
        railplate(p+u*.533,.113,2.937,.123,100,.017)
        for k in (-1,1):
            for j in (-1,1):
                fastener(n,p+u*.298+np.array(X)*1.893*k+t*1.521*j,u,.114,100,94)
        n=group('Pack','Bus duct'+end,zh+'侧母线护罩与维护踏点','Frame')
        for j in (-1,1):
            high=np.array([30.601,y(10.879+j*.286),22.304])
            low=np.array([31.611,y(10.878+j*.289),20.108])
            disk(n,high,X,-1.764,.461,.31,94,8,.028)
            disk(n,high,X,.412,.687,.283,100,8,.018)
            disk(n,high,X,.57,.821,.205,55,12,.017)
            disk(n,high,X,-.104,.171,.318,100,12,.024)
            disk(n,low,Z,-.19,.412,.288,55,12,.019)
        for z in (13.51,19.12):
            box(n,(31.406,y(12.966),z),(1.101,.251,.256),90,.057)
            fastener(n,(31.439,y(13.088),z),a,.096,101,None)
        n=group('Cab','Runners'+end,zh+'前舱沿条与指示器','Cab')
        # Forward fender markers, a turning light and the lateral service plug.
        p=np.array([37.811,y(10.381),11.528])
        plate(n,p,(2.187,1.741,1.76),91,.274,.092)
        lamp(n,p+.828*a,a,.413,116)
        handle(n,p+.754*a+[0,0,-.628],p+.754*a+[0,0,.622],a,.494,.071,100,94)
        for j in range(3):
            plate(n,(38.781,y(8.459+j*.598),14.3),
                 (.659,.316,3.927-j*.326),93,.119,.036,axis='y')
        # Prominent hydraulic feed and return. Keep the drive panel's lower
        # half free for the safety chevrons and serial stencil.
        n=group('Arm','Hydraulics'+end,zh+'双油路、管卡及检修口','Mill')
        cy=14.157+11.171*s
        for j in range(2):
            dz=.39*j
            p=np.array([43.899,cy+s*1.52,12.769+dz]);r=np.array([52.014,cy+s*1.352,8.751+dz])
            path=[p,p+[.47,.58*s,.17],[45.264,cy+s*2.089,12.486+dz],
                [47.009,cy+s*1.987,11.422+dz],[50.693,cy+s*2.012,9.377+dz],r+[-.314,.534*s,.178],r]
            rail(n,path,.128 if j else .145,55 if j else 102)
            for c in (p,r):
                disk(n,c,a,-.368,.411,.209,100,8,.024)
                rim(n,c,a,.214,.401,.236,.191,104,12,.017)
        for x,z in ((45.983,12.229),(49.347,10.357)):
            box(n,(x,cy+1.609*s,z),(.391,1.188,1.082),93,.067,(0,28.5,0))
            box(n,(x,cy+2.202*s,z),(.344,.198,1.166),100,.049,(0,28.5,0))
            for k in (-1,1):
                fastener(n,(x+.204*k,cy+2.298*s,z+.396*k),a,.086,101,55)
        for x,z in ((46.04,10.26),(49.743,8.264)):
            fastener(n,(x,cy+s*1.484,z),a,.137,101,55)
        for ang in (135,168,202,245):
            t=radians(ang)
            c=np.array([54.015+2.971*cos(t),cy,5.795+2.971*sin(t)])
            box(n,c,(.242,2.609,.297),100,.043,(0,-ang,0))
        # Service struts around the crown of the transverse beam.
        n=group('Skip','Rail'+end,zh+'斗侧钢箍与安全踏梁','Hopper')
        for x,z,q,v in [(1.634,14.087,1.864,22.092),(18.046,23.368,19.039,24.629)]:
            handle(n,(x,y(12.323),z),(q,y(12.376),v),a,.608,.119,100,131)
        for j in range(4):
            z=14.758+j*2.045
            handle(n,(2.548,y(12.377),z),(4.783,y(12.377),z),a,.323,.101,100,132)
        for j in range(2):
            x=3.442+j*12.44
            plate(n,(x,y(12.522),25.087),(2.156,.176,.791),132,.096,.039,axis='y')
            plate(n,(x,y(12.655),25.087),(1.74,.112,.412),111,.078,.019,axis='y')
        for y0 in [6.21,14.5,22.79]:
            # Vertical corner guards continue around the front face of the
            # hopper. Retaining strips are visible only in the raised state.
            yy=y0+s*3.309
            link(n,(13.671,yy,13.346),(21.364,yy,24.702),.38,.281,131,.062)
            for j in range(5):
                point=np.array([13.926+j*1.789,yy,13.916+j*2.62])
                fastener(n,point+np.array([.102,0,-.079]),(.83,0,-.56),.119,100,55)
        n=group('Chassis','Knuckles'+end,zh+'尾梁垫板与肘板','Frame')
        side(n,[(3.513,8.307),(4.491,6.717),(5.384,6.492),(6.382,6.921),(7.203,8.913)],y(13.661),.218,91,.069)
        for x in (4.506,5.456,6.342):
            fastener(n,(x,y(13.791),7.841),a,.144,101,55)
        plate(n,(5.752,y(12.123),7.213),(1.945,3.041,1.237),93,.25,.063)
        # Hydraulic lines down the inner faces of the lift brackets.
        for j in (-1,1):
            rail(n,[(17.564,y(12.538+j*.177),10.418),(18.439,y(12.678+j*.177),10.711),
                (19.24,y(12.836+j*.177),11.684),(20.521,y(12.946+j*.177),12.551)],.115,102)
            disk(n,(20.345,y(12.946+j*.177),12.489),X,-.109,.275,.209,100,8,.013)
