"""Raised Allied insignia. The face coordinates follow the original Allied debriefing panel.
The upper-left of the panel is the origin of this independent drawing. Flip the mounting
tangent on the opposite side of a vehicle, never the face of the eagle.
"""
from parts import np,unit,loft

def allied_eagle(n,center,normal,width,up=(0,0,1),relief=1):
    front=unit(normal)
    right=unit(np.cross(up,front))
    top=unit(np.cross(front,right))
    center=np.array(center)
    k=width/320
    def point(x,y,z):
        return center+k*((x-211)*right+(127-y)*top+z*relief*front)
    def leaf(profile,m,base,end):
        # Front depth may change along a straight fold. A small overlap at the
        # root connects each stamp to the mounting face or the previous layer.
        def loop(h):
            return [point(x,y,h if not callable(h) else h(x,y)) for x,y in profile]
        loft(n,[loop(base),loop(end)],m,0)
    # Doubled, open triangular outline with a light on the inside chamfer.
    A=[(110,37),(312,37),(211,219)]
    B=[(114.35,39.6),(307.65,39.6),(211,213.7)]
    C=[(119,42.5),(303,42.5),(211,207.5)]
    for i in range(3):
        j=(i+1)%3
        leaf([A[i],A[j],C[j],C[i]],124,-.74,1.21)
        leaf([A[i],A[j],B[j],B[i]],123 if i!=2 else 125,1.16,2.22)
        leaf([B[i],B[j],C[j],C[i]],122 if i==0 else 123,1.17,2.51)
    # The folded strips trace a curved wing edge. On each feather the upper
    # facet rises towards the central spine, the lower facet drops away.
    outer=[(51,43),(52,55.85),(55,66.2),(60.4,78.5),(68.3,89.6),
           (81.7,100.4),(99.8,110.1),(120.1,118.3),(135.2,122.5),(146.2,125.4),(155,127)]
    roots=[(182,77.2),(183,82.4),(184,86.2),(185,89.1),(186,92.1),
           (187,94.4),(188,96.5),(189,98.35),(190.4,100.1),(191.4,101.9),(192.4,104.2)]
    def mirror(p,s):return (211+s*(211-p[0]),p[1])
    def lerp(p,q,u):return ((1-u)*p[0]+u*q[0],(1-u)*p[1]+u*q[1])
    for s in (-1,1):
        for i in range(len(outer)-1):
            a,b,c,d=[mirror(q,s) for q in [outer[i],roots[i],roots[i+1],outer[i+1]]]
            # A wide silver face followed by the dark return of the pressing.
            u,v=lerp(a,d,.74),lerp(b,c,.74)
            leaf([a,b,c,d],124,-.56,2.76)
            def fold(p,q,high,low):
                x,y=p;dx=q[0]-x;dy=q[1]-y
                v=(d[0]-x)*dy-(d[1]-y)*dx
                return lambda X,Y: high+(low-high)*((X-x)*dy-(Y-y)*dx)/v
            leaf([a,b,v,u],122 if i<7 else 123,2.66,fold(a,b,3.72,5.48))
            leaf([u,v,c,d],125,2.64,fold(u,v,5.05,2.99))
        # Five-part fanned tail, tucked under the breast.
        for i,(a,b) in enumerate([((204,134),(185.1,152.7)),((207,140),(192,164)),((209.5,144),(201.4,183))]):
            c=[(191.1,163),(200.15,181.2),(210.45,199.6)][i]
            d=[(206,142),(209,146),(211,150)][i]
            poly=[mirror(z,s)for z in (a,b,c,d)]
            leaf(poly,123 if i==1 else 122,-.4,3.76)
            leaf([mirror(z,s) for z in (a,b,lerp(b,c,.32),d)],125 if i else 123,3.71,4.2)
    # Breastplate has a forward central ridge and two distinct shoulders.
    for s in (-1,1):
        leaf([mirror(p,s)for p in [(211,82),(181.6,98.6),(211,161.8)]],124,-.6,5.39)
        leaf([mirror(p,s)for p in [(211,85),(184,99.2),(211,156.4)]],122 if s<0 else 123,5.32,
             lambda x,y:7.94-abs(x-211)*.068)
    # The left-looking hooked bill, notch over the eye and swept-back nape
    # come from the Allied insignia; the counter-space under the bill stays open.
    head=[(189.7,77.6),(195.1,60.8),(221.35,51.0),(216.55,61.5),(230.4,91.3),
          (211,115.5),(193.5,95.2),(202.4,84.5),(203.5,76.6),(195,81.3),
          (189.9,88.9),(191.7,79.6)]
    leaf(head,124,-.42,8.23)
    leaf([(190.2,77),(195.4,61.3),(220.1,52.1),(212.5,62.9),(227.9,92.3),
          (211.2,111.9),(194.2,94.9),(202.9,84.1),(204.4,75.3),(195.4,79.3),
          (190.65,86.4),(192.5,79.4)],122,8.17,9.15)
    leaf([(220.1,52.1),(215.3,61.6),(229.6,91.3),(227.9,92.3),(212.5,62.9)],125,8.16,9.19)
    leaf([(194.1,95),(202.9,84.1),(211.2,111.9)],123,9.07,9.49)
    leaf([(194.75,70.45),(200.5,64.8),(197.1,73.9),(194.7,74.6)],62,9.04,9.9)
    leaf([(190.1,77.8),(194.8,73.9),(198.9,75.8),(195,80.1),(190.1,87.7)],95,9.07,9.81)
