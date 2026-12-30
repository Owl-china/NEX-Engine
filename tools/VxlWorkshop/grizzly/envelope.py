import parts as p
from parts import np,part
# Parametric archive transfer. The original envelopes are expressed in their own voxel frames.
hull,tur,gun=p.roles
D=94;M=92;J=90;S=88;B=23;V=25;T=60;R=62
names={'Lower hull':'车体与前下装甲','Turret race':'座圈与防尘裙','Turret base':'炮塔底座','Cheeks':'炮塔主体与肩甲','Gun cradle':'炮盾与摇架','Hatch foundation':'舱盖底板与观瞄基座','Weapon station':'车顶观瞄座','Barrel jacket':'护套及炮口'}
def label():
    sub=section.split(' ')[0]
    atlas='Turret' if parent==tur else 'Systems' if parent==gun else {'Tracks':'Running','Cooling':'Deck'}.get(sub,'Chassis')
    zh=names[section] if section in names else ('右' if '-1' in section else '左')+{'Tracks':'履带内衬','Deck':'翼子板和侧箱','Cooling':'通风与检修口'}[sub]
    return part(parent,section,zh,atlas,'Main')
def loft(levels,m,b=0):
    p.loft(label(),levels,m,b)
def rect(a,b,c,d,r):
    return p.frame(((a+b)/2,(c+d)/2),b-a,d-c,r)
def box(x,y,z,l,w,h,m,b=.05,r=0):
    p.plate(label(),(x,y,z),(l,w,h),m,r,b)
def side(a,y,w,m,b):
    p.prism(label(),'y',a,y-w/2,y+w/2,m,b)
def cyl(x,y,z,r,h,m,k=2,n=16,b=.03):
    p.lathe(label(),(x,y,z),(0,0,1),[(-h/2,r),(h/2,r)],m,n,b=b)
def block(x1,x2,y1,y2,z1,z2,m,b=.052,r=.08):
 box((x1+x2)/2,(y1+y2)/2,(z1+z2)/2,x2-x1,y2-y1,z2-z1,m,b,r)
def profile(pts,z0,z1,m,b=.045):
 loft([[(x,y,z) for x,y in pts] for z in [z0,z1]],m,b)
def paired(rows,z0,z1,m,b=.05):
 profile([(x,y) for x,y,r in rows]+[(x,r) for x,y,r in rows[::-1]],z0,z1,m,b)
def rail(rows,y0,y1,m,b=.064):
 side(rows,(y1+y0)/2,y1-y0,m,b)
def sleeve(x1,x2,outline,m,b=.034):
 loft([[(x,y,z) for y,z in outline] for x in [x1,x2]],m,b)
def ring(x1,x2,y,z,w,h,r,m,b=.02):
 sleeve(x1,x2,rect(y-w/2,y+w/2,z-h/2,z+h/2,r),m,b)
