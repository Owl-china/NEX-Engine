from lighting import shots
def setup_shots(v):
    i=int(v[-1]) if v.startswith('FV') else -1
    aim=(.08,0,[15.06,12.0,19.2,11.846,8.22][i])
    span=[65.75,63,77,63,62.44][i]
    shots.update({
        'front':((.826,1,.534),aim,span,68),
        'rear':((-1,-.85,.628),aim,span,76),
        'low':((1,.743,.18),aim,span*.949,85),
        'left':((-.17,1,.17),aim,span*.915,92),
        'top':((.41,-1,1.58),aim,span*1.03,84),
        'wheels':((.212,1,.11),(2,12,6.27),34,100),
        'glass':((1,.463,.526),(14,0,12.27),29,87),
        'tail':((-.839,1,1.05),(-14.,5,14.),23,80),
        'face':((1,.416,.681),(.4,0,26.83),31,87),
        'hinge':((-.3,1,.1),(-4.,2.5,31.),26,99),
        'claw':((.365,-1,.297),(8.,-.865,35.34),27.8,91),
        'mg':((.856,1,.459),(9.42,1.6,22.524),28.79,83),
        'iris':((.723,-1,.85),(0,0,23.),27.82,89)})


def fit_view(key,scene,ratio=.75,pad=.071):
    """Fit the actual projected vertices on a perspective plate, including mirrors and mud flaps."""
    import numpy as np
    import bpy
    if key not in ('front','rear','left','low','top','arc','high','dusk','road'):return
    bpy.context.view_layer.update()
    eye,t,span,f=shots[key]
    e=np.array(eye);e=e/np.linalg.norm(e)
    r=np.cross([0,0,1],e);r/=np.linalg.norm(r)
    u=np.cross(e,r)
    rot=np.array([r,u,e])
    arr=[]
    for o in scene.objects:
        if o.type!='MESH' or o.hide_render or not o.get('Assembly'):continue
        v=np.empty((len(o.data.vertices),3),np.float32)
        o.data.vertices.foreach_get('co',v.ravel());m=np.array(o.matrix_world)
        arr.append(v@(rot@m[:3,:3]).T+rot@m[:3,3])
    pts=np.concatenate(arr)
    center=rot@np.array(t)
    for i in range(11):
        dist=f*span/36.
        q=pts-center
        projected=q[:,:2]/(1.-q[:,2:]/dist)
        lo,hi=projected.min(0),projected.max(0)
        center[:2]+=(lo+hi)*.5
        span=max((hi-lo)/[1.,ratio])/(1.-2*pad)
    shots[key]=(eye,tuple(rot.T@center),float(span),f)
    print('camera',key,shots[key],flush=True)
