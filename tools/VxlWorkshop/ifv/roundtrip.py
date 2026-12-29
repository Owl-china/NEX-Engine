import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import bpy,numpy as np,json
from config import *
report={}
expected=json.loads((build/'full/stats.json').read_text('utf8'))
def check(scene,idx,source):
    names=['Hull']+([MODES[idx]] if idx>=0 else [])
    models=[o for o in scene.objects if o.type=='MESH' and o.get('Assembly')]
    controls={k for k in joints if roleof(k) in names}
    assert {o.name for o in scene.objects if o.type=='EMPTY' and o.name in joints}==controls
    for key in controls:
        root=scene.objects[key]
        assert np.allclose(root.matrix_world.translation,joints[key],atol=.0002),(key,root.matrix_world.translation,joints[key])
        if not parents[key]:assert root.parent is None
        else:assert root.parent==scene.objects[parents[key]]
    pts=[];count=0;face=0
    for o in models:
        assert o['Assembly'] in names and o.parent and o.parent.name in controls
        assert len(o.material_slots)>=1 and o.data.uv_layers.active
        assert o.name in {e[0] for key in names for e in expected[key]['mesh']},o.name
        vs=np.empty((len(o.data.vertices),3),'f');o.data.vertices.foreach_get('co',vs.ravel())
        m=np.array(o.matrix_world);pts.append(vs@m[:3,:3].T+m[:3,3])
        count+=1;face+=len(o.data.loop_triangles)
    pos=np.vstack(pts);assert np.isfinite(pos).all()
    lo=np.min([expected[k]['min'] for k in names],0);hi=np.max([expected[k]['max'] for k in names],0)
    assert count==sum(len(expected[k]['mesh']) for k in names)
    assert face==sum(expected[k]['faces'] for k in names)
    assert np.allclose(pos.min(0),lo,atol=.0002) and np.allclose(pos.max(0),hi,atol=.0002)
    meta=dict(meshes=count,triangles=face,dimensions=np.ptp(pos,axis=0).tolist(),controls=len(controls),packed_images=sum(1 for i in bpy.data.images if i.packed_file))
    print('ROUNDTRIP',source,meta,flush=True)
    report[source]=meta

bpy.ops.wm.open_mainfile(filepath=str(pkg/'IFV_01.blend'),load_ui=False)
assert len(bpy.data.scenes)==5
assert sum(1 for im in bpy.data.images if im.packed_file)>=len(ATLASES)*5
assert len({s.objects['Hull'].as_pointer() for s in bpy.data.scenes})==1
assert {s['Mode'] for s in bpy.data.scenes}=={0,1,2,3,-1}
for s in bpy.data.scenes:
    s.view_layers[0].update()
    check(s,s['Mode'],'BLEND '+s.name)
    assert s.camera and not any(o.hide_render for o in s.objects if o.get('Assembly'))
for key in roles:assert bpy.data.objects[key]['Allied_Blue']==0
if 'project' not in sys.argv:
    for i,tag in enumerate(tags):
        for suffix in ('','_1K'):
            path=pkg/('IFV_'+tag+suffix+'.glb')
            bpy.ops.wm.read_factory_settings(use_empty=True)
            bpy.ops.import_scene.gltf(filepath=str(path),merge_vertices=False)
            bpy.context.view_layer.update()
            check(bpy.context.scene,i,path.name)
(build/('reimport.json' if 'project' not in sys.argv else 'reopen.json')).write_text(json.dumps(report,indent=2,ensure_ascii=False),'utf8')
