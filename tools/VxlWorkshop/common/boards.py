"""Same camera for source, bare structure, detailed assembly and the silhouette delta."""
from pathlib import Path
import sys,json,os
import numpy as np
from PIL import Image,ImageFont,ImageDraw
from config import build, cfg, pkg, tmp, out
from framing import layout,select
from voxels import readsections
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import sweep

def font(sz,bold=0):
    root=Path(os.environ.get('WINDIR','C:/Windows'))/'Fonts'
    return ImageFont.truetype(str(root/('msyh.ttc','msyhbd.ttc','consolab.ttf')[bold]),sz)

def load(label):
    return json.loads((pkg/'History'/(label+'_Inventory.json')).read_text('utf8'))['files']

miner=cfg['unit']=='miner'
if miner:
    roles=('CMIN','CMON')
    meta=load('CMIN')+load('CMON')
    jobs=[('CMIN','行驶','miner','Hull'),('CMON','卸矿','raised','Hull')]
    name='超时空矿车'
else:
    from config import roles
    meta=load('GTNK')
    jobs=[('Vehicle','整车','grizzly','Hull+Turret+Barrel')]
    jobs.extend((r,title,'grizzly',r) for r,title in zip(roles,('车体','炮塔','炮管')))
    name='灰熊坦克'
frames={r:(np.array(i['legacy_origin']),np.array(i['sections'][0]['step']))for r,i in zip(roles,meta)}
arrays=[next(readsections(Path(m['vxl'])))[1]for m in meta]
pal=(Path(cfg['asset'])/'cache/unittem.pal').read_bytes()
palette=np.clip(np.frombuffer(pal,dtype='B').reshape(-1,3).astype(float)*255/63,0,255)
for j in range(16,32):
    palette[j]=np.clip(np.array([64,128,210])*((33-j)/10),0,255)

def rawview(role,direction):
    A,p,span=layout(role,direction)
    W,H=1500,1080
    out=np.zeros((H,W,4),'B')
    front=np.full((H,W),-100.,np.float32)
    du,dv,dn=A.T
    uind,vind,dep=[abs(d).argmax()for d in A.T]
    for i in select(role):
        section=arrays[i];lo,s=frames[roles[i]];q=p-lo
        u=((q[uind]+(np.arange(W)+.5-W/2)*span/W*du[uind])/s[uind]).astype('d')
        v=((q[vind]+(H/2-.5-np.arange(H))*span/W*dv[vind])/s[vind]).astype('d')
        a=np.transpose(section,(uind,vind,dep))
        if dn[dep]>0:a=a[:,:,::-1]
        ok0=(u>=0)&(u<a.shape[0]);ok1=(v>=0)&(v<a.shape[1])
        ii=ok0.nonzero()[0];jj=ok1.nonzero()[0]
        u0=u[ii].astype(int);v0=v[jj].astype(int)
        proj=np.argmax(a>=0,2)
        index=np.take_along_axis(a,proj[:,:,None],axis=2)[:,:,0]
        colors=index[u0[None,:],v0[:,None]]
        height=(lo[dep]+(a.shape[2]-proj if dn[dep]>0 else proj)*s[dep])*dn[dep]
        z=height[u0[None,:],v0[:,None]]
        rect=np.ix_(jj,ii);old=front[rect]
        hit=(colors>=0)&(z>old)
        fac=1.0 if direction==2 else .92 if direction==1 else .874
        rgba=out[rect]
        rgba[hit,:3]=(palette[colors[hit]]*fac).astype('B')
        rgba[hit,3]=255;out[rect]=rgba
        front[rect]=np.where(hit,z,old)
    return Image.fromarray(out)
def tx(draw,p,t,size=36,color="#f6f4ef",b=0,anchor='la'):
    draw.text(p,t,font=font(size,b),fill=color,anchor=anchor)