parent=hull;section='Lower hull'
# Retain the central cut-out, sloped chine and broad wheel shoulders.
paired([(11.03,10.039,19.961),(12.414,7.092,22.908),(32.33,7.03,22.97),(34.116,7.179,22.821)],2.783,9.944,M)
block(11,12,8.85,21.17,7.12,10,23)
paired([(12.102,9.301,20.699),(15.81,7.333,22.667),(33.087,7.303,22.697),(35.516,8.441,21.559)],2.071,5.792,D)
# A single sloping glacis, with a short steep lower plate instead of voxel steps.
p.loft(label(),[[(x,15+sign*w,z) for x,z in [(30.177,2.102),(34.255,2.136),(36.001,2.663),(40.817,5.661),(40.997,6.192),(32.35,10.201),(30.177,10.236)]] for w,sign in [(7.603,-1),(7.603,1)]],90,.083)
section='Turret race'
p.lathe(label(),(25,15,9.145),p.Z,[(0,8.331),(.729,8.094),(1.231,7.754),(1.397,7.226)],90,48,b=.064)
p.lathe(label(),(25,15,10.376),p.Z,[(0.,6.887),(.304,6.828),(.646,6.693)],94,48,b=.032)
for s in [-1,1]:
 cy=15+s*10.5
 y=lambda o:15+s*o
 def wings(rows,z0,z1,m,b=.045):
  paired([(x,y(a),y(d)) for x,a,d in rows],z0,z1,m,b)
 section='Tracks '+str(s)
 from trackpath import liner
 liner(label(),cy)
 section='Deck '+str(s)
 from config import revised,fuel
 if revised:
  from aft import sponson
  sponson(label(),s)
 else:
  wings([(0,8.6,11.93),(1.08,8,12.9),(2,7.58,13.07),(2.07,7.58,15),(5,7.05,15),(10.9,4.94,15),(12,4.72,15),(19.94,7.07,15)],5,9.3,M)
  wings([(0,7.16,14.995),(3.17,7.16,14.995),(12,4.75,14.995),(20,7,14.995)],7.03,9.04,J)
  wings([(.96,7.09,13.85),(2,7.02,15),(7,6.51,15),(12,5.5,15),(13,7.09,15),(20,7.12,15)],8.93,10,S)
 wings([(19.93,7.03,15),(23.83,7.04,15),(27,7.04,14),(27.52,7.03,14)],5.93,9.07,B)
 wings([(19.93,7.01,14),(27.52,7.05,14)],8.89,10.01,B)
 wings([(19.92,7,14.71),(23,7,13.13),(27.6,7,13.05)],5.1,6.12,V)
 # Sloped wing deck, forward apron and inner wheel arch.
 p.prism(label(),'y',[(27.46,5.214),(36.912,5.371),(39.571,6.806),(39.728,7.228),(38.168,8.954),(33.191,10.021),(27.46,10.021)],y(7.231),y(13.993),90,.086)
 section='Cooling group '+str(s)
 if fuel:
  from aft import shells
  shells(s)
 for x in ([] if fuel else [4.5,9.49]):
  p.plate(label(),(x,cy,10.177),(3.105,5.884,.429),92,.396,.063,taper=(.142,.321))
  p.plate(label(),(x,cy,10.737),(2.755,4.624,.821),55,.622,.05,taper=(.144,.201))
 for x in (13.5,17.5):
  p.plate(label(),(x,y(10.04),10.302),(1.12,4.931,.74),94,.145,.047,taper=(.255,.181))
# Single folded torso for the turret, inclined both in plan and elevation.
parent=tur;section='Turret base'
rows=[(0,3.334,1.373),(3.219,4.256,.85),(5.422,5.274,.322),(9.737,5.416,.08),(14.331,5.555,.02),(17.373,6.922,.02),(19.094,6.961,.112),(22.746,4.561,.35)]
p.loft(label(),[[(x,7.511+v,z) for v,z in [(-q+.605,h),(q-.605,h),(q,h+.434),(q,1.921),(-q,1.921),(-q,h+.434)]] for x,q,h in rows],92,.062)
section='Cheeks'
p.loft(label(),[[(x,7.506+v,z)for v,z in [(-q+.267,l),(q-.267,l),(q,l+.284),(q,2.328),(t+.288,h-.177),(t,h),(-t,h),(-t-.288,h-.177),(-q,2.328),(-q,l+.284)]]for x,q,t,l,h in [(0,4.371,3.055,1.301,3.034),(1.111,4.997,3.733,1.009,3.988),(5.119,5.489,4.991,.938,4.011),(11.844,5.671,5.119,.811,4.011),(15.518,7.104,6.031,.899,4.001),(19.432,7.147,5.829,.865,4.004),(22.814,6.137,4.526,1.193,3.974)]],90,.068)
# The moving circular mantlet rotates with the tube. The two fixed side cheeks remain on the turret.
section='Gun cradle'
for sign in [-1,1]:
 by=8.046+sign*2.552
 p.prism(label(),'y',[(21.833,.614),(25.419,.748),(27.744,1.228),(28.251,2.16),(27.845,3.004),(24.641,3.9),(21.073,3.91)],by-.405,by+.405,91,.095)
section='Hatch foundation'
p.lathe(label(),(7.97,7.52,3.91),p.Z,[(0.,2.872),(.359,2.797),(.762,2.588),(1.091,2.469)],92,40,b=.048)
p.lathe(label(),(15.918,7.764,3.892),p.Z,[(0.,2.43),(.49,2.389),(.908,2.025),(1.237,1.99)],92,32,b=.054)
section='Weapon station'
p.lathe(label(),(15.888,7.731,5.039),p.Z,[(0.,1.816),(.334,1.787),(.447,1.672),(1.524,1.671),(1.917,1.35)],91,32,b=.059)
import bore
