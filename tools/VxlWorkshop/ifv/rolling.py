"""Six off-road wheels. Continuous carcasses, staggered angular tread and recessed ventilated rims."""
from fixtures import *
def side(s):return (0,s,0)
def wheel(i,x,s):
    pt=np.array([x,s*WHEELY,WHEELZ])
    v=side(s)
    k=idwheel(i,s)
    n=component('Roll.'+k,'Wheel tyre '+k,'负载轮胎 '+k,'Axles',True)
    # One revolved casing. Sidewall blends smoothly into the shoulder.
    section=[(-2.23,2.228),(-2.47,2.451),(-2.57,2.84),(-2.64,3.29),(-2.595,3.72),(-2.433,4.157),
             (-2.153,4.421),(-1.817,4.503),(-.68,4.554),(.68,4.554),(1.817,4.503),(2.153,4.421),
             (2.433,4.157),(2.595,3.72),(2.64,3.29),(2.57,2.84),(2.47,2.451),(2.23,2.228)]
    lathe(n,pt,v,section,102,88,True)
    n=component('Roll.'+k,'Wheel rim '+k,'轮辋与中心轮毂 '+k,'Axles',True)
    rim(n,pt,v,-2.35,2.35,2.384,2.054,94,64,.052)
    rim(n,pt,v,2.26,2.523,2.482,2.131,91,64,.053)
    disk(n,pt,v,-2.398,1.797,2.17,59,52,.04)
    disk(n,pt,v,1.716,2.184,1.768,91,48,.048,1.604)
    disk(n,pt,v,2.051,2.327,1.5,92,48,.058)
    disk(n,pt,v,2.22,2.614,.94,100,36,.065,.808)
    disk(n,pt,v,2.59,2.74,.796,94,32,.051,.69)
    n=shell('Drive axle '+k,'轮边传动与承载座 '+k,'Body',True)
    disk(n,pt,v,-6,-2.318,.727,103,28,.04)
    disk(n,pt,v,-4.94,-2.672,.994,94,28,.061,1.2)
    disk(n,pt,v,-3.438,-2.39,1.54,58,32,.069,1.659)
def cleat(n,pt,sgn,theta,poly,m):
    # Real depth and angled shoulder faces. Follow the cylindrical surface for each tread pad.
    u=np.asarray(poly);p=u.mean(0)
    rows=[]
    for scale,h in [(1.035,0.),(1.,.287),(.905,.344)]:
        a=p+(u-p)*np.array([1 if h==0 else scale,.968 if h>0 else 1.031])
        t=theta+a[:,0]/4.79
        y=a[:,1]
        r=4.468+h-np.maximum(0,abs(y)-1.34)*.068-np.maximum(0,abs(y)-2.064)*.52
        rows.append(pt+np.stack([r*np.sin(t),y*sgn,-r*np.cos(t)],1))
    loft(n,rows,m,0)
def finish(i,x,s,fine):
    pt=np.array([x,s*WHEELY,WHEELZ]);v=side(s)
    k=idwheel(i,s)
    n=component('Roll.'+k,'Tread '+k,'交错胎块与排泥沟 '+k,'Axles',True)
    for j in range(26):
        phase=2*pi*j/26+(i*.038+s*.016)
        for sign in [-1,1]:
            a=phase+(sign-1)*.03
            cleat(n,pt,sign,a,[(-.35,.056),(.26,.06),(.492,.26),(.376,.779),(.221,.964),(-.294,.812),(-.271,.52),(-.472,.356)],122)
            cleat(n,pt,sign,a,[(-.263,1.005),(.128,1.126),(.352,1.094),(.511,1.34),(.825,2.148),
                               (.814,2.36),(.143,2.439),(-.01,2.26),(-.127,1.722),(-.385,1.352)],122)
            # Each shoulder dog extends below the crown as a raised sidewall protector.
            a+=.102
            def dog(scale):
                return [pt+np.array([r*sin(a+t),sgn*sign,-r*cos(a+t)])for t,r,sgn in
                       [(-.077*scale,4.19,2.28),(.069*scale,4.19,2.28),(.061*scale,3.81,2.51),(.016*scale,3.67,2.54),(-.033*scale,3.74,2.55)]]
            loft(n,[dog(1.),np.array(dog(.86))+[0,sign*.122,.0]],102,.0)
    if not fine:return
    n=component('Roll.'+k,'Wheel moulding '+k,'胎壁模线、方向指示 '+k,'Axles')
    for r,y,th in [(3.588,2.608,.038),(3.51,2.618,.027),(3.151,2.631,.024),(2.817,2.556,.029),(2.772,2.551,.033)]:
        torus(n,pt+np.array(v)*y,v,r,th,122,68,6)
    for j in range(12):
        a=(j+.42)*pi/6
        trim_arc(n,pt,v,3.263,3.455,2.612,2.659,a,a+.139,122,5,.0)
        for t in (.184,.235):
            trim_arc(n,pt,v,3.275,3.437,2.611,2.667,a+t,a+t+.021,122,1,0)
    # Recessed vent gaps in the dish. Dark backing represents the brake drum.
    n=component('Roll.'+k,'Wheel fasteners '+k,'通风孔、螺柱与气嘴 '+k,'Axles')
    for j in range(10):
        a=2*pi*j/10
        trim_arc(n,pt,v,1.485,2.205,1.732,2.193,a-.12,a+.12,91,4,.041)
    rim(n,pt,v,2.117,2.236,2.113,1.975,90,60,.021)
    torus(n,pt+np.array(v)*2.473,v,2.172,.063,100,60,6)
    rim(n,pt,v,2.282,2.386,1.466,1.36,91,48,.021)
    rim(n,pt,v,2.29,2.438,.994,.886,94,44,.025)
    screws(n,pt+np.array(v)*2.339,v,1.19,10,.122,101,103,0.)
    screws(n,pt+np.array(v)*2.501,v,2.324,20,.0602,101,None,.06)
    disk(n,pt,v,2.675,2.814,.482,100,12,.036)
    disk(n,pt,v,2.802,2.883,.311,103,8,.021)
    disk(n,pt,v,2.869,2.911,.205,101,6,.015)
    for a in [.204,pi+.204]:
        p=pt+np.array([1.505*cos(a),2.195*s,1.505*sin(a)])
        disk(n,p,v,-.068,.113,.106,100,10,.011)
        disk(n,p,v,.101,.18,.065,59,8,.0)
    valve=pt+np.array([1.99*cos(.295),2.215*s,1.99*sin(.295)])
    disk(n,valve,v,-.171,.242,.069,102,10,.01)
    disk(n,valve,v,.193,.297,.082,103,10,.01)
def components(fine):
    for i,x in enumerate(AXLES):
        for s in (1,-1):
            wheel(i,x,s)
            finish(i,x,s,fine)
