const $ = id => document.getElementById(id)
const radians = n => n * Math.PI/180
const clamp = (n,a,b) => Math.max(a,Math.min(b,n))
const add = (a,b) => a.map((x,i)=>x+b[i])
const sub = (a,b) => a.map((x,i)=>x-b[i])
const scale = (a,s) => a.map(x=>x*s)
const dot = (a,b) => a.reduce((n,x,i)=>n+x*b[i],0)
const cross = (a,b) => [a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]]
const unit = a => scale(a,1/Math.hypot(...a))
const ident = () => [1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1]
function mul(a,b) {
  const c = []
  for(let col=0;col<16;col+=4) for(let row=0;row<4;row++)
    c.push(a[row]*b[col]+a[row+4]*b[col+1]+a[row+8]*b[col+2]+a[row+12]*b[col+3])
  return c
}
function point(m,p) {
  return [0,1,2].map(i=>m[i]*p[0]+m[i+4]*p[1]+m[i+8]*p[2]+m[i+12])
}
function translation(t) {
  const m=ident()
  m.splice(12,3,...t)
  return m
}
function rotation(axis,a) {
  const c=Math.cos(radians(a)),s=Math.sin(radians(a))
  return axis==='y'?[c,0,-s,0, 0,1,0,0, s,0,c,0, 0,0,0,1]:[c,s,0,0, -s,c,0,0, 0,0,1,0, 0,0,0,1]
}
function basis(az,el) {
  const a=radians(az),e=radians(el)
  const dir=[Math.cos(e)*Math.cos(a),Math.sin(e),-Math.cos(e)*Math.sin(a)]
  const right=[-Math.sin(a),0,-Math.cos(a)]
  return {dir,right,up:cross(dir,right)}
}
function look(eye,{right:r,up:u,dir:v}) {
  return [r[0],u[0],v[0],0, r[1],u[1],v[1],0, r[2],u[2],v[2],0,-dot(r,eye),-dot(u,eye),-dot(v,eye),1]
}
function projection(ortho,aspect,height,dist,near=.2,far=1600) {
  const y=(ortho?2:2*dist)/height, x=y/aspect, t=far-near
  if(ortho) return [x,0,0,0, 0,y,0,0, 0,0,-2/t,0, 0,0,-(near+far)/t,1]
  return [x,0,0,0, 0,y,0,0, 0,0,-(far+near)/t,-1, 0,0,-2*far*near/t,0]
}
function boundsPoints(mesh) {
  const b=mesh.bounds
  return Array.from({length:8},(_,k)=>[b[k&1][0],b[(k>>1)&1][1],b[k>>2][2]])
}
function poseMatrices(joints,tag,state) {
  const result={}
  const {yaw=0,elev=0,steer=0,jaw=0}=state
  const rig={}
  if(joints.Hopper){
    const a=state.lift||0,t=radians(a)
    const [dx,dz]=sub(joints.Hopper.t,joints.Cylinder.t)
    const [x,z]=joints.Piston.t
    const heading=Math.atan2(dz+x*Math.sin(t)+z*Math.cos(t),dx+x*Math.cos(t)-z*Math.sin(t))
    const deflection=(heading-Math.atan2(dz+z,dx+x))*180/Math.PI
    Object.assign(rig,{Hopper:a,Cylinder:deflection,Piston:deflection-a,Rotor:state.roll||0})
  }
  for(const [key,j] of Object.entries(joints)) {
    let local=translation(j.t)
    const yawing=key===tag||key==='Turret'
    if(yawing) local=mul(local,rotation('y',yaw))
    if(key.startsWith('Steer.')) local=mul(local,rotation('y',steer))
    if(['Pods.Pitch','Gimbal.Pitch','Barrel'].includes(key)) local=mul(local,rotation('z',elev))
    if(key.startsWith('Jaw.')) local=mul(local,rotation('z',key==='Jaw.Top'?-jaw:jaw))
    if(rig[key])local=mul(local,rotation('z',rig[key]))
    result[key]=j.parent?mul(result[j.parent],local):local
  }
  return result
}
