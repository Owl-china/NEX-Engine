"""Tapered armoured tub, stepped mudguards and roof. All radii are in vehicle space."""
from fixtures import *

def tub():
    n=shell('Monocoque','折面主车体',main=True)
    # Stations read from FV XZ and YZ sections. Drop the belly and pinch its shoulders.
    def station(x,half,zbot,ztop,b,t):
        return [(x,-half+b,zbot),(x,half-b,zbot),(x,half,zbot+b*.68),(x,half,ztop-t*.76),
                (x,half-t,ztop),(x,-half+t,ztop),(x,-half,ztop-t*.76),(x,-half,zbot+b*.68)]
    loft(n,[station(*values)for values in [
        (-18.13,9.06,4.41,14.91,1.38,.64),(-16.49,9.36,4.06,15.32,1.55,.66),
        (-12.11,9.36,4.06,15.32,1.55,.66),(-11.887,9.36,4.06,12.234,1.55,.66),
        (-6.61,9.36,4.06,12.234,1.55,.66),(-3.63,9.36,4.92,12.234,1.55,.66),
        (11.81,9.36,4.92,12.234,1.55,.66),(12.08,9.36,4.92,15.32,1.55,.66),
        (12.44,9.36,4.92,15.32,1.55,.66),(17.81,9.36,4.92,10.6,1.27,.54),
        (20.82,8.94,5.86,7.96,.85,.39)]],89,.105)
    plate(n,(.05,0,10.93),(30.6,20.62,1.21),92,.88,.052,taper=(.2,.36))
    plate(n,(-11.6,0,4.24),(11.93,14.6,.67),94,.69,.085)
    plate(n,(8.1,0,5.08),(22.,13.6,.75),94,1.15,.094)
    # Bridge a rectangular roof to a circular opening, without a solid slab across the bearing.
    angles=np.arange(80)*2*pi/80
    d=np.stack([np.cos(angles),np.sin(angles)],1)
    a=d/np.max(np.abs(d)/[12.19,9.76],axis=1)[:,None]
    def edge(p,z):return np.column_stack((p,np.full(len(p),z)))
    loft(n,[edge(a,11.996),edge(a,15.147),edge(a*.98,15.434),edge(d*5.346,15.434),edge(d*5.346,11.996)],90,.057,True)
    disk(n,(0,0,0),Z,12.156,12.498,5.298,59,72,.04)
    rim(n,(0,0,0),Z,12.371,15.783,5.414,4.963,103,80,.052)
    # A strip of armour on the steep glacis below the panoramic windscreen.
    n=shell('Sloped nose','折线首甲与下护板',main=True)
    with frame_at(n,(19.08,0,9.36),pitch=-41.3):
        plate(n,(0,0,.12),(4.47,17.95,.77),89,.38,.09,taper=(.32,.46))
    prism(n,'y',[(18.44,5.14),(20.83,5.64),(21.04,6.11),(21.04,7.37),(20.4,7.74),(18.32,6.79)],-8.89,8.89,92,.084)
    # A transverse band of bullet-resistant glass, seal and roof eyebrow.
    n=shell('Cab glass','驾驶舱装甲玻璃与密封框',main=True)
    with frame_at(n,(14.58,0,13.59),pitch=-41.3):
        plate(n,(.06,0,.18),(6.08,17.95,.64),91,.57,.096,shift=(.14,0),taper=(.52,.49))
        plate(n,(-.07,0,.53),(4.42,16.23,.27),94,.43,.052)
        plate(n,(-.1,0,.68),(3.87,15.69,.154),62,.25,.035)
        for i in [0,-1,1]:
            plate(n,(-.081,5.32*i,.772),(3.33,5.09 if not i else 4.74,.11),105,.163,.035)
    plate(n,(12.13,0,15.725),(2.36,18.44,.76),90,.7,.079,shift=(.2,0),taper=(.08,.53))
    for s in [-1,1]:
        prism(n,'y',[(7.56,12.58),(7.56,15.23),(12.68,15.88),(16.71,12.26),(15.8,11.64)],*sorted([s*8.58,s*10.11]),90,.074)

