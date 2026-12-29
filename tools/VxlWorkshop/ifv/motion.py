from clearance import *
tag=sys.argv[-1]
load(tag)
h=all_for('Hull')
inc=1 if tag=='geometry' else 5


# Report mating faces as bearing contacts, never silently discard a hit in an unrelated part.
results={'yaw_step_degrees':inc,'contact':{},'external':{},'internal':{}}
for role in MODES:
    objects=all_for(role)
    axis,angles={'Missile':('Pods.Pitch',[0,-8,5,10]),'Cannon':('Gimbal.Pitch',[0,3,7])}.get(role,(None,[0]))
    for el in angles:
        group=[lift(q,el,axis) if el and q['joint']==axis else q for q in objects]
        report=sweep(h,group,inc)
        name=role+'_'+str(el)
        results['external'][name]={}
        for k,v in report.items():
            dst='contact' if k in ('Slewing collar / Rotary plug','Monocoque / Rotary plug') else 'external'
            results[dst].setdefault(name,{})[k]=v
        print(name,[(k,len(a),a[:2]) for k,a in results['external'][name].items()],flush=True)
    if axis:
        for angle in range(min(angles),max(angles)+1):
            for g in objects:
                if g['joint']!=axis:continue
                ob=lift(g,angle,axis)
                for q in objects:
                    if q['joint']==axis:continue
                    if test(ob,q):
                        if angle in (5,10) and q['name']=='Yoke':print('Yoke gap',angle,g['name'],positions(ob,q),flush=True)
                        results['internal'].setdefault(role+' | '+q['name']+' / '+g['name'],[]).append(angle)
print('hinges',[(k,min(a),max(a))for k,a in results['internal'].items()],flush=True)
wheels=[q for q in h if q['joint'].startswith('Roll.')]
body=[q for q in h if q['joint']=='Hull' and not q['name'].startswith('Drive axle')]
wheel_hits=defaultdict(list)
for a in range(-9,10):
    for wheel in wheels:
        j=wheel['joint']
        if a and not j.endswith('1'):continue
        c=joints[parents[j]]
        g=geom(wheel['name'],(wheel['v']-c)@np.array(Matrix.Rotation(math.radians(a),3,'Z')).T+c,wheel['t'])
        for b in body:
            if test(b,g):
                print('Wheel gap',a,b['name'],positions(b,g),flush=True)
                wheel_hits[b['name']+' / '+g['name']].append(a)
print('wheel',dict(wheel_hits),flush=True)
results['wheel']=dict(wheel_hits)
# Exercise the two fingers in opposite directions and inspect non-adjacent arm parts separately.
from mathutils import Matrix
arm=all_for('Recovery')
poses=[(0,0,0,0),(4,-8,0,8),(-5,4,4,8),(-7,9,-2,-3),(0,0,0,9)]
samples=[]
near={frozenset((c,p)) for c,p in parents.items() if p}
for dh,de,dw,dj in poses:
    mat={'Recovery':np.eye(4)}
    for node in ['Arm.Lower','Arm.Upper','Arm.Wrist','Jaw.Top','Jaw.Bottom']:
        a={'Arm.Lower':dh,'Arm.Upper':de,'Arm.Wrist':dw,'Jaw.Top':dj,'Jaw.Bottom':-dj}[node]
        u=Matrix.Translation(Vector(joints[node]))
        mat[node]=mat[parents[node]]@np.asarray(u@Matrix.Rotation(math.radians(a),4,'Y')@u.inverted())
    part=[]
    for g in arm:
        node=g['joint'];p=mat[node]
        o=geom(g['name'],g['v']@p[:3,:3].T+p[:3,3],g['t'])
        o['joint']=node;part.append(o)
    hits=[];joint_pairs=[]
    for i,a in enumerate(part):
        for b in part[:i]:
            if a['joint']==b['joint']:continue
            if test(a,b):
                pair=a['name']+' / '+b['name']
                if frozenset((a['joint'],b['joint'])) in near:(joint_pairs).append(pair)
                else:hits.append(pair)
    if not samples:print('Adjacent',joint_pairs,flush=True)
    external=sweep(h,[v for v in part if v['joint']!='Recovery'],inc)
    rec={'pose':(dh,de,dw,dj),'contacts_at_joint':joint_pairs,'non_adjacent':hits,'hull':dict(external)}
    samples.append(rec)
    print('Boom',rec['pose'],'hull',list(external.keys()),'other',hits,'adjacent',len(joint_pairs),flush=True)
results['arm']=samples
(build/(tag+'_motion.json')).write_text(json.dumps(results,indent=1),'utf8')


if tag=='geometry':
    assert not any(results['external'].values()),'External contact detected'
    assert not wheel_hits,'Wheel clearance check failed'
    assert not any(r['hull'] or r['non_adjacent'] for r in samples),'Recovery arm hits hull or non-adjacent component'
    assert all(('Trunnion /' in k or 'Gimbal bearing /' in k) for k in results['internal']),'Unexpected elevation interference'
