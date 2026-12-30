import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import bpy,numpy as np,json
from config import *
report={}
for fname in ('Grizzly_V6.blend','Grizzly_V6.glb','Grizzly_V6_1K.glb'):
    f=pkg/fname
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if f.suffix=='.blend':
        bpy.ops.wm.open_mainfile(filepath=str(f),load_ui=False)
        assert sum(1 for im in bpy.data.images if im.packed_file)>=25
    else:
        bpy.ops.import_scene.gltf(filepath=str(f),merge_vertices=False)
    data=bpy.data.objects
    for index,key in enumerate(roles):
        root=data[key]
        assert (not root.parent if index==0 else root.parent==data[roles[index-1]])
        assert np.allclose(root.matrix_world.translation,joints[key],atol=.0001)
    pts=[];count=0;pc=0;face=0
    for o in bpy.context.scene.objects:
        if o.type!='MESH' or o.parent is None:continue
        assert o.parent.name in roles and len(o.material_slots)>=1 and o.data.uv_layers.active
        vs=np.empty((len(o.data.vertices),3),'f');o.data.vertices.foreach_get('co',vs.ravel())
        m=np.array(o.matrix_world);pts.append(vs@m[:3,:3].T+m[:3,3])
        count+=1;face+=len(o.data.loop_triangles)
    pos=np.vstack(pts)
    assert np.isfinite(pos).all()
    dims=np.ptp(pos,axis=0)
    expected=json.loads((build/'full/stats.json').read_text('utf8'))
    lo=np.min([t['min'] for t in expected.values()],0)
    hi=np.max([t['max'] for t in expected.values()],0)
    assert count==len(json.loads((build/'inventory.json').read_text('utf8')))
    assert face==sum(v['faces'] for v in expected.values())
    assert np.allclose(dims,hi-lo,atol=.0002)
    report[fname]=dict(meshes=count,triangles=face,dimensions=dims.tolist(),packed_images=sum(1 for i in bpy.data.images if i.packed_file))
    print('ROUNDTRIP',fname,report[fname],flush=True)
(build/'reimport.json').write_text(json.dumps(report,indent=2),'utf8')
