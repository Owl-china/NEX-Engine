"""Bake the V3 directional atlas library for the Beta wildlife renderer."""
import sys,json,math,struct,gzip
from pathlib import Path
from PIL import Image
import ispc_texcomp as bc
# Positive sizes are heights above the pivot. Negative sizes are total lengths.
# The visible standing GI sprite measures 26..31px at Zoom=1.
# size, group, weight, walking speed, escape speed
profile={
1:(10,3,5,.55,2.63),2:(23,5,5,.74,3.28),3:(31,3,3,.78,3.3),4:(16,4,4,.61,2.5),5:(7,3,3,.36,1.43),
6:(17,4,3,.74,3.1),7:(24,2,2,.52,2.43),8:(8.5,4,4,.47,1.78),9:(34,5,4,1.01,4.13),10:(32,5,3,.66,2.8),
11:(25,6,4,.91,4.15),12:(39,4,5,.74,2.85),13:(7.2,3,4,.49,2.35),14:(-11,3,4,.26,1.29),15:(-6.5,2,3,.18,.87),
17:(9,3,5,.57,2.45),18:(8.2,4,5,.45,1.76),19:(35,6,5,.85,3.48),20:(26,2,2,.59,2.72),21:(-12,5,3,.42,1.51),
22:(-5.6,4,3,.21,.92),24:(-22,3,3,.61,2.16),25:(-24,3,3,.53,2.05)}
# Relative to the original clip and travel clocks. Keep the source frames and stride lengths unchanged.
motion_rate={'SikaDoe': 0.9, 'SikaStag': 0.87, 'WildBoar': 0.84, 'BrownBear': 0.75, 'WildHorse': 0.84, 'Bison': 0.7, 'Antelope': 0.92, 'BactrianCamel': 0.72, 'Reindeer': 0.82, 'PolarBear': 0.72}
root=Path(sys.argv[1]).resolve()
out=Path(__file__).resolve().parents[2]/'Nex.Game/Assets/Wildlife'
out.mkdir(exist_ok=True,parents=True)
def shadow_strength():
    # Local base then Beta overrides, as in Ra2Game.LoadRules. The files may repeat sections.
    rules=Path(__file__).resolve().parents[2]/'rules'
    value=345
    for name in ('rulesmd.ini','rulesmd.beta.ini'):
        path=rules/name
        if not path.is_file():continue
        active=False
        for line in path.read_text(encoding='utf-8-sig').splitlines():
            line=line.partition(';')[0].strip()
            if line.startswith('['):
                active=line.lower()=='[wildlifeshadows]'
            elif active:
                key,_,text=line.partition('=')
                if key.strip().lower()=='strengthpct':
                    try:value=max(0,min(350,int(text)))
                    except ValueError:pass
    return value/100

# Only scale the original shadow mask. Opaque bodies are 255 before resampling.
strength=shadow_strength()
def shadow_lut(gain,cap):
    return [min(255,round(strength*min(cap,round(gain*a)))) for a in range(255)]+[255]
ground_lut=shadow_lut(.7,132)
shore_fall_lut=shadow_lut(.26,55)
def shadow_ink(lut):
    # Beyond the former range, darken toward the neutral, opaque SHP shadow.
    # Use original coverage to exclude fur/feet even when the new shadow reaches 255.
    if strength<=1.5:return None
    return [round(255*(a-a*1.5/strength)/(255-a*1.5/strength)) for a in lut[:255]]+[0]
ground_ink=shadow_ink(ground_lut)
shore_fall_ink=shadow_ink(shore_fall_lut)
def align(x):return (x+3)&~3
def read(f):return json.loads(f.read_text(encoding='utf-8-sig'))
def pack(tiles,count,factor,path):
    width=1024
    x=y=shelf=0
    index=[None]*count
    for rh,rw,i,l,t,im,dup in sorted(tiles,reverse=True):
        if x+rw>width:x=0;y+=shelf;shelf=0
        index[i]=(x+2,y+2,*im.size,l,t)
        if dup:index[i+1]=index[i]
        shelf=max(shelf,rh);x+=rw
    height=y+shelf
    assert height<=8192 and all(index)
    atlas=Image.new('RGBA',(width,height))
    for _,_,i,_,_,im,_ in tiles:atlas.paste(im,index[i][:2])
    data=bc.compress_blocks_bc7(bc.RGBASurface(atlas.tobytes(),width,height),bc.BC7EncSettings.from_profile('alpha_basic'))
    with path.open('wb') as f:
        f.write(struct.pack('<4siiif',b'NXA1',width,height,count,factor))
        for r in index:f.write(struct.pack('<6H',*r))
        f.write(struct.pack('<4s31I5I',b'DDS ',124,0x81007,height,width,width*height,0,1,*([0]*11),32,4,int.from_bytes(b'DX10','little'),*([0]*5),0x1000,0,0,0,0,98,3,0,1,1))
        f.write(data)
