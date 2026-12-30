"""Check front carrier and aperture attachments directly on the finished meshes."""
from clearance import *
if not chrono:raise ValueError('This check is for the C062 adaptation only.')
load('geometry')
parts=all_for('Hull')
cab=[i for i in parts if i['name'].startswith('Cab | ')]
neighbours={k['name']:[v['name']for v in parts if k is not v and test(k,v)]for k in cab}
for k in cab:
    n=k['name']
    for v in parts:
        if v['name'].startswith('Arm | ') and v['name'] in neighbours[n]:
            print(n,v['name'],positions(k,v))
(build/'head_contacts.json').write_text(json.dumps(neighbours,indent=2),'utf8')
assert all(neighbours.values()),'Detached head assembly'
assert {'Cab | Reactor','Cab | Keel'}<=set(neighbours['Cab | Openwork'])
nodes=[name for name in neighbours if name.startswith('Cab | Field ball ')]
assert len(nodes)==7
for name in nodes:
    assert 'Cab | Field bus' in neighbours[name]
    assert not set(nodes).intersection(neighbours[name]),name
for name in nodes+['Cab | Openwork','Cab | Crown','Cab | Shutter guides']:
    assert not any(v.startswith('Arm | ') for v in neighbours[name]),name
print('Front module secured. Seven terminals and the pierced shell clear both arms.')
