const modelTable=[
  {id:'Miner',unit:'miner',button:'行驶',code:'01',name:'超时空矿车 · 行驶',note:'采集滚筒和料斗分别转动。原件对比固定在 CMIN 的行驶姿态，保留蓝黑前舱和黄褐料斗。'},
  {id:'Unload',unit:'miner',profile:'raised',button:'卸矿',code:'02',name:'超时空矿车 · 卸矿',note:'料斗绕横轴举升，两侧活塞杆随之伸出。原件对比固定在 CMON 的卸矿姿态，按履带接地线配准。'},
  {id:'Missile',unit:'ifv',button:'导弹',code:'00',name:'多功能步兵车 · 导弹',module:'发射架',elevation:[-8,10],note:'两组方舱共用一根俯仰轴。转到正面观察八个圆筒口，切换上装查看耳轴和回转底座。'},
  {id:'Cannon',unit:'ifv',button:'机枪',code:'01',name:'多功能步兵车 · 机枪',module:'机枪塔',elevation:[0,7],note:'圆形枪管、开孔护筒和防尘罩一起俯仰。切换到侧面，检查枪盾与塔壳的留空。'},
  {id:'Recovery',unit:'ifv',button:'维修',code:'02',name:'多功能步兵车 · 维修',module:'维修臂',note:'夹爪绕各自的轴销合拢。切到独立维修臂，再看侧面的原件差异，排除车体轮廓遮挡。'},
  {id:'Special',unit:'ifv',button:'高科技',code:'03',name:'多功能步兵车 · 高科技',module:'圆顶塔',note:'分瓣圆顶和十字支架沿座圈回转。对照俯视图，观察四组设备与固定色镜片。'},
  {id:'Hull',unit:'ifv',button:'裸车',code:'04',name:'多功能步兵车 · 共用底盘',module:'',note:'四套上装共用这一副底盘。单击车体可以查看部件名称。前轮可独立于后轮转向。'},
  {id:'Turret',unit:'grizzly',button:'灰熊',code:'06',name:'灰熊坦克',module:'炮塔',elevation:[0,5],note:'圆形身管与护套沿同一轴抬升。原件对比中，可分别查看炮塔、炮管和履带车体。'}
]
const views=[['home','透视',49,24],['side','侧面',90,0],['front','正面',0,0],['top','俯视',90,90],['rear','后侧',222,23]]
const app={mode:0,blue:0,detail:true,az:49,el:24,zoom:1,auto:false,pose:{},focus:0,loaded:false,split:0,cut:50,sourcePaint:0}
let renderer,sceneList,needShadow=true,queued=false,fit=true,stepTime=0,scanTimer,requestedScan=true,token=0
let selectedParts=[],camera=null,bounds=null,baseHeight=65,eyeDistance=140,delta=[0,0,0],tracking=true
function busyError(err){
  console.error(err)
  $('progress').textContent='打开失败 · '+(err?.message||String(err))
  $('busy').hidden=false
  $('busy').classList.add('error')
}
window.addEventListener('unhandledrejection',e=>busyError(e.reason))
window.addEventListener('error',e=>busyError(e.error||e.message))
function group(id,options,active,handler){
  const el=$(id)
  el.replaceChildren()
  options.forEach((v,i)=>{
    const b=document.createElement('button')
    if(Array.isArray(v)){
      const em=document.createElement('em')
      em.textContent=v[0]
      b.append(em,v[1])
    }else b.textContent=v
    b.onclick=()=>handler(i)
    el.append(b)
  })
  mark(id,active)
}
function mark(id,i){
  Array.from($(id).children).forEach((v,j)=>{
    v.classList.toggle('active',j===i)
    v.setAttribute('aria-pressed',j===i?'true':'false')
  })
}
function clearPick(){
  app.selected=null
  $('pick').hidden=true
}
function invalidate(changes=false,refit=false){
  if(changes)needShadow=true
  if(refit)fit=true
  requestedScan=true
  if(!queued&&app.loaded){queued=true;requestAnimationFrame(frame)}
}
function defaultPose(){
  return app.model.id==='Unload'?{lift:app.data.tilt}:{}
}
const closeViews={
  grizzly:[
    ['右后悬挂',136,16,[-17.2,4.68,6.85],12.9,39],
    ['左后悬挂',224,16,[-17.2,4.68,-6.46],12.9,39]
  ],
  miner:[
    ['滚筒与托臂',41,13,[22.15,8.18,-2.04],25.22,67],
    ['后斗举升缸',247,12,[-15.4,15.6,12.3],21.72,57],
    ['时空环',65,21,[7.81,20.33,-7.3],24.5,66],
    ['负重轮组',278,8,[-6.14,5.51,10.46],23.02,74]
  ]
}
function closeView(i){
  const [,az,el,target,height,dist]=app.presets[i]
  if(!app.loaded)return
  turnAuto(false);clearPick()
  app.detail=$('details').checked=true
  app.focus=0;mark('focus',0);sliders()
  tracking=fit=false;app.ortho=false
  app.az=az;app.el=el;app.zoom=1;delta=[0,0,0]
  bounds=target.slice()
  baseHeight=height*Math.max(1,1.36*canvas.clientHeight/canvas.clientWidth)
  eyeDistance=dist
  mark('cameras',-1);invalidate(true)
}
const minerFilters=[null,['Track','Wheel','Axle','Chassis'],['Arm','Roll'],['Carrier','Skip','Lift','Rod'],['Cab','Halo','Pack']]
function assemble(){
  const data=app.data,tag=app.model.id
  const all=app.unit==='grizzly'?['Hull','Turret','Barrel']:tag==='Hull'||app.unit==='miner'?['Hull']:['Hull',tag]
  const options=[all,['Hull'],...all.slice(1).map(key=>[key])]
  app.roles=options[app.focus]||all
  app.refRoles=app.model.profile==='raised'?['Raised']:app.roles
  const matrices=poseMatrices(data.joints,tag,app.mode===3?defaultPose():app.pose)
  selectedParts=Object.values(data.meshes).filter(p=>app.roles.includes(p.role)&&(app.detail||!p.detail))
  if(app.unit==='miner'&&app.focus&&app.mode!==3){
    const allow=minerFilters[app.focus]
    selectedParts=selectedParts.filter(p=>allow.includes(p.key.split(' | ')[1]))
  }
  for(const p of selectedParts)p.world=matrices[p.parent]
  selectedParts.sort((a,b)=>a.atlas.localeCompare(b.atlas))
  $('stats').textContent=selectedParts.length+' 件 · '+(selectedParts.reduce((n,p)=>n+p.ix,0)/3).toLocaleString('en-US')+' △'
}
function frameCamera(aspect){
  const b=basis(app.az,app.el),ortho=app.mode===3||app.ortho
  const f=canvas.clientHeight
  if(fit)tracking=true
  if(tracking){
    const p=[]
    for(const item of selectedParts)for(const x of item.points)p.push(point(item.world,x))
    const lo=[0,1,2].map(i=>Math.min(...p.map(a=>a[i])))
    const hi=[0,1,2].map(i=>Math.max(...p.map(a=>a[i])))
    bounds=scale(add(lo,hi),.5)
    const usable=clamp(1-(innerWidth<751?133:innerHeight<780?174:210)/f,.55,.84)
    const span=Math.hypot(...sub(hi,lo))
    eyeDistance=ortho?150:Math.max(35,span*2.16)
    for(let j=0;j<(ortho?1:5);j++){
      let x0=Infinity,y0=Infinity,x1=-Infinity,y1=-Infinity
      for(const t of p){
        const q=sub(t,bounds)
        const ratio=ortho?1:eyeDistance/Math.max(.1,eyeDistance-dot(q,b.dir))
        const x=dot(q,b.right)*ratio,y=dot(q,b.up)*ratio
        x0=Math.min(x0,x)
        y0=Math.min(y0,y);x1=Math.max(x1,x);y1=Math.max(y1,y)
      }
      bounds=add(bounds,add(scale(b.right,(x0+x1)*.5),scale(b.up,(y0+y1)*.5)))
      baseHeight=Math.max((x1-x0)/(.865*aspect),(y1-y0)/usable,2)
      if(!ortho)eyeDistance=Math.max(baseHeight*2.42,span*1.14,26)
    }
    delta=[0,0,0];app.zoom=1
    fit=false
  }
  const h=baseHeight/app.zoom,dist=ortho?150:eyeDistance
  const origin=add(bounds,delta),eye=add(origin,scale(b.dir,dist))
  const vp=mul(projection(ortho,aspect,h,dist),look(eye,b))
  return {view:vp,eye,...b,ortho,height:h}
}
function frame(t){
  queued=false
  if(!app.loaded)return
  const aspect=renderer.resize()
  if(app.auto){
    const dt=Math.min(50,t-(stepTime||t))
    app.az=(app.az+dt*.013)%360
  }
  stepTime=t
  if(needShadow||!selectedParts.length)assemble()
  updateSweep()
  camera=frameCamera(aspect)
  const measure=app.mode===3&&!app.split&&requestedScan&&!app.auto&&!drag&&Date.now()-(app.lastWheel||0)>110
  renderer.display(app.data,selectedParts,camera,app,needShadow,measure)
  if(measure)requestedScan=false
  needShadow=false
  $('viewLabel').textContent=(camera.ortho?'ORTHO':'PERSP')+'  /  '+Math.round((app.az%360+360)%360)+'°  ·  '+Math.round(app.el)+'°'
  if(app.auto)invalidate()
  else if(app.mode===3&&!app.split&&requestedScan&&!drag){clearTimeout(scanTimer);scanTimer=setTimeout(()=>invalidate(),130)}
}
function turnAuto(on){
  app.auto=on;stepTime=0
  const b=$('cameras').lastElementChild
  b.classList.toggle('active',on)
  b.setAttribute('aria-pressed',String(on))
  b.textContent=on?'暂停':'环绕'
  if(on){
    tracking=true
    app.ortho=false
    for(const v of Array.from($('cameras').children).slice(0,-1)){v.classList.remove('active');v.setAttribute('aria-pressed','false')}
    clearPick()
    if(app.mode===3)$('percent').textContent='暂停后测量'
  }
  invalidate()
}
function view(i){
  if(i===views.length){turnAuto(!app.auto);return}
  turnAuto(false)
  const [key,caption,az,el]=views[i]
  app.az=az;app.el=el;app.ortho=['front','side','top'].includes(key)
  clearPick();mark('cameras',i);invalidate(false,true)
}
function sliders(){
  const cont=$('sliders')
  cont.replaceChildren()
  const items=[]
  const isUpper=app.unit!=='miner'&&app.model.id!=='Hull'&&app.focus!==1
  if(app.unit==='miner'){
    if(app.focus===0||app.focus===3)items.push(['lift','料斗举升',0,app.data.tilt])
    if(app.focus===0||app.focus===2)items.push(['roll','滚筒转动',0,360])
    if(app.data.head==='c062'&&app.mode===0&&(app.focus===0||app.focus===4))items.push(['energy','传送仪辉光',0,200])
  }
  if(isUpper)items.push(['yaw','上装回转',-180,180])
  if(isUpper&&app.model.elevation&&!(app.unit==='grizzly'&&app.focus===2))items.push(['elev','俯仰偏移',...app.model.elevation])
  if(isUpper&&app.model.id==='Recovery')items.push(['jaw','夹爪合拢',0,9])
  if(app.unit==='ifv'&&app.focus<2)items.push(['steer','前轮转向',-9,9])
  $('joints').hidden=app.mode===3||!items.length
  for(const [param,label,lo,hi] of items){
    const l=document.createElement('label')
    l.className='range'
    l.innerHTML='<div><span>'+label+'</span><output></output></div><input type="range" id="'+param+'" aria-label="'+label+'" min="'+lo+'" max="'+hi+'" step="1">'
    const input=l.querySelector('input')
    input.value=app.pose[param]??(param==='energy'?100:0)
    const show=()=>{
      l.querySelector('output').textContent=input.value+(param==='energy'?'%':'°')
      input.style.setProperty('--val',100*(+input.value-lo)/(hi-lo)+'%')
    }
    input.oninput=()=>{app.pose[param]=+input.value;show();clearPick();invalidate(param!=='energy')}
    show();cont.append(l)
  }
}
function setCut(v){
  app.cut=clamp(Math.round(v),0,100)
  $('cut').value=app.cut
  $('cut').style.setProperty('--val',app.cut+'%')
  $('cutValue').textContent=app.cut+'%'
  $('divider').style.left=app.cut+'%'
  $('divider').hidden=app.mode!==3||!app.split||app.cut===0||app.cut===100
  invalidate()
}
function showDiff(split) {
  app.split=split
  mark('diffModes',split)
  $('splitBox').hidden=!split
  $('metric').hidden=!!split
  setCut(app.cut)
  if(app.mode===3)$('tip').textContent=split?'拖动竖线比较原件与成品　·　左键旋转　·　滚轮缩放':'橙色为原件超出部分　·　薄荷绿为模型超出部分'
  invalidate(true)
}
function setMode(i) {
  const old=app.mode
  app.mode=i
  $('closeups').hidden=i===3||!app.presets.length
  if(app.unit==='miner'){
    $('focus').hidden=i===3
    if(i===3){app.focus=0;mark('focus',0)}
  }else $('focus').hidden=false
  mark('modes',i)
  $('swatches').hidden=i!==0
  $('difference').hidden=i!==3
  if(i===3)$('percent').textContent=app.auto?'暂停后测量':'测量中'
  $('tip').textContent=i===3?'橙色为原件超出部分　·　薄荷绿为模型超出部分':'左键旋转　·　滚轮缩放　·　右键平移　·　单击查看部件'
  showDiff(app.split)
  clearPick();sliders()
  invalidate(true,old===3||i===3)
}
function focusOn(i){
  app.focus=i;mark('focus',i);sliders();clearPick()
  invalidate(true,true)
}
function setPaint(i){
  app.blue=i;mark('paints',i);invalidate()
}
async function choose(i,reset=false){
  const ticket=++token
  const old=app.model,m=sceneList[i]
  app.loaded=false
  app.index=i;app.model=m;app.unit=m.unit;app.data=assets[m.unit];app.pose=defaultPose();app.focus=0
  app.selected=null;selectedParts=[]
  $('busy').hidden=!!app.data.ready
  $('progress').textContent='读取 '+m.name+' 的模型和贴图'
  $('name').textContent=m.name
  $('code').textContent=(m.unit==='miner'?(m.profile?'CMON':'CMIN')+'  /  CHRONO MINER':m.unit==='ifv'?'FV  /  ORIGINAL IFV':'GTNK  /  GRIZZLY')+'   +   '+m.code
  $('remark').textContent=m.note
  mark('models',i)
  const labels=m.unit==='miner'?['整车','底盘','滚筒','料斗','前舱']:m.unit==='grizzly'?['整车','车体','炮塔','炮管']:m.id==='Hull'?['六轮底盘']:['整车','底盘',m.module]
  group('focus',labels,0,focusOn)
  app.presets=closeViews[m.unit]||[]
  if(m.unit==='grizzly'&&!['mounted','air'].includes(app.data.edition))app.presets=[]
  group('closeups',app.presets.map(p=>p[0]),-1,closeView)
  for(const b of $('closeups').children)b.removeAttribute('aria-pressed')
  $('zero').textContent=m.unit==='miner'?'复原姿态':'关节归零'
  if(reset){app.detail=true;$('details').checked=true;app.blue=0;app.mode=0;app.split=0;app.cut=50;app.sourcePaint=0;mark('sourcePaint',0)}
  if(!app.data.task)app.data.task=renderer.loadModel(app.data)
  await app.data.task
  if(ticket!==token)return
  app.loaded=true
  $('busy').hidden=true
  setMode(app.mode);setPaint(app.blue)
  if(!old||reset||old.unit!==m.unit)view(0)
  else {turnAuto(false);invalidate(true,true)}
  document.body.dataset.active=m.id
}
const canvas=$('view')
let drag=null
function pointer(e){
  const r=canvas.getBoundingClientRect()
  return [e.clientX-r.left,e.clientY-r.top]
}
canvas.oncontextmenu=e=>e.preventDefault()
canvas.onpointerdown=e=>{
  if(!app.loaded||!e.isPrimary)return
  canvas.setPointerCapture(e.pointerId)
  const [x,y]=pointer(e)
  turnAuto(false)
  drag={x,y,sx:x,sy:y,panning:e.button!==0||e.shiftKey,moved:false}
}
canvas.onpointermove=e=>{
  if(!drag||!camera||!e.isPrimary)return
  const [x,y]=pointer(e),dx=x-drag.x,dy=y-drag.y
  if(!drag.moved&&Math.hypot(x-drag.sx,y-drag.sy)<3)return
  drag.x=x;drag.y=y;drag.moved=true
  clearPick()
  if(drag.panning){
    tracking=false
    const fac=camera.height/canvas.clientHeight
    delta=add(delta,add(scale(camera.right,-dx*fac),scale(camera.up,dy*fac)))
  }else{
    app.az-=dx*.33;app.el=clamp(app.el+dy*.30,-89.8,89.8)
    mark('cameras',-1)
  }
  if(app.mode===3)$('percent').textContent='测量中'
  invalidate()
}
canvas.onpointerup=e=>{
  if(!drag||!e.isPrimary)return
  const [x,y]=pointer(e)
  if(camera&&!drag.moved&&!drag.panning&&app.mode!==3){
    const part=renderer.pick(selectedParts,camera.view,x/canvas.clientWidth,y/canvas.clientHeight)
    if(!part||part===app.selected)clearPick()
    else{
      app.selected=part
      const a=$('pick'),b=document.createElement('span')
      a.textContent=part.label
      b.textContent=part.atlas+'  /  '+(part.ix/3).toLocaleString('en-US')+' △'
      a.append(b);a.hidden=false
      a.style.left=clamp(x+15,10,canvas.clientWidth-a.offsetWidth-10)+'px'
      a.style.top=clamp(y-a.offsetHeight-12,6,canvas.clientHeight-a.offsetHeight-68)+'px'
    }
  }
  drag=null;invalidate()
}
canvas.onpointercancel=()=>{drag=null;invalidate()}
canvas.addEventListener('wheel',e=>{
  if(!camera)return
  e.preventDefault();clearPick();turnAuto(false)
  tracking=false
  const last=app.zoom
  app.zoom=clamp(last*Math.exp(-e.deltaY*.0012),.45,7)
  const [x,y]=pointer(e)
  const h=camera.height*(1-last/app.zoom)/canvas.clientHeight
  delta=add(delta,add(scale(camera.right,h*(x-canvas.clientWidth/2)),scale(camera.up,h*(canvas.clientHeight/2-y))))
  app.lastWheel=Date.now()
  invalidate()
},{passive:false})
canvas.ondblclick=()=>{clearPick();invalidate(false,true)}
canvas.addEventListener('webglcontextlost',()=>busyError(Error('显卡上下文已释放，请重新打开本页。')))
window.onkeydown=e=>{
  if(!app.loaded||e.isComposing||e.metaKey||e.altKey||e.ctrlKey)return
  if(e.key.toLowerCase()==='r')choose(app.index,true)
  if(e.key==='Escape'){clearPick();turnAuto(false)}
  if(e.target.tagName!=='INPUT'&&e.target.tagName!=='BUTTON'){
    if(e.code==='Space'){e.preventDefault();turnAuto(!app.auto)}
    if(e.key.startsWith('Arrow')){
      app.az+=(e.key==='ArrowLeft'?-5:e.key==='ArrowRight'?5:0)
      app.el=clamp(app.el+(e.key==='ArrowUp'?5:e.key==='ArrowDown'?-5:0),-90,90)
      mark('cameras',-1);clearPick();invalidate()
    }
  }
}
window.addEventListener('resize',()=>{clearPick();invalidate(false,true)})
const source=$('assets'),assets=JSON.parse(source.textContent)
source.remove()
async function init(){
  if(typeof DecompressionStream!=='function')throw Error('请用支持 gzip 流的新版浏览器查看此文件。')
  sceneList=modelTable.filter(m=>assets[m.unit])
  if(assets.miner?.head==='c062'){
    closeViews.miner[2]=['传送仪前罩',39,19,[15.73,17.45,-1.0],23.8,62]
    for(const m of sceneList.filter(x=>x.unit==='miner')){
      m.name=m.name.replace('矿车','矿车 V2')
      m.note='前罩参考盟军超时空传送仪 C062。点「传送仪前罩」可近看非对称开槽。辉光默认 100%。原件对比使用'+(m.profile?'卸矿':'行驶')+'姿态。'
    }
  }
  const v=assets.grizzly?.edition,gt=sceneList.find(m=>m.unit==='grizzly')
  if(gt&&['mounted','air','fans','fuel','drums'].includes(v)){
    gt.code=['air','mounted'].includes(v)?'08':'07'
    gt.name+=' · '+({mounted:'大油桶版',air:'风扇版',fans:'风扇版',fuel:'油桶版',drums:'大油桶版'})[v]
    if(gt.code==='08')gt.note='点选左、右后悬挂，观察轮毂、摆臂和减振器的连接。双击画面回到全景。这里只展示静态悬挂。'
  }
  renderer=createRenderer(canvas)
  group('models',sceneList.map(m=>[m.code,m.button]),0,i=>choose(i))
  group('diffModes',['轮廓差异','滑动对照'],0,showDiff)
  group('sourcePaint',['原色','炭黑','盟军蓝'],0,i=>{app.sourcePaint=i;mark('sourcePaint',i);invalidate()})
  $('cut').oninput=e=>setCut(+e.target.value)
  $('divider').onpointerdown=e=>{
    $('divider').setPointerCapture(e.pointerId)
    turnAuto(false)
    e.preventDefault()
  }
  $('divider').onpointermove=e=>{
    if(!$('divider').hasPointerCapture(e.pointerId))return
    const rect=canvas.getBoundingClientRect()
    setCut(clamp((e.clientX-rect.left)*100/rect.width,1,99))
  }
  group('modes',['材质','素模','所属色区','原件对比'],0,setMode)
  group('paints',['炭黑','盟军蓝'],0,setPaint)
  group('cameras',[...views.map(v=>v[1]),'环绕'],0,view)
  $('details').onchange=e=>{app.detail=e.target.checked;clearPick();invalidate(true,app.mode===3)}
  $('zero').onclick=()=>{app.pose=defaultPose();sliders();clearPick();invalidate(true)}
  $('reset').onclick=()=>choose(app.index,true)
  initSweep()
  await choose(0,true)
}
init().catch(busyError)
