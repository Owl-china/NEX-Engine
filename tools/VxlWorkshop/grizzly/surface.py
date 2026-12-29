# Spatially sampled PBR maps with wear tied to height, handling and exposed edges.
from config import *
from PIL import Image, ImageDraw, ImageFont
from PIL import ImageFilter
from pathlib import Path
import numpy as np,pickle,time,sys
start=time.time()
dest=out/'Textures';dest.mkdir(parents=True,exist_ok=True)
part=sys.argv[-1]
N,pad,data=pickle.loads((build/(part+'.pkl')).read_bytes())
rng=np.random.default_rng(1486+ATLASES.index(part)*977)
def save(pix,s):
    path=dest/f'{part}_{s}.png'
    Image.fromarray(pix).save(path,compress_level=3)
    print(part,round(time.time()-start,1),s,path.stat().st_size,flush=True)
def label(text):
    font=ImageFont.truetype('C:/Windows/Fonts/bahnschrift.ttf',170)
    x0,y0,x1,y1=font.getbbox(text)
    im=Image.new('L',(x1-x0+6,y1-y0+6),0)
    d=ImageDraw.Draw(im)
    d.text((3-x0,3-y0),text,font=font,fill=255,stroke_width=2)
    if text=='02':
        hh=im.height;ww=im.width
        d.rectangle((ww*.225,0,ww*.252,hh),0)
        d.rectangle((ww*.72,hh*.56,ww,hh*.61),0)
    return np.asarray(im.filter(ImageFilter.GaussianBlur(1.2)))
inks={i:label(i) for i in ['06','GT-06','06 A','01','02','SERVICE','NO STEP','KEEP CLEAR','LIFT','CAUTION','34','HOT','9L','9R','06-114','24V','36','EARTH','OIL']}
plane=np.zeros((N,N),np.int32)
edge=Image.new('L',(N,N),0);ed=ImageDraw.Draw(edge)
scr=Image.new('L',(N,N),0);draw=ImageDraw.Draw(scr)
tags=['Shield | Code','Shield | Lockboxes','Shield | Bow','Prow | Glacis','Aft | Grille','Walkway | Sills','Walkway | Fore','Cooling | Twin','Shoulder | Code','Mantle | Shoulder','Insignia','Roof | Hatch','Bustle | Side','Tools | Lash','Bands | Evacuator','Tube | Thermal','RWS | Side case','Muzzle | Crown','Sights | Forward','Stores |','Truck |','Axle |','Track | Links','Wheel ','Sprocket','Idler','Boot | Canvas','Race | Gasket','Curtains','Sights | Foundation','Hatch foundation','Aft | Inner','Aft | Grille','Shield |','Band |']
lut=[[0,0,0,0,1,1,*([0.]*12)]]
for ind,((x,y,dx,dy),(m,width,height,lines),name,dens,(o,u,v,n)) in enumerate(data):
    assert not np.any(plane[y:y+dy,x:x+dx])
    plane[y:y+dy,x:x+dx]=ind+1
    kind=next((i for i,t in enumerate(tags,1) if t in name),0)
    lut.append([m,kind,x+pad,y+pad,1/dens,rng.uniform(.917,1.066),*o,*u,*v,*n])
    for (x1,y1),(x2,y2),strength in lines:
        if strength>.05:
            ed.line((round(x+pad+x1*dens),round(y+pad+y1*dens),round(x+pad+x2*dens),round(y+pad+y2*dens)),int(min(255,75+205*strength)),width=2 if min(dx,dy)>33 else 1)
    if width*height>4:
        for j in range(min(65,int(width*height*.438))):
            xx=rng.uniform(x+pad,x+dx-pad);yy=rng.uniform(y+pad,y+dy-pad)
            length=(.031+min(1.72,rng.exponential(.347)))*dens
            ang=rng.uniform(-.38,.38) if rng.random()<.75 else rng.uniform(0,3.14)
            endx=np.clip(xx+length*np.cos(ang),x,x+dx-1);endy=np.clip(yy+length*np.sin(ang),y,y+dy-1)
            draw.line((xx,yy,endx,endy),int(rng.uniform(80,250)),1)
