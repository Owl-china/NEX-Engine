# Spatially sampled PBR maps with wear tied to height, handling and exposed edges.
from config import *
from PIL import Image, ImageDraw, ImageFont
from PIL import ImageFilter
from pathlib import Path
import numpy as np,pickle,time,sys
np.seterr(invalid='raise',divide='raise',over='raise')
def sat(a):return np.clip(a,0,1)
def smooth(a):
    a=sat(a);return a*a*(3.-2.*a)
def cv(a):return np.clip(a+.5,0,255).astype('uint8')
def bake_maps(part,make_block,stencils,tags,cutout):
    start=time.time()
    dest=out/'Textures';dest.mkdir(parents=True,exist_ok=True)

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
        if text==cutout:
            hh=im.height;ww=im.width
            d.rectangle((ww*.225,0,ww*.252,hh),0)
            d.rectangle((ww*.72,hh*.56,ww,hh*.61),0)
        return np.asarray(im.filter(ImageFilter.GaussianBlur(1.2)))
    inks={i:label(i) for i in stencils}
    plane=np.zeros((N,N),np.int32)
    edge=Image.new('L',(N,N),0);ed=ImageDraw.Draw(edge)
    scr=Image.new('L',(N,N),0);draw=ImageDraw.Draw(scr)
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
    grid=rng.normal(0,1,(1024,1024)).astype('f')
    def vn(x,y):
        a=np.floor(x);b=np.floor(y);dx=smooth(x-a);dy=smooth(y-b)
        a=a.astype(np.int32)&1023;b=b.astype(np.int32)&1023;c=(a+1)&1023;d=(b+1)&1023
        return (grid[b,a]*(1-dx)+grid[b,c]*dx)*(1-dy)+(grid[d,a]*(1-dx)+grid[d,c]*dx)*dy
    block=make_block(N,part,lut,plane,aos,aowide,edg,scr,fine,mid,broad,fleck,vn,colors,inks,base,orm,emis,mask,heightmap)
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
