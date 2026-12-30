"""Local, network-independent presentation and before / after slider."""
from pathlib import Path
import base64,io,json
from PIL import Image
template="""<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>__TITLE__</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#101417;color:#e6ebeb;font:15px/1.6 "Microsoft YaHei",sans-serif}
header,footer{display:flex;gap:22px;align-items:center;justify-content:space-between;flex-wrap:wrap;margin:0 auto;padding:20px 3.2%}header{border-bottom:1px solid #344149}
header .cap{font:bold 12px Consolas;letter-spacing:.16em;color:#edb777}h1{font-weight:600;font-size:27px;line-height:1.15;margin:7px 0}nav{display:flex;gap:10px;flex-wrap:wrap}
button,a{font:inherit;background:#1c2429;border:1px solid #3d494f;color:#e5ebea;text-decoration:none;padding:7px 15px;border-radius:4px;cursor:pointer}
button:hover,a:hover{border-color:#eab570}button[aria-current=true],button.hot{color:#101417;background:#eab570;border-color:#eab570}
main{margin:20px 3.2%;display:grid;grid-template-columns:minmax(0,1fr) 268px;gap:20px}
#photo{display:grid;place-items:center;position:relative;min-height:270px;height:min(65vh,1100px);background:#0b1013;overflow:hidden;border:1px solid #2f383d;border-radius:6px}
#base,#after{display:block;position:absolute;width:100%;height:100%;object-fit:contain;inset:0;cursor:zoom-in;user-select:none}
#divider{position:absolute;top:0;bottom:0;height:100%;background:#efb777;width:2px;pointer-events:none}
#range{display:block;accent-color:#eab570;width:calc(100% - 180px);margin:0 17px}#slide{display:flex;justify-content:space-between;align-items:center;margin:13px 10px;font-weight:600}#slide span{white-space:nowrap;color:#c7d4d6}
.desc{display:flex;gap:25px;padding:18px 0;align-items:flex-start;justify-content:space-between}
h2{font-size:20px;margin:0 0 6px;font-weight:600}p{color:#aebfc6;margin:0}#count{white-space:nowrap;color:#eab570;font:16px Consolas;padding-top:6px}
#list{display:grid;align-content:start;gap:7px;max-height:calc(65vh + 120px);overflow-y:auto;scrollbar-color:#41505a transparent;padding-right:5px}
#list button{min-height:57px;display:flex;gap:15px;align-items:center;text-align:left;border-radius:5px;padding:5px;line-height:1.3}
#list img{width:84px;height:53px;object-fit:cover;border-radius:2px}footer{border-top:1px solid #344149;color:#899ca5;padding-top:13px;font-size:13px}
#zoom{padding:0;margin:0;position:fixed;inset:0;width:100vw;height:100vh;max-width:none;max-height:none;border:none;background:#0d1216;overflow:auto}
#zoom img{display:block;max-width:none;cursor:zoom-out}#zoom button{position:fixed;top:12px;right:18px}
[hidden]{display:none!important}
@media(max-width:930px){main{display:flex;flex-direction:column}#list{display:flex;flex-wrap:nowrap;overflow-x:auto;order:2}#list button{min-width:168px;font-size:13px;gap:6px}#list img{width:78px;height:50px}
#photo{height:74vw;min-height:0}h1{font-size:22px}.desc{padding:12px 0}.desc p{font-size:13px}header{gap:9px}nav{gap:4px}button,a{padding:5px 8px;font-size:14px}footer{gap:7px}}
#row{display:flex;gap:8px;margin:13px 3.2% 0;align-items:center;overflow-x:auto;scrollbar-width:thin}
#row button{white-space:nowrap;padding:4px 15px;font-size:14px;border-radius:4px;background:transparent;border:1px solid transparent;color:#adbdc6}
#row button[aria-pressed=true]{background:#2e3437;border:1px solid #60543e;color:#f1bd7e}
#range{flex:1;min-width:36px;width:auto}
#divider{user-select:none;cursor:ew-resize;pointer-events:auto;touch-action:none;width:24px;transform:translateX(-50%);background:linear-gradient(to right,transparent 45%,#efb777 45% 55%,transparent 55%)}
#divider:after{content:"↔";position:absolute;top:49%;left:-5px;font:20px/32px Consolas;text-align:center;width:34px;background:#efb777;color:#1d2329;border-radius:4px}
#list button span{font:11px Consolas;color:#a6b8bf;margin-right:6px}
#list button[aria-current=true] span{color:#614319}
#photo img{-webkit-user-drag:none}
header{padding:13px 3.2%}
main{margin-top:12px}
@media(max-height:760px){header{padding:9px 3.2%}h1{font-size:22px}#photo{height:59vh}#list{max-height:calc(59vh + 104px)}.desc{padding:10px 0}#row{margin-top:7px}}
</style></head>
<body>
<header><div><div class="cap">NEX &nbsp; / &nbsp; VXL WORKSHOP &nbsp; / &nbsp; __TAG__</div><h1>__TITLE__</h1></div>
<nav><button id="prev" title="上一个视角">←</button><button id="next" title="下一个视角">→</button><button id="swap" class="hot">涂装对照</button><a href="__NOTES__" download>Blender 工程</a><a id="download" href="__GLB__" download>4K GLB</a></nav></header>
<div id="row"></div><main><section><div id="photo"><img id="base" alt=""><img id="after" hidden alt=""><div id="divider" hidden></div></div>
<div id="slide" hidden><span id="lt"></span><input type="range" min="0" max="100" value="48" aria-label="对照分界" id="range"><span id="rt"></span></div>
<div class="desc"><div><h2 id="caption"></h2><p id="note"></p></div><div id="count"></div></div></section><aside id="list" aria-label="渲染和验证视图"></aside></main>
<footer><span>__SUB__</span><span>方向键切换　·　点击画面查看大图　·　Esc 退出大图</span></footer>
<dialog id="zoom"><button>关闭</button><img alt="放大图"></dialog>
<script>
const groups=__GROUPS__,downloads=__MODELS__,src=__IMAGES__,cards=__ITEMS__,el=x=>document.getElementById(x);
let current=0,split=false;
const list=el('list'),base=el('base'),after=el('after');
Object.entries(groups).forEach(([label,index])=>{
  const b=document.createElement('button')
  b.textContent=label
  b.onclick=()=>show(index)
  el('row').append(b)
})
cards.forEach(([name,k],i)=>{const button=document.createElement('button'),im=new Image();im.src=src[k].thumb;im.alt='';button.append(im,document.createTextNode(name));button.onclick=()=>show(i);list.appendChild(button)});
function cut(){let x=el('range').value;after.style.clipPath='inset(0 0 0 '+x+'%)';el('divider').style.left=x+'%'}
function show(i){current=(i+cards.length)%cards.length;const [name,k,caption,note,other,left,right]=cards[current];split=!!other;
const file=downloads[current],dl=el('download')
dl.hidden=!file
if(file)dl.href=file
let section=Object.values(groups).filter(index=>index<=current).length-1
Array.from(el('row').children).forEach((b,index)=>b.setAttribute('aria-pressed',String(index===section)))
base.src=src[k].full;base.alt=name;after.hidden=el('divider').hidden=el('slide').hidden=!split;
if(split){after.src=src[other].full;after.alt=right;el('lt').textContent=left;el('rt').textContent=right;cut()}
el('caption').textContent=caption;el('note').textContent=note;el('count').textContent=String(current+1).padStart(2,'0')+'  /  '+cards.length;
Array.from(list.children).forEach((b,j)=>b.setAttribute('aria-current',String(j===current)));const b=list.children[current],r=b.getBoundingClientRect(),p=list.getBoundingClientRect()
if(r.top<p.top||r.bottom>p.bottom)list.scrollTop+=r.top-p.top-8
if(r.left<p.left||r.right>p.right)list.scrollLeft+=r.left-p.left-6}
el('prev').onclick=()=>show(current-1);el('next').onclick=()=>show(current+1);el('swap').onclick=()=>show(cards.findIndex(c=>c[4]));el('range').oninput=cut;
const bar=el('divider')
bar.onpointerdown=e=>{bar.setPointerCapture(e.pointerId);e.preventDefault()}
bar.onpointermove=e=>{
  if(!bar.hasPointerCapture(e.pointerId))return
  const rect=el('photo').getBoundingClientRect()
  el('range').value=Math.min(99,Math.max(1,100*(e.clientX-rect.left)/rect.width))
  cut()
}
bar.onclick=e=>e.stopPropagation()
const dlg=el('zoom');function full(im){let big=dlg.querySelector('img');big.src=im.src;dlg.showModal();requestAnimationFrame(()=>{dlg.scrollLeft=Math.max(0,(big.width-innerWidth)/2);dlg.scrollTop=Math.max(0,(big.height-innerHeight)/2)})}
el('photo').onclick=e=>{let f=e.currentTarget.getBoundingClientRect();full(split&&(e.clientX-f.left)/f.width>el('range').value/100?after:base)}
dlg.onclick=()=>dlg.close();document.addEventListener('keydown',e=>{if(e.target===el('range')||dlg.open)return;if(e.key==='ArrowLeft')show(current-1);if(e.key==='ArrowRight')show(current+1)});show(0);
</script></body></html>"""
def create(directory,output,title,tag,sub,project,glb,cards,groups,models):
    files={}
    for c in cards:
        for key in [c[1]]+([c[4]]if len(c)>4 else []):
            if key in files:continue
            im=Image.open(directory/(key+'.png')).convert('RGB')
            files[key]={}
            for name,sz,q in [('full',(2610,2048),93),('thumb',(216,138),83)]:
                im.thumbnail(sz,Image.Resampling.LANCZOS)
                b=io.BytesIO();im.save(b,format='JPEG',quality=q,subsampling=0,optimize=True)
                files[key][name]='data:image/jpeg;base64,'+base64.b64encode(b.getvalue()).decode('ascii')
    html=template
    for name,value in [('TITLE',title),('SUB',sub),('TAG',tag),('NOTES',project),('GROUPS',json.dumps(groups,ensure_ascii=False)),('MODELS',json.dumps(models)),('GLB',glb),('ITEMS',json.dumps(cards,ensure_ascii=False)),('IMAGES',json.dumps(files))]:
        html=html.replace('__'+name+'__',value)
    assert all((output.parent/filename).is_file() for filename in [project,glb,*models.values()])
    output.write_text(html,encoding='utf8')
    print('gallery',output,len(files),output.stat().st_size)