lut=np.asarray(lut,np.float32)
edg=np.asarray(edge.filter(ImageFilter.GaussianBlur(.54)))
aoraw=Image.open(tmp/(part+'_ao.png')).getchannel(0)
aos=np.asarray(aoraw.filter(ImageFilter.GaussianBlur(.56)))
aowide=np.asarray(aoraw.filter(ImageFilter.GaussianBlur(2.3)))
scr=np.asarray(scr)
def fnoise(scale):
    size=int(N/scale)
    return np.asarray(Image.fromarray(np.clip(rng.normal(126,43,(size,size)),0,255).astype('uint8')).resize((N,N),Image.Resampling.BICUBIC))
fine=fnoise(1); mid=fnoise(3.6);broad=fnoise(15);fleck=fnoise(1.5)

# sRGB reflectance. Index ramps are compressed to keep light-dependent shading out of the paint.
from colors import colors,allied
seen={t[1][0] for t in data}
assert all(sum(colors[k])>0 for k in seen)
base=np.zeros((N,N,3),np.uint8);orm=np.empty_like(base);emis=np.zeros_like(base)
heightmap=np.zeros((N,N),np.float32);mask=np.zeros((N,N),np.uint8)
def sat(a):return np.clip(a,0,1)
def smooth(a):
    a=sat(a);return a*a*(3.-2.*a)
def cv(a):return np.clip(a+.5,0,255).astype('uint8')
grid=rng.normal(0,1,(1024,1024)).astype('f')
def vn(x,y):
    a=np.floor(x);b=np.floor(y);dx=smooth(x-a);dy=smooth(y-b)
    a=a.astype(np.int32)&1023;b=b.astype(np.int32)&1023;c=(a+1)&1023;d=(b+1)&1023
    return (grid[b,a]*(1-dx)+grid[b,c]*dx)*(1-dy)+(grid[d,a]*(1-dx)+grid[d,c]*dx)*dy
