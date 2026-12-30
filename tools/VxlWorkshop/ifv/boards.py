from config import *
from PIL import Image,ImageFont,ImageDraw
import voxels as vp
B,D,T=build,out,tmp
P=Path(cfg['asset'])/'cache/unittem.pal'
def font(sz,b=0):
    return ImageFont.truetype('C:/Windows/Fonts/'+['msyh.ttc','msyhbd.ttc','consolab.ttf','consola.ttf'][b],sz)
def dump(p,x):
    p.write_text(json.dumps(x,ensure_ascii=False,indent=2),encoding='utf8')

from config import frames,roles
from framing import layout,select
from PIL import ImageOps
BG='#10161B';PANEL='#1b2329';LETTER='#f2f0e9';MUTE='#abc0c9';HI='#f1ac58';LINE='#43545b';MINT='#90dfd6'
from config import info,titles,keys
from framing import SCANS
arrays=[next(vp.readsections(Path(f['vxl'])))[1]for f in info]
palette=np.clip(np.frombuffer(P.read_bytes(),dtype='B').reshape(-1,3).astype(float)*255/63,0,255)
team_pal=palette.copy()
for i in range(16,32):team_pal[i]=np.array([53.,108.,186.])*(1.22-(i-16)*.043)
titles9=titles+tuple('整车 · '+x for x in titles[1:])
def style(im):return ImageDraw.Draw(im)
def rawview(role,direction,srcpal=False):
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
        all_ok=ok1[:,None]&ok0[None,:]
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
        rgba[hit,:3]=((palette if srcpal else team_pal)[colors[hit]]*fac).astype('B')
        rgba[hit,3]=255;out[rect]=rgba
        front[rect]=np.where(hit,z,old)
    return Image.fromarray(out)
def compare(role,d,tag="ortho"):
    raw=rawview(role,d);other=Image.open(T/f'{tag}_{role}{d}.png').convert('RGBA')
    vxl=np.asarray(raw)[:,:,3]>127;model=np.asarray(other)[:,:,3]>127
    rgba=np.zeros((vxl.shape[0],vxl.shape[1],4),'B')
    rgba[vxl&model]=(116,143,158,255);rgba[vxl&~model]=(245,164,76,255);rgba[~vxl&model]=(101,217,200,255)
    frac=100*(vxl&model).sum()/(vxl|model).sum()
    dif=Image.fromarray(rgba)
    return (raw,other,dif),frac
def tx(draw,p,t,size=36,color=LETTER,b=0,anchor='la'):
    draw.text(p,t,font=font(size,b),fill=color,anchor=anchor)
