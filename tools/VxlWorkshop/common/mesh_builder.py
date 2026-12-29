import bpy,bmesh,numpy as np, time, os, sys, math, pickle
from mathutils import Vector
from collections import defaultdict
from pathlib import Path
W=Path(__file__).resolve().parent;sys.path.insert(0,str(W))
import geo
from config import *
import mesh_survey as survey
def build_model(define,binding,weight,describe,team,fixed=(),prefix='Mesh'):
    mode=sys.argv[-1];fast=mode in ("main","draft")
    T=time.time()
    def stamp(*args): print('%.2fs'%(time.time()-T),*args,flush=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene=bpy.context.scene
    scene.unit_settings.system='NONE'
    def newcol(name):
        co=bpy.data.collections.new(name)
        scene.collection.children.link(co)
        return co
    def root(name,co,parent=None):
        ob=bpy.data.objects.new(name,None);co.objects.link(ob)
        ob.parent=parent;ob.empty_display_type='PLAIN_AXES';ob.empty_display_size=.55
        return ob
    pivot=define(root,newcol)
    base=pivot['Hull']
    place=[]
    atlas=[]
    objects=[]
    N=4096
    MARGIN=4
    maps=[]
    # Projection ties must be resolved by geometry, independent of BMesh allocation order.
    chart_keys=[]
    def coords(v):
        return tuple(v.co)
    def rank_face(face):
        return (face.calc_area(),tuple(sorted(coords(v) for v in face.verts)))
    def build_group(name,models,col,parent,atlas_name):
        bm=bmesh.new()
        by=defaultdict(list)
        for v,f,m,b in models:
            vv=[bm.verts.new(i) for i in v]
            for face in f:
                ff=bm.faces.new([vv[i] for i in face]);ff.material_index=m
            by[round(b,3)].extend(vv)
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        bm.normal_update()
        bevels=[]
        for width,vs in by.items():
            if width<.014:continue
            edges=[e for v in vs for e in v.link_edges if e.verts[0]==v and e.is_manifold and e.calc_face_angle(0)>.72]
            if edges:
                ret=bmesh.ops.bevel(bm,geom=edges,offset=width*.74,offset_type='OFFSET',segments=2 if width>=.064 else 1,profile=.5,affect='EDGES',material=-1,clamp_overlap=True,loop_slide=True)
                bevels.extend(ret['faces'])
        # Collapse zero-length edges only, leaving independent coincident parts editable.
        bmesh.ops.dissolve_degenerate(bm,edges=list(bm.edges),dist=.000025)
        bm.normal_update()
        open_edges=sum(1 for e in bm.edges if not e.is_manifold)
        tiny=sum(1 for f in bm.faces if f.calc_area()<1.e-10)
        if open_edges or tiny:stamp('CHECK',name,open_edges,tiny)
        for e in bm.edges:e.smooth=e.is_manifold and e.calc_face_angle(0)<1.08
        for f in bm.faces:f.smooth=True
        chamfer=set(f for f in bevels if f.is_valid)
        bm.faces.index_update()
        # Partition connected surfaces by their best projection plane with a unique atlas region per chart.
        code={}
        for f in bm.faces:
            f.tag=False
            n=f.normal
            d=max(range(3),key=lambda i:abs(n[i]))
            code[f]=(d,n[d]>0,f.material_index)
        uv=bm.loops.layers.uv.new('UVMap')
        obj_id=len(objects)
        for f in bm.faces:
            if fast:break
            if f.tag:continue
            d,sgn,idx=code[f]
            chart=[f];f.tag=True
            for ff in chart:
                for edge in ff.edges:
                    for hh in edge.link_faces:
                        if not hh.tag and code[hh]==code[f]:
                            hh.tag=True;chart.append(hh)
            a,k=[(1,2),(2,0),(0,1)][d]
            sx=1 if sgn else -1
            vert={v for ff in chart for v in ff.verts}
            raw={v:(sx*v.co[a],v.co[k]) for v in vert}
            x,y=zip(*raw.values())
            x0,y0=min(x),min(y)
            w,h=max(x)-x0,max(y)-y0
            if h>w:
                raw={v:(y-y0,w-(x-x0)) for v,(x,y) in raw.items()}
                w,h=h,w
            else:raw={v:(x-x0,y-y0) for v,(x,y) in raw.items()}
            # Position and local derivatives of the projection plane, for world-space weathering.
            ff=max(chart,key=rank_face)
            normal=np.array(ff.normal)
            p0=min(ff.verts,key=coords)
            gu=np.zeros(3);gv=np.zeros(3)
            gu[a]=sx;gv[k]=1.
            if abs(normal[d])>1e-5:
                gu[d]=-gu.dot(normal)/normal[d];gv[d]=-gv.dot(normal)/normal[d]
            if (max(y)-min(y))>(max(x)-min(x)):gu,gv=gv,-gu
            p0uv=raw[p0]
            origin=np.array(p0.co)-p0uv[0]*gu-p0uv[1]*gv
            # Exterior surfaces receive more pixels than undersides and tucked-away faces.
            mpt=ff.calc_center_median()
            factor=1.
            if d==2 and not sgn:factor=.6
            elif d==1 and mpt.y*normal[1]<-6:factor=.68
            elif d==1 and mpt.y*normal[1]>5 and mpt.z>5:factor=1.32
            elif d==2 and sgn and mpt.z>8:factor=1.23
            if 'Wheel' in name:factor=1.27 if abs(mpt.y)>11.5 and mpt.y*normal[1]>9 else .83
            if 'Liner' in name or 'Tracks ' in name:factor=.56
            if 'Lower hull' in name and d==2:factor=.73
            factor=weight(factor,name,d)
            if 'Insignia' in name or idx in (110,111,112,113,114,115,116,117):factor=1.74
            if idx in team:factor=1.45
            maps.append((origin,gu,gv,normal,factor))
            island=len(atlas)
            line=[];edges=set()
            for ff in chart:
                for l in ff.loops:
                    v=l.vert
                    # Per-chart normalized coordinates patched after packing
                    l[uv].uv=raw[v]
                    e=l.edge
                    if e in edges:edges.remove(e)
                    else:edges.add(e)
            for e in edges:
                v1,v2=e.verts
                if all(j in chamfer for j in e.link_faces):strength=0
                else:strength=min(1.,e.calc_face_angle(.7)*1.35)
                u1,u2=sorted((raw[v1],raw[v2]))
                line.append((u1,u2,strength))
            line.sort()
            chart_keys.append((name,idx,d,sgn,tuple(sorted(coords(v) for v in vert))))
            atlas.append((idx,w,h,line))
            place.append((obj_id,[ff.index for ff in chart]))
        assert fast or sum(len(fs) for oi,fs in place if oi==obj_id)==len(bm.faces)
        me=bpy.data.meshes.new(name)
        bm.to_mesh(me);bm.free()
        me.update()
        ob=bpy.data.objects.new(name,me)
        col.objects.link(ob);ob.parent=parent
        co=np.zeros(len(me.vertices)*3,np.float32)
        me.vertices.foreach_get('co',co)
        me.vertices.foreach_set('co',(co.reshape(-1,3)-joints[parent.name].astype('f')).ravel())
        me.update()
        ob['atlas']=atlas_name
        mod=ob.modifiers.new('Weighted highlights','WEIGHTED_NORMAL')
        mod.keep_sharp=True;mod.weight=55
        objects.append(ob)
    from build_sections import make
    items=[]
    newcols={}
    for label,models,(role,cn,part,layer) in make(mode=='main'):
        k=roles.index(role)
        group=(role,layer,part)
        if group not in newcols:
            co=bpy.data.collections.new(f'{k+1:02}   {role}   /   {layer}   /   {part}')
            scene.collection.children.link(co)
            newcols[group]=co
        build_group(label,models,newcols[group],pivot[binding(label,role)],part)
        ob=objects[-1]
        ob['Accessory']=layer!='Main'
        ob['Assembly']=role
        ob['Layer']=layer
        ob['Name_ZH']=cn
        objs=ob.data
        items.append([role,cn,ob.name,part,layer,len(objs.vertices),len(objs.polygons),len(objs.loop_triangles)])
        stamp(label,len(models),len(objs.polygons))
    import json
    if mode!='draft':survey.collect('main','master',prefix)
    if mode!='main':survey.collect('final','full',prefix)
    if fast:
        bpy.context.preferences.filepaths.file_preview_type='NONE'
        bpy.context.preferences.filepaths.save_version=0
        bpy.ops.wm.save_as_mainfile(filepath=str(build/(mode+'.blend')),compress=True)
        sys.exit(0)
    (build/'inventory.json').write_text(json.dumps(items,ensure_ascii=False),'utf8')
    stamp('Charts',len(atlas),'area',sum(w*h for m,w,h,l in atlas))
    from math import ceil
    def orders(part):
        subset=(i for i,(oid,_) in enumerate(place) if objects[oid]['atlas']==part)
        return sorted(subset,key=lambda i:(-atlas[i][2]*maps[i][4],-atlas[i][1]*maps[i][4],chart_keys[i]))
    import hashlib
    checks={group:hashlib.sha256() for group in ATLASES}
    report={}
    def pack(r):
        cursor=[];starts=[None]*len(atlas)
        y=0
        for i in order:
            _,w,h,_=atlas[i]
            w=ceil(w*r*maps[i][4])+MARGIN*2+1;h=ceil(h*r*maps[i][4])+MARGIN*2+1
            if w>N or h>N:return None
            for j in range(len(cursor)-1,max(-1,len(cursor)-30),-1):
                x,t=cursor[j]
                if x+w<=N:
                    cursor[j]=(x+w,t);break
            else:
                x=0;t=y;y+=h
                if y>N:return None
                cursor.append((w,t))
            starts[i]=(x,t,w,h)
        return starts
    starts=[None]*len(atlas)
    density=np.empty(len(atlas),np.float32)
    for part in ATLASES:
        order=orders(part)
        lo=0;hi=210
        for i in range(17):
            mid=(lo+hi)/2
            if pack(mid):lo=mid
            else:hi=mid
        assert lo>0
        rects=pack(lo)
        stamp('Density',part,lo,'charts',len(order))
        report[part]={'charts':len(order),'texels_per_unit':lo,'size':N,'pad':MARGIN}
        data=[]
        for i in order:
            starts[i]=rects[i]
            density[i]=lo*maps[i][4]
            data.append((starts[i],atlas[i],objects[place[i][0]].name,float(density[i]),maps[i][:4]))
        with open(build/(part+'.pkl'),'wb') as f:pickle.dump((N,MARGIN,data),f,4)
    chart_ids=[np.zeros(len(ob.data.polygons),dtype=np.int32) for ob in objects]
    for i,(oid,faces) in enumerate(place):chart_ids[oid][faces]=i
    pos=np.asarray(starts,np.float32)[:,:2]+(MARGIN+.5)
    for ob,idx in zip(objects,chart_ids):
        me=ob.data
        uvs=me.uv_layers.active
        n=len(me.loops)
        uv=np.zeros(n*2,np.float32)
        uvs.data.foreach_get('uv',uv)
        loops=np.zeros(n,np.int32)
        me.loops.foreach_get('vertex_index',loops)
        lengths=np.empty(len(me.polygons),np.int32)
        me.polygons.foreach_get('loop_total',lengths)
        rep=np.repeat(idx,lengths);uv=uv.reshape(-1,2)*density[rep,None]+pos[rep]
        uv/=N;uv[:,1]=1-uv[:,1]
        uvs.data.foreach_set('uv',uv.ravel())
        # Hash the actual association between each mesh corner and its texture coordinates.
        xyz=np.empty(len(me.vertices)*3,np.float32)
        me.vertices.foreach_get('co',xyz)
        pts=np.column_stack((xyz.reshape(-1,3)[loops],uv)).astype('<f4')
        pts[pts==0]=0
        signatures=pts.view('V20').ravel()
        signatures.sort()
        digest=checks[ob['atlas']]
        digest.update(ob.name.encode('utf8')+b'\0')
        digest.update(signatures.tobytes())
        m=np.zeros(len(me.polygons),np.int32)
        me.polygons.foreach_get('material_index',m)
        mask=m!=np.array([atlas[i][0] for i in idx])
        assert not mask.any() and uv.min()>=0. and uv.max()<=1.
        attr=me.attributes.new(name='Surface_ID',type='INT',domain='FACE')
        attr.data.foreach_set('value',m)
        me.polygons.foreach_set('material_index',np.zeros_like(m))

        tags=me.attributes.new(name='TeamIndex',type='INT',domain='FACE')
        ids=np.where(np.isin(m,team),m,0).astype('i')
        if ob['Assembly'] in fixed:assert not ids.any()
        tags.data.foreach_set('value',ids)
        me.update()
        if me.validate(verbose=False):print('Corrected mesh',ob.name)
    for name,digest in checks.items():
        report[name]['corner_uv_sha256']=digest.hexdigest()
    (build/'uv_layout.json').write_text(json.dumps(report,indent=2),'utf8')
    stamp('Model',len(objects),'meshes,',sum(len(o.data.polygons) for o in objects),'polygons')
    describe(scene,base)
    base['dimensions']='Archived VXL dimensions, +X forward, +Z up.'
    bpy.context.view_layer.update()
    scene['objects']=len(objects)
    bpy.context.preferences.filepaths.save_version=0
    try:bpy.context.preferences.filepaths.file_preview_type='NONE'
    except:pass
    bpy.ops.wm.save_as_mainfile(filepath=str(build/'geometry.blend'),compress=True)
    stamp('OK')