def block(start):
    sl=slice(start,start+256)
    idx=plane[sl];rec=lut[idx]
    def L(i):return rec[:,:,i]
    I=L(0).astype('uint8');K=L(1).astype('uint8')
    ux=(np.arange(N,dtype='f')[None,:]-L(2))*L(4);vy=(np.arange(start,start+256,dtype='f')[:,None]-L(3))*L(4)
    x,y,z=[L(k)+ux*L(k+3)+vy*L(k+6) for k in (6,7,8)]
    nx,ny,nz=L(15),L(16),L(17)
    a=aos[sl].astype('f')/255;aw=aowide[sl].astype('f')/255
    smoothao=sat(a*.75+aw*.25)
    e=edg[sl].astype('f')/255
    scratches=scr[sl].astype('f')/255
    micro,med,macro,rn=[(b[sl].astype('f')-126)/43 for b in [fine,mid,broad,fleck]]
    wb=vn(.184*x+.063*y-.109*z,.168*y+.066*x+.215*z)
    wm=vn(1.44*x-.655*y+.618*z,1.413*y+.944*z)
    drip=vn(5.73*(x+y*.86)+.071*z,.314*z+.015*x)
    streak=vn(13.92*(x-y*.826)+.048*z,.649*z)
    team=(I==23)|(I==25)
    lens=(I==105)|(I==114)
    lamp=(I==112)|(I==113)|(I==115)|(I==116)
    clear=lens|lamp
    rubber=(I==102)|(I==58)|((I==59)&(K==29))
    textile=(I==118)|(I==121)|((K==20)&((I==119)|(I==120)))
    wood=(K==14)&(I==119)
    rolled=(I>=88)&(I<=95)
    steel=(I==100)|(I==101)|(I==103)|(I==104)|(I==54)|(I==55)|(I==57)|(I==60)|((I==94)&((K==16)|(K==18)))
    paint=team|rolled|(I==106)|(I==117)|((I==120)&(K!=20))
    tread=(K==23)|(K==24)|(K==25)|(K==26)
    anti=I==117
    interior=I==62
    fab=(K==17)|(K==20)|(K==27)
    fixed=(I>=109)&(I<=111)
    ink0=np.zeros_like(x);ink1=np.zeros_like(x)
    def stencil(target,which,U,V,w,h,ok):
        good=(abs(U)<w/2)&(abs(V)<h/2)&ok
        if not good.any():return
        t=inks[which];u=((U[good]/w+.5)*t.shape[1]).astype(int);v=((.5-V[good]/h)*t.shape[0]).astype(int)
        target[good]=t[np.clip(v,0,t.shape[0]-1),np.clip(u,0,t.shape[1]-1)]/255.
    sgn=-np.sign(y)
    facing=(ny*y>0)&(abs(ny)>.784)
    # Reverse source grid coordinates used by the assembly. Livery IDs are inferred by face, never RGB.
    role=('Hull' if part in ('Chassis','Deck','Running') else 'Turret')
    pos,step=frames[role]
    u=(x-pos[0])/step[0];v=(y-pos[1])/step[1];w=(z-pos[2])/step[2]
    if part=='Chassis':
        ok=facing&(K==1)&(I==23)&(abs(v-15.)>13.934)
        stencil(ink0,'06',(u-25.664)*sgn,w-7.611,1.897,1.407,ok)
        ink0*=1-smooth((.056-np.abs(w-7.564))*.98*L(4)**-1)
        stencil(ink1,'24V',(u-8.742)*sgn,w-7.286,.941,.301,facing&(K==2))
        stencil(ink0,'OIL',(u-13.194)*sgn,w-7.273,.718,.291,facing&(K==2))
        stencil(ink0,'GT-06',(u-30.994)*sgn,w-8.381,1.634,.377,facing&(K==3)&(I==90))
        stencil(ink0,'06-114',15.-v,w-5.953,2.545,.351,(nx>.92)&(I==92))
    if part=='Deck':
        stencil(ink0,'LIFT',(u-25.56)*sgn,12.96-abs(v-15),1.837,.457,(nz>.94)&(K==9)&team)
        stencil(ink1,'NO STEP',(u-15.46)*sgn,11.334-abs(v-15),2.117,.414,(nz>.907)&(K==6)&anti)
        stencil(ink0,'SERVICE',(u-30.409)*sgn,9.019-abs(v-15),2.422,.357,(nz>.857)&(K==7)&anti)
        stencil(ink0,'06-114',v-15,w-5.971,2.612,.365,(nx>.9)&(K==4)&(I==92))
        stencil(ink1,'KEEP CLEAR',15.-v,w-9.659,3.917,.283,(nx<-.91)&(K==5)&team)
        stencil(ink0,'06',v-15,39.11-u,1.022,.719,(nz>.74)&(K==4)&team)
        # Extra diagonal grip markings at the upper side corners of the front apron.
        ok=(K==4)&(I==91)&(nx>.469)&(u>38.255)&(abs(v-15)>12.14)&(z>7.537)
        q0=smooth(.5+.29*np.sin((w+.211*v)*10.754))
        ink1[ok]=np.maximum(ink1[ok],.43*q0[ok])
    if part=='Turret':
        stencil(ink0,'06 A',(u-12.557)*sgn,3.615-abs(v-7.5),1.138,.394,(nz>.87)&(K==12)&(I==90))
        stencil(ink0,'06-114',(u-7.94)*sgn,w-1.111,1.562,.207,facing&(K==11)&team)
        stencil(ink1,'LIFT',(u-17.518)*sgn,w-3.153,.82,.268,(K==10)&facing&(I==91))
    if part=='Systems':
        stencil(ink0,'GT-06',(x-22.693)*sgn,z-12.968,1.182,.238,(K==16)&facing&(I==93))
        stencil(ink1,'34',(x-.391)*sgn,z-16.83,.653,.317,(K==17)&facing&(I==106))
        stencil(ink1,'HOT',(x-22.671)*sgn,z-13.357,.667,.181,(K==16)&facing&(I==93))
    # Surface wear in world coordinates. No scene illumination is baked into the paint.
    vertical=1-np.abs(nz);up=sat(nz);cavity=sat(1.-smoothao)
    lower=smooth((6.79-z+wb*.744+wm*.407)/6.93)
    sub=smooth((3.-z+wb*.613+.131*rn)/2.87)
    scuff=smooth(.56+.277*wm+.41*med+.174*macro+.194*micro)
    run=sat(.34+.59*drip+.386*streak+.149*rn)*vertical
    crust=smooth((.27*macro+.36*med+.196*micro+.203*wm+.289*wb+.172*rn-.15)*1.427)
    edge=e*sat(.796+.517*med+.416*macro+.512*rn+.175*wb)
    hard=.907+tread*.358+steel*.096
    touch=sat(.281*wm+.17*micro+.086*wb+.354*macro+.491*e+.086*rn-.14)
    pepper=smooth((.335*med+.338*micro+.251*macro+.21*wm-.903)*4.353)
    wet=smooth(.36+.49*wm+.224*wb+.128*rn+.184*macro)
    chips=sat((edge-.229)*1.75*hard+scratches*.777+sat((micro+wm*.434-2.153)*2.19)*.488)
    chips=sat(chips*1.21+sat((e-.41)*1.278)*.165)
    spot=smooth((.48*med+.346*macro+.289*rn+.54*e+.236*wm-1.361)*3.22)
    corrosion=smooth(.49*macro+.267*wm+.266*rn+.28*wb+.178*med-.207)
    polished=(.42*e+.198*sat(1.-aw)+.092*scuff)*steel
    if part=='Running':
        polished=sat(polished+sat((.485-z)*4.218)*(I==60)*.737+((K==23)&(I==100))*.291)
    machine=steel*sat(.17+e*.53+micro*.137+streak*.088)
    chips=sat(chips+polished*.399+scratches*.27+spot*.319+machine*.186)
    chips*=~(textile|rubber|clear|wood|interior)
    chips[fixed|team]*=.598
    chips[(I==59)|(I==61)]*=.226
    primer=sat((e+.043*micro+.236*macro+.227*med+.167*rn+.211*wb-.284)*1.32)*paint*(1-.696*chips)
    rust=sat(.74*corrosion+.291*crust+.234*med-.34)*(.269+.424*e+.426*cavity)*(.322+.538*tread+.171*steel)
    rust*=~(clear|textile|rubber|interior|wood)
    dust=sat((.019+.048*sat(wb+.014)+.21*lower+.104*up+.181*cavity+.073*tread)*(.642+.412*crust+.128*med+.186*macro+.266*scuff))
    dust*=1-.411*chips
    muddy=sat((lower*.74+sub*.32+e*.118+crust*.52+.102*micro+.135*macro+wm*.146-.411)*1.222)*sat(lower*1.499)
    dust[team]*=.73
    dust[clear]*=.072
    dust[interior]*=.139
    muddy[clear|interior]=0
    grease=sat((.326*wm+.213*macro+.155*rn+.193*wb-.337)*1.88)*sat(.94*cavity+.286*tread+.166*vertical+.118*steel)
    runoff=vertical*sat((.743*drip+.26*macro+.26*med+.337*wm-1.09)*1.831)*paint
    salts=smooth(.378+wb*.27+wm*.137+macro*.209+rn*.057)*paint
    if part=='Chassis':
        # Local seepage below real hinges rather than uniform painted stripes.
        for U in (2.97,5.647,7.41,10.08,11.84,14.51,16.27,18.95,28.753,33.403):
            h=7.962 if U>26 else 9.097
            dist=abs(u-U-.046*wm-.027*micro-.039*streak)
            on=smooth((h-w)/.26)*smooth((w-h+2.46+.337*wm)*1.654)
            bleed=smooth(1.-dist/(.13+.135*sat((w-h+1.942)*.75)))*on*facing
            grease=sat(grease+bleed*.746)
    # Weave and crosshatch scale are much smaller than a panel. Keep optics clean.
    weave=.53*np.cos(37.54*x+23.17*y-27.12*z)+.47*np.sin(27.62*x-38.81*y+47.281*z)
    grip=.5*np.cos(15.11*(x+y))+.5*np.sin(15.11*(x-y))
    ripple=np.sin((y+.017*wm)*46.71)*.631+np.sin((z+.004*med)*51.213)*.369
    recessed=smooth(.5+.354*np.sin(10.33*z+.094*wm)+.239*np.cos(6.977*y))
    ink=sat(ink0+ink1)*sat(.919+.082*med+.097*rn-.786*chips-.117*cavity-.268*pepper)
    # Soot around vents and muzzle, oil smudges near hubs, abraded lower belt.
    burn=np.zeros_like(x)
    if part=='Systems':burn=sat((x-30.777+.14*wm+.054*rn)*.467)
    if part=='Deck':
        burn=sat((.26*wet+.51*cavity+.17*wm)*((K==5)|((K==8)&(z>10.367))))
    if part=='Running':grease=sat(grease+.429*wet*steel*cavity)
    rough=np.full_like(x,.55)
    rough[steel]=.414;rough[I==101]=.323;rough[team]=.551;rough[rubber]=.823;rough[textile]=.896
    rough[wood]=.674;rough[fixed]=.535;rough[anti]=.73
    raw=np.full_like(x,.082)
    raw[steel]=.865;raw[rubber|textile|wood]=.006;raw[I==101]=.94
    raw[lens]=.518;raw[lamp]=.178;raw[fixed]=.074;raw[interior]=.037
    raw[I==117]=.022;raw[I==104]=.882;raw[I==111]=.333
    rough=sat(rough+.038*wm+.047*macro+.03*med+.026*micro+.081*run+.136*rust-.238*chips+.192*dust-.105*polished)
    rough=sat(rough-.291*grease-.096*machine+.093*corrosion-.117*runoff-.154*touch*paint+.049*salts+.072*weave*textile+.061*primer+.117*burn+.097*grip*anti)
    rough[lens]=.075+.024*recessed[lens]
    rough[lamp]=.14+.039*ripple[lamp]
    rough[textile]=sat(.864+.072*weave[textile]+.039*med[textile])
    rough=rough*(1-ink)+.67*ink
    metal=sat((raw+(1-raw)*chips*.938)*(1-.938*dust)*(1-.854*rust)*(1-.947*ink)*(1-.577*muddy))
    orm[sl,:,0]=cv(255*(.127+.873*(.848*a+.152*aw)**.835))
    orm[sl,:,1]=cv(255*np.maximum(rough,.077));orm[sl,:,2]=cv(255*metal)
    grain=(.961+.049*wm+.053*wb+.044*macro+.031*med+.024*micro-.057*run+.023*streak)*(.451+.549*L(5))
    grain*=1-.257*runoff-.166*corrosion-.336*grease+.127*machine+.071*weave*textile+.093*grip*anti
    grain*=1-.143*touch*salts-.185*pepper*paint+.027*up*salts-.417*burn
    grain*=1.-.122*rubber-.269*interior
    grain[lens]=.437+.319*recessed[lens]+.124*nx[lens]
    grain[paint]*=.958
    grain[lamp]=.784+.155*ripple[lamp]+.114*recessed[lamp]
    grain[wood]=.866+.077*wm[wood]+.093*vn((y[wood]+z[wood])*28.11,x[wood]*.93+.126*macro[wood])
    for ch in range(3):
        c=colors[I,ch]*grain
        c=c*(1-ink)+ink*np.where(ink1>0,[204,150,73][ch],[213,208,186][ch]).astype('f')
        c=c*(1-.56*primer)+.56*primer*([99,87,71][ch]+wm*5.74)
        c=c*(1-rust)+rust*([109,65,44][ch]+6.94*wm)
        c=c*(1-chips)+chips*([148,144,132][ch]+17*med+6*macro)
        dirt=[148,128,101][ch]+13.44*wb+8.7*med+8.17*micro
        c=c*(1-dust)+dust*dirt
        c=c*(1-muddy*.663)+muddy*.663*([91,74,53][ch]+10*wm+12*rn)
        c*=1-cavity*.256
        c+=lens*recessed*[1,8,12][ch]+lamp*recessed*[15,12,7][ch]
        c[idx==0]=25
        base[sl,:,ch]=cv(c)
        bit=emis[sl,:,ch]
        for id0,rgb in [(112,[216,199,162]),(113,[117,19,5]),(115,[128,142,141]),(116,[138,77,17])]:
            take=I==id0;bit[take]=cv(rgb[ch]*(.833+.144*ripple[take]+.099*recessed[take]))
    mask[sl]=cv(255*team*(1-ink)*(1-chips)*(1-.85*primer)*(1-rust)*(1-dust)**1.85*(1-muddy))
    h=.037*micro+.028*rn+.044*med+.014*streak-.153*scratches-.11*chips+.121*rust+.057*ink+.207*muddy+.038*crust
    h+=.043*pepper*paint-.155*pepper*touch+.024*runoff+.052*machine+.063*primer-.124*spot*paint+.066*corrosion
    h[textile]=.177*weave[textile]+.043*micro[textile]+.036*rn[textile]
    h[anti]+=.19*grip[anti]
    h[rolled]*=.916
    h[clear|interior|(idx==0)]=0
    h[lamp]=.062*ripple[lamp]
    heightmap[sl]=h
