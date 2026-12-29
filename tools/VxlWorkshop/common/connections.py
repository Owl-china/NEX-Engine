import bpy,bmesh,numpy as np,sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).parent))
from config import *
from build_sections import make
from parts import *

from mathutils.bvhtree import BVHTree
from mathutils import Vector
from collections import defaultdict,Counter
def group_measure(role):
    gg={n:z for n,z in groups.items() if index[n][0]==role}
    ts=[];part=[];boxes=[];g=defaultdict(list)
    parents={}
    def find(i):
        if i not in parents:parents[i]=i
        if parents[i]!=i:parents[i]=find(parents[i])
        return parents[i]
    def union(a,b):
        a=find(a);b=find(b)
        if a!=b:parents[max(a,b)]=min(a,b)
    for n,z in gg.items():
        for k,(v,f,m,b) in enumerate(z):
            low=v.min(0);high=v.max(0)
            part.append((n,k,v.mean(0),v,m))
            ts.append(BVHTree.FromPolygons(v,f,epsilon=.004))
            boxes.append([low,high])
            for a in range(math.floor((low[0]-.01)/6),math.floor((high[0]+.01)/6)+1):
                for y in range(math.floor((low[1]-.01)/6),math.floor((high[1]+.01)/6)+1):
                    for z in range(math.floor((low[2]-.01)/6),math.floor((high[2]+.01)/6)+1):
                        g[a,y,z].append(len(boxes)-1)
    bx=np.array(boxes)
    vid=set()
    for key,val in g.items():
        for a in range(len(val)):
            aa=val[a]
            for bb in val[a+1:]:
                if (aa,bb)in vid:continue
                vid.add((aa,bb))
                if find(aa)==find(bb) or np.any(bx[aa,1]+.009<bx[bb,0]) or np.any(bx[bb,1]+.009<bx[aa,0]):continue
                if ts[aa].overlap(ts[bb]):union(aa,bb)
    comps=defaultdict(list)
    for i in range(len(ts)):comps[find(i)].append(i)
    sizes=sorted(comps.values(),key=len,reverse=True)
    print(role,len(ts),len(sizes),[len(c)for c in sizes[:10]],flush=True)
    a=sizes[0];good=set(a);bad={}
    logs=[]
    for cc in sizes[1:]:
        cand=np.where(((bx[:,1]+1.83>=bx[cc,0].min(0))&(bx[:,0]-1.83<=bx[cc,1].max(0))).all(1))[0]
        candidates=set(cand)&good
        l=1e5;ii=jj=0;p0=p1=np.zeros(3)
        for i in cc:
            # Discard hardware buried inside other pieces by wedge planes, inspect remaining gaps.
            for j in candidates:
                sep=np.maximum(bx[j,0]-bx[i,1],bx[i,0]-bx[j,1])
                if np.any(sep>l+.01):continue
                for t in part[i][3][::max(1,len(part[i][3])//72)]:
                    q=ts[j].find_nearest(t)
                    if q[0] is not None and q[-1]<l:l=q[-1];p0=t;p1=q[0];jj=j;ii=i
        keep=[part[i]for i in cc]
        if not keep:continue
        n,k,c,v,m=keep[0]
        log=(len(cc),n,k,str(np.round(c,2)),m,round(l,3),'from',str(np.round(p0,2)),'to',part[jj][0],str(np.round(p1,2)))
        logs.append(log)
    (build/f'{role}_float.txt').write_text('\n'.join(' '.join(map(str,row))for row in logs),'utf8')
    print(Counter(t[1] for t in logs),flush=True)
    return len(logs)
def verify(strict=False):
    list(make())
    for role in roles:
        loose=group_measure(role)
        if strict and loose:raise ValueError(f"Inspect unattached pieces in {role}_float.txt")