def fenders():
    for s,tag in [(1,'L'),(-1,'R')]:
        n=shell('Fore wing '+tag,'前轮拱与灯座 '+tag,main=True)
        def span(a,b):return sorted([a*s,b*s])
        profile=[(4.83,5.6),(5.58,5.6),(5.87,7.01),(6.84,8.65),(8.53,9.826),(9.79,10.163),
                 (12.76,10.163),(14.24,9.72),(15.74,8.58),(16.79,6.94),(20.41,6.94),
                 (21.04,7.56),(20.92,9.49),(19.1,11.04),(17.95,11.66),(6.31,11.66),(4.83,10.34)]
        prism(n,'y',profile,*span(9,14.74),92,.104)
        plate(n,(19.12,s*12.17,7.48),(3.29,5.28,1.43),92,.34,.09,taper=(.44,.1))
        # Flat aft wings cover two wheel wells. Axle pitch and count follow FV, not the preceding tracked unit.
        n=shell('Rear wing '+tag,'双后轮箱梁 '+tag,main=True)
        profile=[(-20.07,6.19),(-20.37,6.77),(-20.37,9.84),(-19.26,12.35),(-17.47,13.39),
                 (-.04,13.39),(1.52,11.2),(1.52,6.57),(1.08,6.57),(.51,7.95),
                 (-1.04,9.52),(-2.63,10.14),(-5.28,10.14),(-6.98,9.52),(-8.39,8.36),
                 (-9.397,6.88),(-10.18,8.33),(-11.64,9.57),(-13.35,10.14),(-16.26,10.14),
                 (-17.96,9.57),(-19.29,8.27)]
        prism(n,'y',profile,*span(9,14.74),92,.097)
        # Angular recessed side gate in the longer inter-axle bay.
        n=shell('Side gate '+tag,'侧舱门与踏步座 '+tag,main=True)
        profile=[(1.02,8.64),(1.5,7.64),(1.6,3.16),(5.34,3.16),(5.34,10.62),(4.36,11.47),(1.2,11.47)]
        prism(n,'y',profile,*span(8.36,14.39),93,.078)
        plate(n,(3.41,s*14.39,7.32),(3.67,.53,7.21),91,.28,.074,axis='y')
        strip=shell('Unit band '+tag,'后轮翼板所属色 '+tag,main=True)
        plate(strip,(-8.9,s*12.01,13.402),(17.63,3.03,.202),23,.14,.033)
        with frame_at(strip,(-18.56,12.01*s,12.84),pitch=30):
            plate(strip,(0.,0,0),(2.09,3.03,.22),23,.17,.03)
        # Tapered fairing on the flank of the crew compartment.
        n=shell('Upper cheek '+tag,'上车体侧装甲 '+tag,main=True)
        prism(n,'y',[(-17.65,12.63),(-17.4,15.21),(11.68,15.28),(14.21,11.74),
                     (3.76,11.57),(1.53,10.64),(-.75,12.63)],*span(8.47,10.37),89,.092)
def deck():
    n=shell('Motive pack','后舱动力包盖板','Deck',True)
    plate(n,(-14.93,0,16.57),(6.52,17.26,4.28),92,.56,.086,shift=(-.14,0),taper=(.5,.8))
    plate(n,(-15.,0,18.68),(5.94,16.69,.36),91,.38,.055)
    plate(n,(-18.03,0,10.48),(1.13,17.36,10.89),90,.8,.14,axis='x')
    n=shell('Slewing collar','车体座圈与防尘环','Deck',True)
    rim(n,(0,0,0),Z,15.27,15.86,10.55,5.141,92,84,.079)
    lathe(n,(0,0,0),Z,[(15.81,5.116),(15.81,10.21),(16.47,9.71),(16.47,5.116)],92,84,True,.08)
    lathe(n,(0,0,0),Z,[(16.42,5.116),(16.42,9.72),(17.12,9.49),(17.12,5.116)],91,84,True,.054)
    rim(n,(0,0,0),Z,17.08,17.27,9.33,5.116,94,84,.033)
    rim(n,(0,0,0),Z,17.167,17.402,9.41,7.55,92,84,.031)
    rim(n,(0,0,0),Z,15.48,RACE,6.71,4.967,100,84,.042)
    rim(n,(0,0,0),Z,17.25,17.54,7.16,6.65,59,84,.028)
    # Raised aft portion of the guard is shortened to clear the entire turn of every module.
    for s in [-1,1]:
        with frame_at(n,yaw=s*124):
            trim_arc(n,np.zeros(3),Z,8.51,10.182,16.31,17.844,-.35,.35,91,12,.056)
def make():
    tub();fenders();deck()
