from config import *
def select(role):
    return range(len(roles)) if role=='Vehicle' else [roles.index(role)]
def layout(role,direction):
    # Basis columns point to the viewer's right, up and toward the camera.
    R,U,F=[((-1,0,0),(0,0,1),(0,1,0)),((0,1,0),(0,0,1),(1,0,0)),((-1,0,0),(0,-1,0),(0,0,1))][direction]
    A=np.array([R,U,F],'f').T
    l=[]
    for i in select(role):
        for p in ('V5','VXL'):
            l.append(np.fromfile(build/'full'/(p+'_'+keys[i]+'.bin'),dtype='f').reshape(-1,3))
    v=np.vstack(l);p=(v.min(0)+v.max(0))*.5
    diag=np.abs((v.max(0)-v.min(0))@A)
    # Square viewport uses the same scale for both models within one view.
    span=max(diag[0],diag[1]*1.39)*1.098
    return A,p,span
