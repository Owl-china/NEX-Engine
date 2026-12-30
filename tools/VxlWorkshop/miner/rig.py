"""Single hinge and coaxial two-piece telescopic pair. No per-frame keys needed."""
from config import *
def spin(p,angle,pivot):
    t=math.radians(angle);s=math.sin(t);c=math.cos(t)
    return (np.asarray(p)-pivot)@np.array([[c,0,s],[0,1,0],[-s,0,c]])+pivot
def stroke(angle):
    p=spin(joints['Piston'],angle,joints['Hopper'])
    x,y,z=p-joints['Cylinder'];u,v,w=joints['Piston']-joints['Cylinder']
    return math.degrees(math.atan2(z,x)-math.atan2(w,u)),math.hypot(x,z)
def transform(name,points,angle,roll=0):
    if name=='Hull':return points
    if name=='Rotor':return spin(points,roll,joints[name])
    if name=='Hopper':return spin(points,angle,joints[name])
    a,_=stroke(angle)
    result=spin(points,a,joints[name])
    if name=='Piston':result+=spin(joints[name],angle,joints['Hopper'])-joints[name]
    return result
