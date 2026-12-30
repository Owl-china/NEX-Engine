"""Reopen each exported assembly and compare measured positions to the assembled mesh."""
from config import *
from rig import transform
import bpy
report={}
expected=json.loads((build/'full/stats.json').read_text('utf8'))['Hull']
def bounds(key):
    t=np.fromfile(build/'full'/('Mesh_'+key+'.bin'),dtype='f').reshape(-1,3,3)
    groups={};off=0
    for name,count,*_ in expected['mesh']:
        q=t[off:off+count].reshape(-1,3);off+=count
        groups[name]=np.array([q.min(0),q.max(0)])
    assert off==len(t)
    return groups
ref={k:bounds(k) for k in ['body','raised']}
def check(key):
    hit={};faces=0;count=0;raw=[]
    for o in bpy.context.scene.objects:
        if o.type!='MESH' or o.parent is None:continue
        assert o.parent.name in joints and len(o.material_slots)>=1 and o.data.uv_layers.active
        me=o.data;v=np.empty((len(me.vertices),3),'f')
        me.vertices.foreach_get('co',v.ravel())
        m=np.array(o.matrix_world);v=v@m[:3,:3].T+m[:3,3]
        assert np.isfinite(v).all()
        raw.append(v)
        hit[o.name]=np.array([v.min(0),v.max(0)])
        count+=1;faces+=len(me.loop_triangles)
    assert hit.keys()==ref[key].keys(),(hit.keys()-ref[key].keys(),ref[key].keys()-hit.keys())
    maxerr=max(float(np.max(abs(hit[k]-v)))for k,v in ref[key].items())
    assert maxerr<.00022 and faces==expected['faces'],(key,maxerr,faces)
    return dict(meshes=count,triangles=faces,dimensions=np.ptp(np.vstack(raw),axis=0).tolist(),
                max_part_bounds_error=maxerr,packed_images=sum(1 for im in bpy.data.images if im.packed_file))
for fname in [base_name+'.blend']+[base_name+n+s+'.glb'for n in ('','_CMON')for s in ('','_1K')]:
    path=pkg/fname
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if path.suffix=='.blend':
        bpy.ops.wm.open_mainfile(filepath=str(path),load_ui=False)
        h=bpy.data.objects['Hull']
        # Studio lighting may contribute an additional packed EXR.
        maps={f'{atlas}_{slot}.png' for atlas in ATLASES
              for slot in ('BaseColor','Emission','NormalGL','ORM','TeamMask')}
        packed={im.name for im in bpy.data.images if im.packed_file and tuple(im.size)==(4096,4096)}
        assert maps<=packed,sorted(maps-packed)
        assert not [im.name for im in bpy.data.images if im.source=='FILE' and not im.packed_file]
        for frac in (0.,.25,.5,.75,1.,0.):
            h['Unload']=frac;h.update_tag();bpy.context.view_layer.update()
            for name in ('Cylinder','Piston','Hopper','Rotor'):
                ob=bpy.data.objects[name];d=ob.animation_data.drivers[0].driver
                assert d.is_valid and d.is_simple_expression
                mat=np.array(ob.matrix_world)
                anchor=joints[name]
                points=np.vstack([anchor,anchor+np.eye(3)])
                live=(points-anchor)@mat[:3,:3].T+mat[:3,3]
                assert np.allclose(live,transform(name,points,frac*ANGLE),atol=.00002), (name,frac,live)
            if frac==1:report[fname+' / tipped']=check('raised')
        h['Cutter_deg']=113.;h.update_tag();bpy.context.view_layer.update()
        assert abs(bpy.data.objects['Rotor'].rotation_euler.y+math.radians(113))<.00002
        h['Cutter_deg']=0.;h['Allied_Blue']=1.;h.update_tag();bpy.context.view_layer.update()
        group=bpy.data.node_groups['Hull   /   所属色']
        assert group.nodes['Livery'].outputs[0].default_value==1.
        h['Allied_Blue']=0.;h.update_tag()
        if chrono:
            from field import POWER
            tree=bpy.data.materials['Cab   |   Field finish'].node_tree
            ctrl=next(n for n in tree.nodes if n.label.startswith('Chrono_Glow'))
            level=[]
            for q in [0.,.5,1.5,1.]:
                h['Chrono_Glow']=q;h.update_tag();bpy.context.view_layer.update()
                assert abs(ctrl.inputs[4].default_value-POWER*q)<.0001
                assert ctrl.inputs[3].default_value==POWER
                level.append(ctrl.inputs[4].default_value)
            assert bpy.context.scene.compositing_node_group is not None
            report['Chrono_Glow']=level
    else:
        bpy.ops.import_scene.gltf(filepath=str(path),merge_vertices=False)
    bpy.context.view_layer.update()
    report[fname]=check('raised' if '_CMON' in fname else 'body')
    print('ROUNDTRIP',fname,report[fname])
(build/'reimport.json').write_text(json.dumps(report,indent=2),'utf8')
