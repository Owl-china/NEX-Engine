from config import *
def layout(role,direction):
    R,U,F=[((-1,0,0),(0,0,1),(0,1,0)),((0,1,0),(0,0,1),(1,0,0)),((-1,0,0),(0,-1,0),(0,0,1))][direction]
    A=np.array([R,U,F],'f').T
    # Both poses use a common, pre-aligned origin, viewport and scale.
    model=np.array([[-33.,-16.,-1.],[31.,16.,35.]])
    centre=model.mean(axis=0);size=abs((model[1]-model[0])@A)
    return A,centre,max(size[0],size[1]*1.39)*1.045
def select(role):return [0 if role=='CMIN' else 1]
