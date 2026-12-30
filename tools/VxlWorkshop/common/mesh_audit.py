import bpy,bmesh,numpy as np,json,sys
from collections import Counter
from pathlib import Path
W=Path(__file__).resolve().parent
sys.path.insert(0,str(W))
from config import build,pkg as O,ATLASES
def check(packed_file):
    geo='geo' in sys.argv
    bpy.ops.wm.open_mainfile(filepath=str((build/'geometry.blend') if geo else (O/packed_file)))
    meshes=[o for o in bpy.data.objects if o.type=='MESH' and o.get('Assembly')]
    t=Counter()
    for o in meshes:
        m=o.data
        bm=bmesh.new();bm.from_mesh(m)
        c=Counter()
        c['vertices']=len(bm.verts);c['poly']=len(bm.faces)
        c['nonmanifold_edges']=sum(not e.is_manifold for e in bm.edges)
        c['nonmanifold_verts']=sum(not v.is_manifold for v in bm.verts)
        c['zero_f']=sum(f.calc_area()<1e-12 for f in bm.faces)
        c['flipped']=sum(not e.is_contiguous for e in bm.edges)
        c['tris']=len(m.loop_triangles)
        c['quad']=sum(len(f.verts)==4 for f in bm.faces)
        c['ngons']=sum(len(f.verts)>4 for f in bm.faces)
        c['tri']=sum(len(f.verts)==3 for f in bm.faces)
        if c['nonmanifold_edges']+c['nonmanifold_verts']+c['zero_f']+c['flipped']>0:print(o.name,c)
        bm.free()
        t+=c
    print(len(meshes),t)
    if not geo:
        t['meshes']=len(meshes)
        assert sum(t[i] for i in ['zero_f','flipped','nonmanifold_edges','nonmanifold_verts'])==0
        for im in bpy.data.images:
            if im.name.startswith(tuple(a+'_'for a in ATLASES)):
                print(im.name,list(im.size),bool(im.packed_file))
                assert im.packed_file and tuple(im.size)==(4096,4096)
        npacked=len([i for i in bpy.data.images if i.packed_file])
        assert len([im for im in bpy.data.images if im.packed_file and im.name.startswith(tuple(a+'_'for a in ATLASES))])==len(ATLASES)*5
        (build/'model.json').write_text(json.dumps(dict(t)))
        print('Standalone packed blend check passed',flush=True)
