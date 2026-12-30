"""Verify both sides of the rear carrier using the actual bevelled surfaces."""
from clearance import *
from config import mounted
if not mounted:raise ValueError('Select a suspension-equipped edition.')
load('geometry')
items={o['name']:o for o in all_for('Hull')}
report={}
for suffix,code in [(' R',' -1'),(' L',' 1')]:
    branch='Mount | '
    car=branch+'Carrier'+suffix
    hub=branch+'Rocker'+suffix
    shock=branch+'Damper'+suffix
    fixed=branch+'Final drive'+suffix
    feet=branch+'Trailing arms'+suffix
    plate='Deck'+code
    near='Aft | Inner plate'+code
    tests=[('Wheel 01'+suffix,hub),(near,hub),(hub,car),(car,plate),(car,shock),
           (shock,hub),(fixed,plate),('Sprocket 00'+suffix,fixed)]
    tests+=[(feet,'Wheel %02d'%q+suffix) for q in range(2,7)]
    for a,b in tests:
        report[a+' -> '+b]=bool(test(items[a],items[b]))
    for key in [car,hub,shock,fixed,feet]:
        report[key+' / clear of pins and pads']=not test(items[key],items['Track | Links'+suffix])
    for pair,ok in report.items():
        if not ok:print('CHECK',pair,flush=True)
(build/'contact.json').write_text(json.dumps(report,indent=2),'utf8')
print(sum(report.values()),'/',len(report),'suspension joints and clearances')
assert all(report.values()),'Recheck running gear mounts.'