def bake(d):
    i=int(d[:2]);name=d[3:]
    m=read(root/d/'index.json');clips=m['clips']
    assert i in profile and all(c['tag']!='Leap' for c in clips)
    side=Image.open(root/d/'0.png').crop((0,0,144,128))
    l,t,r,b=side.getchannel('A').point(lambda x:255 if x>=217 else 0).getbbox()
    target,group,weight,walk,sprint=profile[i]
    # Fit 144x128 around the existing (26,25.75) world-space origin.
    ratio=42/144
    scale=round(abs(target)/((87.552-t if target>0 else r-l)*ratio),5)
    px=m['unit']*ratio*scale
    stride=sum(c['count'] for c in clips)
    medium='Water' if i in (21,25) else 'Shore' if i in (22,24) else 'Land'
    entry=dict(Atlas=name,Name=m['name'],Zone=[1,1,0,2,1][m['biome']],Group=group,Weight=weight,Walk=walk,Sprint=sprint,Scale=scale,Habitat=medium,Height=round((87.552-t)*ratio*scale,2))
    if name in motion_rate:entry['MotionRate']=motion_rate[name]
    entry['Clips']=[dict(Tag=c['tag'],Count=c['count'],Seconds=c['seconds'],Stride=round(c['distance']*px/math.sqrt(1800),5)) for c in clips]
    for page in range(-1,4):
        far=page==-1
        factor=1.5 if far else min(4.25,max(1.75,round(3.25*scale*4)/4))
        tiles=[];directions=8 if far else 2
        for j in range(directions):
            face=j if far else 2*page+j
            sheet=Image.open(root/d/f'{face}.png')
            for c in clips:
                n=c['count']
                for h in range(n):
                    # Share frames only within a clip. Keep the actual final pose.
                    if far and h%2 and h<n-1:continue
                    f=c['start']+h
                    x=(f%12)*144;y=(f//12)*128
                    raw=root.parent/d/'data'/f'a{face}-{f}.raw.gz'
                    wet=medium=='Water' or c['tag']=='Swim'
                    if raw.is_file():
                        # Source bodies are opaque. Separate them from shadows BEFORE filtering
                        # for either LOD so feet, whiskers and thin legs keep their coverage.
                        tile=Image.frombytes('RGBA',(288,256),gzip.decompress(raw.read_bytes()))
                        if wet:
                            lut=[0]*255+[212 if i==25 else 255]
                        else:
                            # Shore falls can finish in water. Keep only a faint contact there.
                            shoreFall=medium=='Shore' and c['tag']=='Fall'
                            lut=shore_fall_lut if shoreFall else ground_lut
                        alpha=tile.getchannel('A')
                        if not wet:
                            ink=shore_fall_ink if shoreFall else ground_ink
                            if ink is not None:tile.paste((0,0,0,0),(0,0,*tile.size),alpha.point(ink))
                        tile.putalpha(alpha.point(lut))
                    else:
                        # Legacy libraries only have flattened, antialiased sheets.
                        tile=sheet.crop((x,y,x+144,y+128))
                        if wet:
                            tile.putalpha(tile.getchannel('A').point(lambda a:0 if a<159 else (round(.83*a) if i==25 else a)))
                    tile=tile.resize((round(42*factor),round(128*ratio*factor)),Image.Resampling.LANCZOS)
                    l,t,r,b=tile.getchannel('A').point(lambda a:255 if a>=7 else 0).getbbox()
                    left=l+round(5*factor);top=t+round((25.75-87.552*ratio)*factor)
                    assert left+r-l<=52*factor and top+b-t<=44*factor
                    tiles.append((align(b-t+4),align(r-l+4),stride*j+f,left,top,tile.crop((l,t,r,b)),far and h+1<n-1))
        pack(tiles,directions*stride,factor,out/(name+('.far' if far else '.near'+str(page))+'.nxa'))
    return entry
if __name__=='__main__':
    import concurrent.futures
    names=[r['dir']for r in read(root/'catalog.json') if int(r['dir'][:2]) in profile]
    def job(d):
        if '--wait' in sys.argv:
            import time
            for _ in range(1200):
                if (root.parent/d/'qa.jpg').exists() and (root/d/'7.png').exists():break
                time.sleep(1)
        e=bake(d)
        print(d,e['Scale'],e['Height'],flush=True)
        return e
    order=sorted(names,key=lambda d:((not (root/d/'7.png').exists()),-int(d[:2]) if int(d[:2])!=1 else 99)) if '--wait' in sys.argv else names
    # Jobs are scheduled in render order while preparing the development build.
    if '--wait' in sys.argv:order=sorted(names,key=lambda d:[9,14,15,22,24,2,3,4,5,6,7,8,10,11,12,13,17,18,19,20,21,25,1].index(int(d[:2])))
    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:entries=dict(zip(order,pool.map(job,order)))
    (out/'species.json').write_text(json.dumps([entries[d] for d in names],ensure_ascii=False,indent=2),encoding='utf8')

