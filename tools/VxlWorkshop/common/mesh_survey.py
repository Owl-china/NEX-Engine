import numpy as np, bpy,sys,json,shutil
from config import *
def collect(mode,name,prefix):
    bpy.context.view_layer.update()
    outdir=build/name;outdir.mkdir(exist_ok=True)
    summary={}
    for role,key in zip(roles,keys):
        verts=[];data=[]
        for o in bpy.context.scene.objects:
            if o.type!='MESH' or o.get('Assembly')!=role:continue
            if mode=='main' and o.get('Accessory'):continue
            me=o.data
            p=np.empty(3*len(me.vertices),'f');me.vertices.foreach_get('co',p)
            p=p.reshape(-1,3)+np.array(o.matrix_world.translation)
            assert np.allclose(np.array(o.matrix_world.to_3x3()),np.eye(3))
            me.calc_loop_triangles()
            t=np.empty(3*len(me.loop_triangles),np.int32)
            me.loop_triangles.foreach_get('vertices',t)
            tris=p[t.reshape(-1,3)]
            verts.append(tris.astype('f'))
            data.append([o.name,len(tris),o.get('Layer'),np.round(p.min(0),4).tolist(),np.round(p.max(0),4).tolist()])
        a=np.vstack(verts)
        assert np.isfinite(a).all()
        a.tofile(outdir/(prefix+'_'+key+'.bin'))
        shutil.copyfile(build/('VXL_'+key+'.bin'),outdir/('VXL_'+key+'.bin'))
        summary[role]={'min':a.reshape(-1,3).min(0).tolist(),'max':a.reshape(-1,3).max(0).tolist(),'faces':len(a),'mesh':data}
    (outdir/'stats.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2),'utf8')
    print(name,'triangles',[(role,d['faces']) for role,d in summary.items()],flush=True)