def fit(canvas,pic,box,sharp=False,center=True):
    x,y,w,h=box
    ar=min(w/pic.width,h/pic.height);sz=(int(ar*pic.width),int(ar*pic.height))
    q=pic.resize(sz,Image.Resampling.NEAREST if sharp else Image.Resampling.LANCZOS)
    canvas.paste(q,(x+(w-q.width)//2,y+(h-q.height)//2),q if q.mode=='RGBA'else None)


def sourcepage(k):
    role=SCANS[k]
    a=Image.new('RGB',(2690,1600),BG);d=style(a)
    tx(d,(72,43),'NEX    /    VXL WORKSHOP     +     FV  01       /       '+str(k+1).zfill(2)+'    /    09',32,HI,2)
    tx(d,(68,106),'原件三视图    /    '+titles9[k],59,LETTER,1)
    tx(d,(2614,141),'原始索引    ·    unittem.pal    ·    HVA 01',31,MUTE,1,'ra')
    labels=['侧面   +Y','正面   +X','俯视   +Z']
    for j in range(3):
        x=72+j*856
        for n in [0,1]:
            y=234+n*607
            d.rectangle((x,y,x+833,y+584),fill=PANEL)
            tx(d,(x+27,y+21),labels[j] if not n else '所属色映射   /   蓝',29,MUTE if n else LETTER,1)
            pic=rawview(role,j,n==0)
            img=pic.copy()
            gd=ImageDraw.Draw(img)
            A,p,span=layout(role,j)
            def uv(c):return tuple((np.array([750,540])+((np.array(c)-p)@A)[:2]*np.array([1,-1])*1500/span).astype('i'))
            if 0 in select(role):
                ground=uv([0,0,-.057])[1]
                if j!=2:gd.line((0,ground,1500,ground),fill=(149,196,201,200),width=3)
            q,r=uv([0.,0.,17.58]);gd.line((q-20,r,q+20,r),fill=HI,width=4);gd.line((q,r-20,q,r+20),fill=HI,width=4)
            fit(a,img,(x+10,y+61,814,517),True)
    tx(d,(73,1470),'同一单位坐标。车头朝左，橙色十字为共用座圈的装配参考点，横线为车轮接地点。',31,MUTE)
    tx(d,(73,1524),'上排保留色盘原色。下排仅将索引 16–31 映射为所属色，固定灰蓝色不变。',31,LETTER)
    (D/'Source').mkdir(exist_ok=True);a.save(D/'Source'/('FV_'+role+'.png'))
if __name__=='__main__' and 'source' in sys.argv:
    for k in range(9):sourcepage(k)


def score(tag,roles0=SCANS):
    thumb=Image.new('RGB',(1026,201*len(roles0)),BG)
    stats={}
    for k,role in enumerate(roles0):
        row=[]
        for j in range(3):
            pics,val=compare(role,j,tag)
            assert not (np.asarray(pics[1])[[0,-1],:,3].any() or np.asarray(pics[1])[:,[0,-1],3].any()),role
            row.append(round(float(val),3))
            fit(thumb,pics[2],(j*342,k*201,342,201))
        stats[role]=row
        print(role,row)
    thumb.save(T/(tag+'_score.png'))
    dump(B/(tag+'_score.json'),stats)
if __name__=='__main__' and 'check' in sys.argv:score(sys.argv[-1])

COLS=[2,3,5,7,9,4,6,8,10]
NOTES=[
    '车轮改用圆胎和独立轮毂，前轮保留转向间隙。车鼻增加拖环，两侧补齐轮眉和后视镜。',
    '保留原件里两组方形发射舱。将端面分成八个圆形管口，转架与座圈之间留出俯仰间隙。',
    '按轴心重建圆管、开孔护筒与防尘罩。两侧的阶梯轮廓改为连续分片的锥形装甲。',
    '臂根留出销轴和转动间隙。上下爪分别绕轴，指尖保留开口，肘部和夹口的侧视差异最大。',
    '保留低矮圆顶与纵向凸带。穹顶以连续曲面表达，四周增加固定座、格栅和光学窗口。',
    '观察两组发射舱的侧面倾角、炮座高度与轮轴位置。上装拆下后可单独核对车体。',
    '炮管伸出长度和炮塔高度分别检查。轮胎、镜架与枪口护筒都参与成品轮廓统计。',
    '俯视时底盘会遮住维修臂的轮廓差异。请结合第 04 张的独立上装检查夹爪和铰座。',
    '俯视时圆顶投影落在车体内部。请结合第 05 张检查圆顶边缘和外置设备的改动。']
def read_angles():
    def sweep(folder):
        z=np.loadtxt(B/folder/'FV.csv',delimiter=',',skiprows=1)
        assert z.shape==(32221,11) and (z[[90,0,-1],:2]==[[90,0],[0,0],[0,90]]).all()
        assert np.isfinite(z).all() and np.max(z[:,2:])<=100
        return z
    a,b=map(sweep,('master','full'));assert np.array_equal(a[:,:2],b[:,:2])
    return a,b
def comparison(k,scans):
    role=SCANS[k];col=COLS[k]
    a=Image.new('RGB',(3440,2160),BG);d=style(a)
    tx(d,(72,38),'NEX    /    VXL WORKSHOP     +     FV  01        /        '+str(k+1).zfill(2)+'    /    09',33,HI,2)
    tx(d,(69,97),'轮廓复核    /    '+titles9[k],58,LETTER,1)
    for j,(name,color) in enumerate([('轮廓重合','#748f9e'),('仅原件','#f5a44c'),('仅成品','#65d9c8')]):
        x=2534+290*j
        d.rectangle((x,71,x+38,109),fill=color)
        tx(d,(x+56,64),name,34,LETTER,1)
    tx(d,(3362,134),'32,221 个方向    /    成品平均 %.2f%%    ·    最低 %.2f%%'%(scans[1][:,col].mean(),scans[1][:,col].min()),30,MUTE,0,'ra')
    d.line((70,212,3366,212),LINE,2)
    for j,t in enumerate(['01     VXL  原件  ·  蓝色映射','02     主体  ·  素模','03     成品  ·  炭黑涂装','04     成品与原件差异']):
        tx(d,(436+j*736,251),t,35,LETTER,1)
    labels=['侧面','正面','俯视']
    for j,rr in enumerate((90,0,-1)):
        y=325+j*543
        d.rectangle((72,y,377,y+523),fill=PANEL)
        tx(d,(107,y+40),['+Y','+X','+Z'][j],38,HI,2)
        tx(d,(103,y+103),labels[j],56,LETTER,1)
        for n,(src,txt) in enumerate(zip(scans,('主体','成品'))):
            tx(d,(105,y+267+n*101),txt,30,MUTE,0)
            tx(d,(104,y+303+n*101),'%.2f%%'%src[rr,col],49,[LETTER,MINT][n],2)
        (raw,rendered,diff),frac=compare(role,j)
        basic=Image.open(T/f'main_{role}{j}.png').convert('RGBA')
        assert abs(frac-scans[1][rr,col])<.65,(role,j,frac,scans[1][rr,col])
        box=np.array([pic.getchannel('A').getbbox() for pic in (diff,basic,rendered,raw)])
        bounds=tuple(box[:,:2].min(0)-9)+tuple(box[:,2:].max(0)+9)
        for ii,pic in enumerate((raw,basic,rendered,diff)):
            x=412+736*ii
            d.rectangle((x,y,x+716,y+523),fill=['#283139','#212c34','#222b31','#1b2329'][ii])
            fit(a,pic.crop(bounds),(x+26,y+20,664,483),ii==0)
    tx(d,(73,1977),NOTES[k],36,LETTER,1)
    tx(d,(73,2051),'每行共用相机和比例。数据为二值轮廓交并比，按每模型单位 32 像素独立采样。细小配件允许超出原件轮廓。',32,MUTE)
    path=D/'Audit'/('Views_'+role+'.png');path.parent.mkdir(exist_ok=True);a.save(path)
    print(path,flush=True)
def overview():
    a=Image.new('RGB',(3104,2624),BG);d=style(a)
    tx(d,(62,42),'FV     /     01      +      NEX     /     VXL WORKSHOP',33,HI,2)
    tx(d,(61,93),'多功能步兵车',73,LETTER,1)
    tx(d,(3041,102),'六轮底盘    /    四种上装',44,LETTER,1,'ra')
    tx(d,(3041,166),'ORIGINAL    IFV      +      CHARCOAL    SERIES',29,MUTE,2,'ra')
    for i,tag in enumerate(('FVTUR','FVTUR1','FVTUR2','FVTUR3')):
        x=64+(i%2)*1502;y=257+(i//2)*1179
        with Image.open(D/('IFV_%02d.png'%i))as im:
            p=im.convert('RGB').resize((1472,1104),Image.Resampling.LANCZOS)
            a.paste(p,(x,y))
        d.rectangle((x,y,x+80,y+72),fill=HI)
        tx(d,(x+40,y+36),'%02d'%i,42,BG,2,'mm')
        tx(d,(x+6,y+1111),titles[i+1],34,LETTER,1)
        tx(d,(x+1469,y+1114),tag,31,MUTE,2,'ra')
    a.save(D/'IFV_Overview.png')
if __name__=='__main__' and 'boards' in sys.argv:
    scans=read_angles()
    for j in range(9):comparison(j,scans)
    overview()