for j in range(0,N,256):block(j)
del lut,plane
save(base,'BaseColor');save(orm,'ORM');save(emis,'Emission');save(mask,'TeamMask')
for i,s in enumerate(['AO','Roughness','Metallic']):save(orm[:,:,i],s)
gx=(np.roll(heightmap,-1,axis=1)-np.roll(heightmap,1,axis=1))*.962
gy=(np.roll(heightmap,-1,axis=0)-np.roll(heightmap,1,axis=0))*.83
d=127.5/np.sqrt(1+gx**2+gy**2)
normal=np.empty_like(base);normal[:,:,0]=cv(127.5-gx*d);normal[:,:,1]=cv(127.5+gy*d);normal[:,:,2]=cv(127.5+d)
save(normal,'NormalGL')
# Pre-compose the second GLB livery with the exact same linear operation as the .blend control.
if mask.max():
    def lin(v):
        x=np.array(v,np.float32)/255
        return np.where(x<=.04045,x/12.92,((x+.055)/1.055)**2.4)
    def encoded(x):
        return cv(np.where(x<=.0031308,x*12.92,1.055*np.maximum(x,0)**(1./2.4)-.055)*255)
    ratio=lin(allied[23])/lin(colors[23])
    lut=lin(np.arange(256))
    target=base.copy()
    for j in range(3):
        target[:,:,j]=encoded(lut[base[:,:,j]]*(1.+mask.astype('f')/255*(ratio[j]-1.)))
    assert np.all(target[mask==0]==base[mask==0])
    save(target,'Blue_BaseColor')
    print('Variable pixels',np.count_nonzero(mask),np.count_nonzero(np.any(target!=base,axis=-1)),flush=True)
