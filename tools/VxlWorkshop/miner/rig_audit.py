from clearance import *
from rig import *
import shutil
testfile=sys.argv[-1]
load(testfile if testfile in ('main','draft') else 'geometry')
groups=all_for('Hull')
parts=defaultdict(list)
for item in groups:parts[item['joint']].append(item)
def swept(group,others,angles,rolling=False):
    hits=defaultdict(list)
    for angle in angles:
        def placed(q):
            if q['joint']=='Hull':return q
            xyz=transform(q['joint'],q['v'],0,angle) if rolling else transform(q['joint'],q['v'],angle)
            return geom(q['name'],xyz,q['t'])
        batch=[placed(q)for key in others for q in parts[key]]
        for p in parts[group]:
            p=placed(p)
            for q in batch:
                if test(p,q):
                    key=p['name']+' / '+q['name']
                    hits[key].append(angle)
                    if len(hits[key])==1 and 'DETAIL' in sys.argv:print('AREA',key,positions(p,q))
    return {k:(min(v),max(v),len(v))for k,v in hits.items()}
result={}
for group,others in [('Hopper',['Hull']),('Cylinder',['Hull','Hopper','Piston']),('Piston',['Hull','Hopper']),('Rotor',['Hull'])]:
    c=swept(group,others,range(0,(31 if testfile in ('draft','main') else 360) if group=='Rotor' else int(ANGLE)+1),group=='Rotor')
    result[group]=c
    print(group,len(c),*list(c.items())[:20],flush=True)
if testfile!='main':
    items={o['name']:o for o in groups}
    contacts={}
    for s in [' R',' L']:
        for k in range(4):
            wheel='Wheel | Core '+str(k+1)+s
            swing='Axle | Swing %02d'%k+s
            frame='Chassis | Transom'+s
            for u,v in ((wheel,swing),(swing,frame),(frame,'Chassis | Spine')):
                contacts[u+' -> '+v]=bool(test(items[u],items[v]))
    result['suspension']=contacts
    print('AXLES',sum(contacts.values()), '/',len(contacts),[k for k in contacts if not contacts[k]])
result['stroke']=[stroke(i)for i in range(int(ANGLE)+1)]
print('LIFT',stroke(0),stroke(ANGLE))
file='initial' if sys.argv[-1]=='main' else 'motion'
(build/(file+'.json')).write_text(json.dumps(result,indent=1),'utf8')
for title in ['master','full']:
    if (title=='full' and file=='initial') or (title=='master' and testfile=='draft'):continue
    outdir=build/title
    base=json.loads((outdir/'stats.json').read_text('utf8'))['Hull']['mesh']
    tris=np.fromfile(outdir/'Mesh_body.bin',dtype='f').reshape(-1,3,3)
    li=0
    for label,count,*_ in base:
        name=bpy.data.objects[label].parent.name
        tris[li:li+count]=transform(name,tris[li:li+count],ANGLE)
        li+=count
    assert li==len(tris)
    tris.tofile(outdir/'Mesh_raised.bin')
    shutil.copyfile(build/'VXL_raised.bin',outdir/'VXL_raised.bin')

if testfile not in ('main','draft'):
    # Only the four through-pin interfaces may intersect. Do not blanket-ignore
    # the arms or the dump body. Check both sides at every supported position.
    for key,left,right in [
        ('Hopper','Skip | Cradle','Carrier | Pivot cover'),
        ('Cylinder','Lift | Cylinder','Carrier | Lower lift seat'),
        ('Piston','Rod | Piston','Skip | Ram pin'),
        ('Rotor','Roll | Auger','Arm | Yoke')]:
        count=360 if key=='Rotor' else int(ANGLE)+1
        expected={left+('' if key in ('Rotor','Hopper') else end)+' / '+right+end:(0,count-1,count) for end in (' R',' L')}
        if result[key]!=expected:raise ValueError('Recheck contact at '+key)
    if not all(contacts.values()):raise ValueError('Unseated wheel or suspension member')
    if max(v[1] for v in result['stroke'])>=12.75:raise ValueError('Stroke out of bounds')
