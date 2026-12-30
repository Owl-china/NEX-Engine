"""Shared open return arch and alternative rear deck fittings. Local GTNK coordinates."""
from parts import *
from config import fuel,large
seats=(4.241,9.684) if large else (4.5,9.49)
radius=1.507 if large else 1.035
half_length=3.155 if large else 2.78
R=radius/1.035
L=half_length/2.78
cell_z=10.061 if large else 10.217
pan_floor=cell_z+(9.039-10.217)*R
pan_width=2.198 if large else 1.63
pan_side=3.361 if large else 2.977


def sponson(n,s):
    y=lambda d:15+s*d
    def slab(x0,x1,a,b,z0,z1,m=88,r=.08):
        plate(n,((x0+x1)/2,y((a+b)/2),(z0+z1)/2),(x1-x0,b-a,z1-z0),m,r,.042)
    # Hollow aft wheel well. The load-bearing flanges sit either side of the
    # moving run, with a curved transition down to the original armour height.
    prism(n,'y',[(.025,7.78),(.245,7.572),(7.321,7.572),(8.003,7.41),(8.387,7.05),
                 (9.181,5.292),(9.568,4.967),(19.94,4.967),(19.94,9.36),(.025,9.36)],
          y(13.512),y(14.972),92,.071)
    prism(n,'y',[(.05,7.591),(1.674,6.85),(5.235,5.384),(9.669,4.903),(13.296,4.935),
                 (13.296,9.14),(.05,9.14)],y(7.096),y(7.75),94,.047)
    # Bridge does not fill the track channel. The two tops share a common
    # platform; the alternative tanks sit inside real lowered cut-outs.
    loft(n,[[(x,y(o),z) for x,o in [(.012,7.16),(3.17,7.16),(12,4.75),(20,7.01),(20,14.95),(.012,14.95)]]
            for z in (7.573,pan_floor)],90,.043)
    if not fuel:
        loft(n,[[(x,y(o),z) for x,o in [(.028,7.115),(3,7.019),(7,6.51),(12,5.51),(13,7.09),
              (20,7.12),(20,15),(.352,15),(.028,14.55)]]for z in (8.941,10)],88,.052)
    elif large:
        u,v=seats
        # Side rails drop slightly at the outer ends of the drums to let
        # the rolled cylinder seams and end stampings read in elevation.
        loft(n,[[(x,y(o),z)for x,o in [(2.07,7.05),(7,6.51),(12,5.504),(13,7.09),
             (20,7.118),(20,7.21),(2.07,7.21)]]for z in (pan_floor-.03,10)],88,.035)
        for a,b in [(.028,u-pan_width),(u+pan_width,v-pan_width),(v+pan_width,20)]:
            slab(a,b,10.5-pan_side,15,pan_floor-.036,10)
        for x in seats:
            slab(x-pan_width,x+pan_width,10.5+pan_side,15,pan_floor-.036,9.693)
            slab(x-pan_width,x+pan_width,14.64,15,9.646,9.865,89)
            slab(x-pan_width,x+pan_width,7.106,10.5-pan_side+.05,pan_floor-.036,10,94,.025)
    else:
        loft(n,[[(x,y(o),z)for x,o in [(.028,7.096),(3,7.019),(7,6.51),(12,5.504),(13,7.09),(20,7.12),(20,7.544),(.028,7.544)]]for z in (8.949,10)],88,.039)
        slab(.028,20,13.469,15,8.946,10)
        for a,b in [(.028,2.869),(6.125,7.86),(11.115,20)]:
            slab(a,b,7.5,13.497,8.949,10)
    for x in [1.135,4.091,6.699,9.842,13.849]:
        box(n,(x,y(10.53),7.438),(.242,6.091,.349),94,.053)
    # Reinforcing cleat, final-drive mounting, angled torque support.
    c=(3.24,y(7.122),4.351);a=(0,s,0)
    prism(n,'y',[(1.697,7.628),(2.054,4.042),(2.885,3.302),(3.885,3.322),
                 (5.905,5.682),(7.863,7.619)],y(6.682),y(7.551),93,.072)
    disk(n,c,a,-.65,.73,1.112,55,32,.054)
    rim(n,c,a,-.73,-.53,1.015,.766,100,32)
    disk(n,c,a,-.812,-.633,.741,92,24,.033)
    screws(n,(3.24,y(6.386),4.351),(0,-s,0),.891,8,.091,100,None)

