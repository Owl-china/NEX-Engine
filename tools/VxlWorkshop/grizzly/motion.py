from clearance import *
tag=sys.argv[-1]
load(tag)
h,t,b=[all_for(i) for i in roles]
inc=1 if tag=='geometry' else 5
results={}
for name,sub,el in [('hull_turret',t,0),('hull_gun',b,0),('hull_raised',b,5)]:
    r=sweep(h,[lift(q,el,"Barrel") if el else q for q in sub],inc);results[name]=r
    print(name,[(k,len(a),a[:2]) for k,a in r.items()],flush=True)
r=defaultdict(list)
for a in range(-4,17):
    for obj in b:
        p=lift(obj,a,"Barrel")
        for q in t:
            if test(q,p):r[q['name']+' / '+p['name']].append(a)
print('tilt',[(k,min(a),max(a))for k,a in r.items()],flush=True)
results['tilt']=r
results['yaw_step']=inc
(build/'motion.json').write_text(json.dumps(results,indent=1),'utf8')
if tag=='geometry':
    from config import mounted
    if mounted:
        if any(results[k] for k in ('hull_gun','hull_raised','hull_turret')):
            raise ValueError('Check rear module, deck and turret clearance.')
        for joint in ('Turret base','Cheeks','Gun cradle'):
            if results['tilt'].get(joint+' / Tube | Trunnion')!=list(range(-4,17)):
                raise ValueError('Trunnion contact lost at '+joint)
        if len(results['tilt'])!=3:
            raise ValueError('Unexpected contact between barrel and turret.')
