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