def fit(canvas,pic,box,sharp=False):
    x,y,w,h=box
    ar=min(w/pic.width,h/pic.height);sz=(int(ar*pic.width),int(ar*pic.height))
    q=pic.resize(sz,Image.Resampling.NEAREST if sharp else Image.Resampling.LANCZOS)
    canvas.paste(q,(x+(w-q.width)//2,y+(h-q.height)//2),q if q.mode=='RGBA'else None)

def board(role,subtitle,profile,assembly):
    spec=sweep.PROFILES[profile]
    if not sweep.data(build,profile):
        raise ValueError('Run sweep.py before making comparison plates.')
    table=[sweep.parse(build/layer/(spec['stem']+'.csv'),spec)[assembly] for layer in sweep.LAYERS]
    canvas=Image.new('RGB',(3720,2186),'#11181e')
    d=ImageDraw.Draw(canvas)
    gold='#f4b361';gray='#b0c4cd';mint='#7ad9c5';white='#faf8f0'
    filename=__import__('variants').miner_id(cfg) if miner else __import__('variants').grizzly_id(cfg)
    tx(d,(68,38),'NEX    /    VXL WORKSHOP     +     '+filename.upper(),31,gold,2)
    tx(d,(65,93),f'{name}    /    {subtitle}',63,white,1)
    tx(d,(3650,126),spec['stem']+'    /    '+('DISCHARGE' if role=='CMON' else 'TRAVEL' if role=='CMIN' else role.upper())+'       •       32,221   VIEWS',33,gray,2,'ra')
    d.line((69,207,3650,207),'#495761',2)
    for c,title in enumerate(('原始体素','写实主体','附加细节后','分层轮廓')):
        x=68+903*c
        tx(d,(x,248),'0'+str(c+1),34,gold,2)
        tx(d,(x+68,232),title,41,white,1)
    for r,caption in enumerate(('侧视','正视','俯视')):
        y=326+534*r
        images=[rawview(role,r)]
        for prefix in ('main','ortho'):
            with Image.open(tmp/f'{prefix}_{role}{r}.png') as src:
                images.append(src.convert('RGBA'))
        orig,main,full=[np.asarray(q)[:,:,3]>=128 for q in images]
        rgba=np.zeros((*orig.shape,4),'B')
        rgba[orig & ~full]=[243,168,73,255]
        rgba[orig & main]=[112,141,157,255]
        rgba[~orig & main]=[122,217,197,255]
        rgba[full & ~main & orig]=[154,150,206,255]
        rgba[full & ~main & ~orig]=[231,140,167,255]
        images.append(Image.fromarray(rgba))
        left,up,right,bottom=images[-1].getbbox()
        crop=(left-10,up-10,right+10,bottom+10)
        for j,pic in enumerate(images):
            x=68+j*903
            d.rectangle((x,y,x+872,y+512),fill='#1c252c')
            fit(canvas,pic.crop(crop),(x+24,y+66,824,429),j==0)
            if j==0:tx(d,(x+24,y+14),caption,32,gray,1)
            if j in (1,2):
                measured=table[j-1][(90,0,32220)[r]]/100000
                diff=main if j==1 else full
                visual=100*np.count_nonzero(orig & diff)/np.count_nonzero(orig | diff)
                if abs(measured-visual)>1.1:
                    raise ValueError(f'{role} direction {r} layer {j} disagrees with sweep {visual} vs {measured}')
                tx(d,(x+840,y+23),f'IoU   {measured:.2f}%',31,mint if j==1 else gold,2,'ra')
    for i,(colour,text) in enumerate((
        ('#708d9d','原件与主体重合'),('#f3a849','仅原件'),(mint,'主体超出'),('#9a96ce','配件补足原件'),('#e78ca7','配件超出'))):
        x=71+715*i
        d.rectangle((x,1964,x+33,1997),fill=colour)
        tx(d,(x+56,1954),text,33,white,1)
    tx(d,(69,2051),'同一行使用相同原点与正交投影。蓝色标出原件的所属色区。主体与含配件版分别采样，配件无需追求轮廓重合。',34,gray)
    folder=out/'Audit'
    folder.mkdir(exist_ok=True)
    canvas.save(folder/('Layers_'+role+'.png'),compress_level=5)
    print('Checked',role,filename)

if __name__=='__main__':
    for job in jobs:board(*job)