def lip(n,s):
    y=lambda d:15+s*d
    a=(0,s,0)
    def shape(profile,lo,hi,m,be=.041):
        prism(n,'y',profile,y(lo),y(hi),m,be)
    shape([(.066,8.032),(.238,7.625),(7.271,7.625),(7.967,7.441),(8.344,7.106),
           (9.215,5.151),(9.573,4.89),(10.922,4.89),(10.922,9.772),(.316,9.772),(.066,9.51)],14.938,15.21,91)
    # Raised folded edge and matching inner return strip. Chamfer and flange
    # leave the drive sprocket completely visible in a side elevation.
    for off in (15.239,13.568):
        shape([(.204,7.822),(.232,7.561),(7.273,7.561),(8.008,7.346),(8.294,7.023),(9.201,5.016),
               (9.528,4.795),(10.892,4.795),(10.892,5.097),(9.644,5.097),(9.412,5.291),
               (8.545,7.23),(8.121,7.616),(7.333,7.822)],off-.128,off+.104,94,.03)
    for x0,x1 in [(.17,4.231),(4.302,8.434),(8.506,10.917)]:
        x=(x0+x1)/2
        plate(n,(x,y(14.773),9.917),(x1-x0,1.045,.231),89,.107,.031)
        plate(n,(x,y(15.219),8.788),(x1-x0-.089,.136,1.643),90,.135,.028,axis='y')
        if x>9:
            shape([(8.62,7.583),(9.722,5.325),(10.846,5.325),(10.846,7.907),(8.62,7.907)],15.198,15.311,90)
            for z in (5.523,7.573):fastener(n,(10.558,y(15.32),z),a,.092,100,94)
        else:
            plate(n,(x,y(15.295),8.389),(x1-x0-.513,.091,.139),89,.052,.023,axis='y')
        for u in [x0+.512,x1-.512]:
            hinge(n,(u-.275,y(15.313),9.439),(u+.275,y(15.313),9.439),.106,91)
            box(n,(u,y(15.338),9.129),(.226,.133,.454),93,.027)
            fastener(n,(u,y(15.416),8.941),a,.083,100,None)
            fastener(n,(u,y(15.298),8.134),a,.078,100,None)
    handle(n,(1.307,y(15.289),8.842),(2.966,y(15.289),8.842),a,.18,.045,100)


# Two transverse cylindrical cells per side. Port and starboard banks share
# the same seat spacing as the two existing fan packs. All feed lines remain
# on the visible side of the drum so that the rear turret swing stays clear.
def cell_id(s):
    return ' L' if s>0 else ' R'
def shells(s):
    n=part('Hull','Fuel | Drums'+cell_id(s),('左' if s>0 else '右')+'后甲板双油罐','Deck','Main')
    for x in seats:
        c=(x,15+s*10.5,cell_z)
        lathe(n,c,(0,s,0),[(d*L,r*R) for d,r in [(-2.78,.587),(-2.757,.803),(-2.707,.913),(-2.592,1.01),(-2.49,1.035),
             (2.49,1.035),(2.592,1.01),(2.707,.913),(2.757,.803),(2.78,.587)]],91,48)

