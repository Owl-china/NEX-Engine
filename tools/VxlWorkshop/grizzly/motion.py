"""Surface-pair clearance check on the exported rest frame. Nominal & all-azimuth poses."""
from pathlib import Path
import bpy,numpy as np,math,sys,json
from mathutils.bvhtree import BVHTree
from mathutils import Vector,Matrix
from collections import defaultdict
sys.path.insert(0,str(Path(__file__).parent))
from config import *
tag=sys.argv[-1]
bpy.ops.wm.open_mainfile(filepath=str(build/(tag+'.blend')))
bpy.context.view_layer.update()
def geom(name,v,t,sparsity=.0):
    return {'name':name,'v':v,'t':t,'lo':v.min(0),'hi':v.max(0)}
def all_for(role):
    out=[]
    for o in bpy.context.scene.objects:
        if o.type!='MESH' or o.get('Assembly')!=role:continue
        me=o.data;me.calc_loop_triangles()
        v=np.empty((len(me.vertices),3),'f')
        me.vertices.foreach_get('co',v.ravel())
        m=np.array(o.matrix_world);v=v@m[:3,:3].T+m[:3,3]
        t=np.empty((len(me.loop_triangles),3),np.int32);me.loop_triangles.foreach_get('vertices',t.ravel())
        out.append(geom(o.name.split(' | ',1)[-1],v,t))
    return out
def bvh(g):
    if 'bvh' not in g:g['bvh']=BVHTree.FromPolygons(g['v'],g['t'],all_triangles=True)
    return g['bvh']
def xy(a,ang):
    return geom(a['name'],a['v']@np.array(Matrix.Rotation(math.radians(ang),3,'Z')).T,a['t'])
def lift(a,angle):
    o=joints['Barrel']
    return geom(a['name'],(a['v']-o)@np.array(Matrix.Rotation(math.radians(-angle),3,'Y')).T+o,a['t'])
def test(a,b):
    if np.any(a['hi']<b['lo']) or np.any(b['hi']<a['lo']):return False
    return bool(bvh(a).overlap(bvh(b)))
h,t,b=[all_for(i) for i in roles]
def sweep(d,el=0,inc=5):
    # Radial interval cull and crop to common z range.
    d=[lift(q,el) if el!=0 else q for q in d]
    lo=min(q['lo'][2] for q in d);hi=max(q['hi'][2] for q in h)
    def trim(q,body):
        a=q['v'][q['t']][:,:,2]
        f=q['t'][(a.max(1)>=lo) if body else (a.min(1)<=hi)]
        if not len(f):return None
        v=q['v'][f].reshape(-1,3)
        o=geom(q['name'],v,np.arange(len(v)).reshape(-1,3))
        o['r1']=np.linalg.norm(np.maximum(np.maximum(o['lo'][:2],-o['hi'][:2]),0))
        o['r2']=np.linalg.norm(v[:,:2],axis=1).max()
        return o
    hh=list(filter(None,[trim(q,True) for q in h]));dd=list(filter(None,[trim(q,False) for q in d]))
    results=defaultdict(list)
    for o in dd:
        p=[a for a in hh if a['r1']<=o['r2'] and a['r2']>=o['r1'] and a['hi'][2]>o['lo'][2]]
        if not p:continue
        for ang in range(0,360,inc):
            v=xy(o,ang)
            for a in p:
                if test(a,v):results[a['name']+' / '+o['name']].append(ang)
    return results
inc=1 if tag=='geometry' else 5
results={}
for name,sub,el in [('hull_turret',t,0),('hull_gun',b,0),('hull_raised',b,5)]:
    r=sweep(sub,el,inc);results[name]=r
    print(name,[(k,len(a),a[:2]) for k,a in r.items()],flush=True)
r=defaultdict(list)
for a in range(-4,17):
    for obj in b:
        p=lift(obj,a)
        for q in t:
            if test(q,p):r[q['name']+' / '+p['name']].append(a)
print('tilt',[(k,min(a),max(a))for k,a in r.items()],flush=True)
results['tilt']=r
results['yaw_step']=inc
(build/'motion.json').write_text(json.dumps(results,indent=1),'utf8')
