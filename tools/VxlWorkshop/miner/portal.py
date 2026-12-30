"""Silver chronosphere ring and its four white, segment-shaped terminals."""
from mkit import *
C=np.array([34.498,14.389,14.085])
angles=(23.,66.,114.,157.)
def polar(t,r,x=0):
    a=radians(t)
    return C+[x,r*cos(a),r*sin(a)]
def coil(name,cn,p=False):return group('Halo',name,cn,'Ring',p)
def arc(n,angle,width,r0,r1,d0,d1,m,k=20,b=.028):
    trim_arc(n,C,X,r0,r1,d0,d1,radians(angle-width/2),radians(angle+width/2),m,k,b)
def primary():
    n=coil('Arch','超时空环承载体',True)
    arc(n,90,226,7.115,10.038,-1.759,1.855,56,64,.084)
    arc(n,90,220,7.696,10.149,-1.536,1.54,100,64,.085)
    plate(n,(34.185,14.4,7.268),(4.37,11.126,5.683),93,1.341,.122,taper=(-.552,-2.686))
    plate(n,(35.127,14.376,14.331),(7.81,13.876,9.436),94,2.741,.172,axis='x',taper=(.641,-.235))
    n=coil('Caps','四个银白色弧形端子',True)
    for k,t in enumerate(angles):
        arc(n,t,31,7.473,10.977,-2.165,2.165,101,12,.105)
        arc(n,t,25,8.312,11.491,-1.98,2.235,142,14,.104)
        arc(n,t,22,10.405,11.662,-1.514,1.727,143,12,.109)
def trim():
    n=coil('Conduit','外环导体、冷却翅片与绝缘条')
    for offset in (-1.573,1.573):
        arc(n,90,224,9.734,10.309,offset-.157,offset+.157,93,72,.036)
        arc(n,90,221,7.308,7.641,offset-.247,offset+.247,90,72,.041)
    for offset,m in [(-1.162,100),(-.808,104),(0,55),(.808,104),(1.162,100)]:
        rail(n,[polar(t,10.203,offset)for t in np.linspace(-17.9,197.9,49)],.122,m)
    for i,(theta,width) in enumerate([(-6.,21.),(44.5,11.),(90,16.),(135.5,11.),(186.,21.)]):
        for off in (-1,1):
            arc(n,theta,width-.5,10.149,10.389,off*.701-.09,off*.701+.09,55,10,.012)
            arc(n,theta,width,8.481,8.951,off*1.861-.081,off*1.861+.081,145,10,.014)
        arc(n,theta,width-.5,10.259,10.442,-.414,.414,145,12,.018)
        for t in np.linspace(theta-width/2,theta+width/2,int(width/2.25)+1):
            arc(n,t,1.092,9.977,10.39,-1.281,-.476,100,2,.016)
            arc(n,t,1.092,9.977,10.39,.476,1.281,100,2,.016)
    for k,t in enumerate(angles):
        n=coil('Node '+str(k+1),'第 '+str(k+1)+' 端子陶瓷壳、线圈与检修环')
        # Interrupted bands concentric to the toroid. The four ivory crowns
        # are physical housings and remain neutral when the team colour changes.
        for u in (-1,1):
            arc(n,t+u*14.875,2.65,7.786,11.126,-2.264,2.265,94,3,.036)
            arc(n,t+u*13.901,1.17,8.488,11.446,-2.143,2.142,100,3,.036)
            arc(n,t+u*11.568,1.164,9.069,11.558,-2.012,2.194,145,3,.018)
            arc(n,t+u*9.72,1.,11.458,11.752,-1.585,1.776,101,3,.028)
        arc(n,t,16.933,11.571,11.829,-1.299,1.398,143,12,.053)
        for u in (-1,1):
            for t0 in [t-6.691,t+6.691]:
                a=unit(polar(t0,1)-C)
                p=polar(t0,11.814,u*1.04)
                fastener(n,p,a,.119,100,94)
            # Outboard service plate. Circular components use the true torus
            # centre and the normal of the mounting face.
            p=polar(t,9.451,u*2.142);d=(u,0,0)
            disk(n,p,d,-.136,.172,1.464,93,32,.032)
            rim(n,p,d,.151,.276,1.318,1.021,101,32,.032)
            disk(n,p,d,.138,.222,.982,95,28,.023)
            rim(n,p,d,.201,.269,.791,.586,145,32,.016)
            disk(n,p,d,.218,.334,.539,100,16,.016)
            disk(n,p,d,.331,.349,.359,55,8,.009)
            screws(n,p+[.278*u,0,0],d,1.175,8,.094,100,None)
            for at in [-10.86,10.86]:
                for r in (8.623,10.7):
                    fastener(n,polar(t+at,r,u*2.245),d,.137,101,93)
        # Pair of insulated bus feeds at each connector.
        for u in (-1,1):
            points=[polar(t+u*a,r,x0)for a,r,x0 in [(12.464,8.88,-2.149),(14,8.92,-2.628),
                (16.21,8.74,-2.412),(18.063,8.002,-2.427),(18.622,7.452,-1.732)]]
            rail(n,points,.127,102)
            collar(n,points[0],(-1,0,0),.224,104)
    n=coil('Sump','下部环座、冷却软管与锁止机构')
    for s in (-1,1):
        c=np.array([34.282,C[1]+s*9.287,11.133]);a=(0,s,0)
        plate(n,c,(4.632,2.887,3.707),92,.385,.112,axis='y')
        plate(n,c+[0,1.404*s,.21],(4.145,.268,2.524),94,.289,.072,axis='y')
        plate(n,c+[0,1.56*s,.233],(3.714,.234,1.931),91,.264,.049,axis='y')
        for x in (-1.456,1.456):
            for z in (-.324,.84):fastener(n,c+[x,1.711*s,z],a,.139,100,55)
        for x in (-.896,0,.896):
            box(n,c+[x,1.721*s,.172],(.364,.154,1.248),55,.046,(0,-23,0))
        for j in (-1,1):
            rail(n,[(31.204,C[1]+9.31*s,12.704+.477*j),(31.825,C[1]+10.434*s,13.498+.477*j),
                 (33.168+.351*j,C[1]+10.953*s,13.866+.511*j),
                 (34.408+.607*j,C[1]+10.74*s,14.586),(34.723+.57*j,C[1]+9.903*s,15.366)],.166,55, )
    # Narrow coloured conductor inside the arch. It uses the small remap
    # strip present on the rear face of the original dark cab bulkhead.
    arc(n,90,128,6.169,6.768,36.002-C[0],36.859-C[0],26,44,.036)
    arc(n,90,130,6.839,7.115,1.665,2.026,100,44,.039)