def fittings(s):
    sign='左' if s>0 else '右'
    y=lambda d:15+s*d
    ax=np.array([0,s,0])
    for i,x in enumerate(seats):
        pieces=[]
        def item(key,cn):
            tag=part('Hull','Fuel | '+key+' '+str(i+1)+cell_id(s),sign+str(i+1)+' 号油罐'+cn,'Deck')
            pieces.append(tag)
            return tag
        c=np.array([x,y(10.5),cell_z])
        n=item('Saddle','鞍座与张带调节器')
        plate(n,(x,y(10.5),9.066),(2.984 if large else 3.16,5.825,.14),94,.186,.029)
        for a in [-1,1]:
            # Cast U-shaped shoe below a strap insulated with rubber.
            y1=y(10.5+a*1.716)
            shape=[(x-1.31,9.081),(x+1.31,9.081),(x+1.31,9.926),(x+1.047,9.926)]
            shape+=[(x+1.089*cos(t),cell_z+1.089*sin(t)) for t in np.linspace(-.38,.38-pi,17)]
            shape.extend([(x-1.047,9.926),(x-1.31,9.926)])
            prism(n,'y',shape,y1-.259,y1+.259,93,.037)
            box(n,(x,y1,9.135),(2.972,.662,.131),90,.035)
            rim(n,c,ax,a*1.716-.207,a*1.716+.207,1.062,1.017,102,44,.009)
            rim(n,c,ax,a*1.716-.154,a*1.716+.154,1.099,1.051,89,44,.016)
            for h in [-1,1]:
                rim(n,c,ax,a*1.716+h*.124-.018,a*1.716+h*.124+.018,1.112,1.081,100,40,.008)
                # Trunnion, threaded leg and lock nut.
                q=(x+h*1.239,y1,10.069)
                box(n,(x+h*1.142,y1,10.055),(.362,.327,.222),55,.036)
                disk(n,q,Y,-.208,.208,.121,100,16,.012)
                disk(n,(x+h*1.344,y1,9.128),Z,.011,.974,.064,100,12,.007)
                disk(n,(x+h*1.344,y1,9.128),Z,.834,.972,.111,101,6,.012)
                fastener(n,(x+h*1.345,y1,9.196),Z,.094,100,94)
        for a in [-1,1]:
            k=2.485*a
            rim(n,c,ax,k-.067,k+.067,1.075,.996,92,48,.022)
            torus(n,c+ax*(k-.085*a),ax,1.033,.027,100,44,6)
            rim(n,c,ax,.652*a-.052,.652*a+.052,1.058,1.018,90,48,.013)
        n=item('End cap','封头与检修盖')
        for a in [-1,1]:
            u=ax*a
            torus(n,c+u*2.734,u,.856,.059,90,44,8)
            disk(n,c,u,2.735,2.793,.703,92,40,.022)
            torus(n,c+u*2.799,u,.655,.037,89,40,7)
            disk(n,c,u,2.787,2.836,.515,91,32,.017)
            disk(n,c,u,2.832,2.872,.126,100,8,.016)
            disk(n,c,u,2.868,2.884,.069,60,6,.007)
            if a>0:
                # Embossed quarter turn and drain beneath the inspection plate.
                box(n,(x,y(13.387),cell_z),(.239,.046,.057),100,.009,(0,33,0))
                fastener(n,(x,y(13.258),cell_z-.78),ax,.109,55,93)
        n=item('Filler','斜置注油口与保险扣')
        # Angled shallow neck, knurled lid and bail. The offset also puts the
        # filler next to the outer walkway, away from the crew compartment.
        d=unit((-.68,0,.733));q=c+ax*1.092
        disk(n,q,d,.958,1.066,.353,93,24,.023)
        disk(n,q,d,1.038,1.164,.272,55,24,.019)
        disk(n,q,d,1.141,1.235,.313,89,24,.018)
        torus(n,q+d*1.212,d,.29,.031,100,22,6)
        disk(n,q,d,1.227,1.259,.204,94,20,.01)
        for a in [-1,1]:disk(n,q+ax*a*.284,d,1.171,1.261,.072,100,10,.011)
        handle(n,q+d*1.243+ax*.148,q+d*1.243-ax*.148,d,.077,.036,100,91)
        # Rescale each saddle in cylinder space, so both rims remain circular.
        # The flexible lines below instead use the true length between centres.
        if large:
            for key in pieces:
                for verts,faces,mat,bevel in groups[key]:
                    verts[:]=c+(verts-c)*np.array([R,L,R])
        n=item('Union','接头和弯管')
        for a in [-1,1]:
            d=unit((a*.91,0,.414))
            q=c+ax*(2.108*L)+d*(radius-1.035)
            disk(n,q,d,.974,1.096,.221,93,20,.019)
            disk(n,q,d,1.078,1.248,.148,104,8,.016)
            disk(n,q,d,1.21,1.312,.11,100,14,.012)
            disk(n,q,d,1.269,1.316,.124,101,14,.009)
            p=q+d*1.301
            if a<0 and i==1:continue
            if a>0 and i==0:
                q2=np.array([seats[1],q[1],cell_z])+unit((-.91,0,.414))*(1.301+radius-1.035)
                flex(n,[p,p+[.208,0,.088],p+[.52,0,.187],(p+q2)*.5+[0,0,.128],
                        q2+[-.52,0,.187],q2+[-.208,0,.088],q2],.084,102,10,4)
            else:
                g=np.array([x+a*(2.358 if large else 1.737),q[1],10.014])
                disk(n,g,Z,-.052,.065,.174,94,16,.017)
                disk(n,g,Z,.059,.178,.127,100,6,.009)
                flex(n,[p,p+d*.164,g+[0,0,.796],g+[0,0,.46],g+[0,0,.167]],.084,102,10,4)
