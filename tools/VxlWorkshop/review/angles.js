// Direction indices have exactly the same ordering as sweep.AXES. Opposite views share
// a binary projection when mirrored, including the two halves of the horizon.
const sweepTables=JSON.parse($('sweepData').textContent)
$('sweepData').remove()
const sweepCache=new Map()
let activeSweep=null
const wrap360=a=>(a%360+360)%360
const percentOf=n=>(n/100000).toFixed(2)+'%'

function sampleIndex(az,el) {
  if(el<0){az+=180;el=-el}
  if(el===90)return 32220
  if(el===0)return wrap360(az)%180
  return 180+(el-1)*360+wrap360(az)
}
function anglesFor(index) {
  if(index===32220)return [0,90]
  if(index<180)return [index,0]
  return [(index-180)%360,1+Math.floor((index-180)/360)]
}
function readSweep(encoded) {
  const raw=Uint8Array.from(atob(encoded),c=>c.charCodeAt(0))
  const buf=new DataView(raw.buffer)
  if(buf.byteLength!==32221*4)throw Error('方向采样长度异常')
  const values=new Uint32Array(32221)
  let low=0,high=0,total=0
  for(let j=0;j<values.length;j++){
    const v=buf.getUint32(j*4,true)
    if(v>10000000)throw Error('无效的交并比')
    values[j]=v
    if(v<values[low])low=j
    if(v>values[high])high=j
    total+=v
  }
  return {values,lowest:anglesFor(low),low:values[low],high:values[high],mean:total/values.length}
}
function drawSweep(sample,lo,hi) {
  const ctx=$('directions').getContext('2d')
  const pixels=ctx.createImageData(360,91),dst=pixels.data
  const colors=[ [252,172,80], [53,65,78], [109,218,201] ]
  let k=0
  for(let e=90;e>=0;e--)for(let a=0;a<360;a++){
    const u=(sample.values[sampleIndex(a,e)]-lo)*2/Math.max(1,hi-lo)
    const i=u>1?1:0
    for(let ch=0;ch<3;ch++)dst[k++]=colors[i][ch]+(u-i)*(colors[i+1][ch]-colors[i][ch])
    dst[k++]=255
  }
  ctx.putImageData(pixels,0,0)
  $('plotLow').textContent=percentOf(lo)
  $('plotHigh').textContent=percentOf(hi)
}
function updateSweep(){
  const profile=app.model.profile||app.unit
  const key=app.roles.join('+'),record=sweepTables[profile]?.[key]
  const show=!!record&&app.mode===3
  $('sweep').hidden=!show
  if(!show){activeSweep=null;return}
  const id=profile+'/'+key
  if(!sweepCache.has(id))sweepCache.set(id, [readSweep(record.master),readSweep(record.full)])
  const pair=sweepCache.get(id),current=pair[Number(app.detail)]
  if(activeSweep!==current){
    activeSweep=current
    $('sweepLayer').textContent=(app.detail?'含配件':'主体')+'  /  32,221 个方向'
    $('sweepMean').textContent=percentOf(current.mean)
    $('goLowest').textContent='查看最低重合率　'+percentOf(current.low)+'　↗'
    $('goLowest').title='方位 '+current.lowest[0]+'°　仰角 '+current.lowest[1]+'°'
    drawSweep(current,Math.min(...pair.map(item=>item.low)),Math.max(...pair.map(item=>item.high)))
  }
  const az=wrap360(Math.round(app.az)),el=clamp(Math.round(app.el),-90,90)
  const idx=sampleIndex(az,el)
  const point=$('sweepPoint')
  point.textContent=percentOf(current.values[idx])
  if(document.activeElement!==$('sampleAz'))$('sampleAz').value=az
  if(document.activeElement!==$('sampleEl'))$('sampleEl').value=el
  $('plotPin').style.left=(wrap360(az+(el<0?180:0))+.5)/360*100+'%'
  $('plotPin').style.top=(90.5-Math.abs(el))/91*100+'%'
}
function jumpSweep(az,el){
  if(!app.loaded||app.mode!==3||!activeSweep)return
  turnAuto(false)
  app.az=wrap360(Math.round(az))
  app.el=clamp(Math.round(el),-90,90)
  clearPick()
  mark('cameras',views.findIndex(v=>['front','side','top'].includes(v[0])&&v[2]===app.az&&v[3]===app.el))
  $('percent').textContent='测量中'
  invalidate(false,true)
}
function initSweep(){
  const heat=$('directions')
  const pick=e=>{
    const r=heat.getBoundingClientRect()
    const x=clamp(Math.floor((e.clientX-r.left)*360/r.width),0,359)
    const y=clamp(90-Math.floor((e.clientY-r.top)*91/r.height),0,90)
    return [x,y]
  }
  heat.onpointerdown=e=>{
    if(e.button!==0||!e.isPrimary)return
    heat.setPointerCapture(e.pointerId)
    jumpSweep(...pick(e))
  }
  heat.onpointermove=e=>{
    const [a,b]=pick(e)
    if(heat.hasPointerCapture(e.pointerId))jumpSweep(a,b)
    if(activeSweep)heat.title='方位 '+a+'°　仰角 '+b+'°　'+percentOf(activeSweep.values[sampleIndex(a,b)])
  }
  heat.onkeydown=e=>{
    if(!e.key.startsWith('Arrow'))return
    e.stopPropagation()
    e.preventDefault()
    jumpSweep(app.az+(e.key==='ArrowLeft'?-1:e.key==='ArrowRight'?1:0),
              app.el+(e.key==='ArrowUp'?1:e.key==='ArrowDown'?-1:0))
  }
  for(const id of ['sampleAz','sampleEl']){
    const input=$(id)
    const enter=()=>{
      const prev=id==='sampleAz'?wrap360(Math.round(app.az)):Math.round(app.el)
      const n=Number.isFinite(input.valueAsNumber)?Math.round(input.valueAsNumber):prev
      input.value=id==='sampleAz'?wrap360(n):clamp(n,-90,90)
      if(Number(input.value)!==prev)jumpSweep(+$('sampleAz').value,+$('sampleEl').value)
    }
    input.onfocus=()=>{turnAuto(false);input.select()}
    input.onchange=enter
    input.onkeydown=e=>{if(e.key==='Enter'){e.preventDefault();input.blur()}}
  }
  $('goLowest').onclick=()=>{if(activeSweep)jumpSweep(...activeSweep.lowest)}
}
