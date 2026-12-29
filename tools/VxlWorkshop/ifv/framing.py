from config import *
SCANS=[*roles,*('FV'+str(k) for k in range(4))]
def select(role):
    return [roles.index(role)] if role in roles else [0,int(role[2:])+1]
def layout(role,direction):
    R,U,F=[((-1,0,0),(0,0,1),(0,1,0)),((0,1,0),(0,0,1),(1,0,0)),((-1,0,0),(0,-1,0),(0,0,1))][direction]
    A=np.array([R,U,F],'f').T
    cells=[]
    for k in select(role):
        lo,s=frames[roles[k]]
        cells.extend([lo,lo+s*np.array(info[k]['sections'][0]['dimensions'] if 'dimensions' in info[k]['sections'][0] else info[k]['sections'][0]['grid'])])
    v=np.asarray(cells);p=(v.min(0)+v.max(0))*.5
    diag=np.abs((v.max(0)-v.min(0))@A)
    span=max(diag[0],diag[1]*1.39)*1.12
    if role in ('Missile','Recovery'):
        span=max(span,35.6 if role=='Missile' else 44.4)
    return A,p,span
