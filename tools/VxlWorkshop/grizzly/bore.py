"""GTNKBARL. Reconstruct a common circular axis in world space, not a square voxel shell."""
from parts import *
from config import frames
lo,st=frames['Barrel']
cy=-lo[1]/st[1]
origin=(0,cy,2.)
def barrel(key,zh,main=False):
    return part('Barrel',key,zh,'Systems','Main' if main else 'Detail')
def revolve(n,profile,m,res=48,closed=False,b=.0):
    lathe(n,origin,X,profile,m,res,closed,b=b)
    v,f,i,r=groups[n][-1]
    # Anisotropic grid compensation. Every ring is circular after the HVA frame transform.
    v[:,1]=cy+(v[:,1]-cy)*(st[2]/st[1])
def band(n,a,b,r,ri,m,edge=.0,res=40):
    bevel=min(.045,(b-a)*.211,(r-ri)*.349)
    revolve(n,[(a,ri),(a,r-bevel),(a+bevel,r),(b-bevel,r),(b,r-bevel),(b,ri)],m,res,True,edge)
def main():
    n=barrel('Tube | Core','主炮圆形身管与开口',True)
    # One continuous tube with a genuine inside surface. The neutral index is 94.
    revolve(n,[(.0,.538),(0,1.301),(2.39,1.269),(3.,1.084),(7.501,.993),(7.858,.922),(12.09,.867),(19.335,.83),(23.5,.786),(25.963,.785),(26.,.752),(26.,.589),(25.965,.536),(25.831,.516),(1.46,.516)],94,64,True)
    revolve(n,[(.451,.751),(1.719,.688)],62,40)
    n=barrel('Tube | Trunnion','俯仰座和弧形炮盾',True)
    p=(0.,cy,2.)
    lathe(n,p,Y,[(-2.751,.964),(-2.251,1.099),(-2.051,1.722),(-1.55,1.911),(1.55,1.911),(2.051,1.722),(2.251,1.096),(2.751,.964)],92,40)
    revolve(n,[(.567,1.821),(2.623,1.882),(3.335,1.703),(4.566,1.486),(5.61,1.367),(5.947,1.328)],91)
    n=barrel('Tube | Thermal','圆形热护套和中段筒体',True)
    for a,b,r,r2 in [(5.55,10.47,1.27,1.187),(10.58,13.218,1.181,1.118),(18.383,21.696,1.058,1.021),(21.788,24.151,1.012,.944)]:
        revolve(n,[(a,r-.129),(a+.071,r-.032),(a+.199,r),(b-.134,r2),(b-.046,r2-.021),(b,r2-.139),(b,r2-.222),(a,r-.26)],94,48,True)
    # Short, tapered coaxial evacuator breaks the silhouette of the heat sleeve.
    revolve(n,[(12.805,.879),(12.864,1.143),(13.297,1.377),(13.621,1.452),(17.349,1.418),(17.668,1.346),(18.594,1.036),(18.665,.891),(18.694,.804),(12.81,.809)],93,48,True)
    band(n,24.913,25.923,.89,.671,55)
main()
