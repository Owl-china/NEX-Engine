"""Bake a 32x40, direction-major NEX sprite sheet. Requires Pillow and ispc_texcomp 1.0.1."""
import struct, sys
from pathlib import Path
from PIL import Image
import ispc_texcomp as bc

def align(n):
    return (n+3)&~3

def bake(source, factor, out, start, count):
    # 52x44 world pixels, pivot (26,25.75). All rectangles start at a BC block boundary.
    w,h=int(52*factor),int(44*factor)
    tiles=[]
    for i in range(start,start+count):
        if factor<2 and i%2: continue  # all clips have even lengths
        x,y=i%32*312,i//32*264
        tile=source.crop((x,y,x+312,y+264)).resize((w,h),Image.Resampling.LANCZOS)
        l,t,r,b=tile.getchannel('A').point(lambda a:255 if a>=7 else 0).getbbox()
        tile=tile.crop((l,t,r,b))
        tiles.append((align(b-t+4),align(r-l+4),i-start,l,t,tile))
    width=1024
    x=y=shelf=0
    index=[None]*count
    for rh,rw,i,l,t,tile in sorted(tiles,reverse=True):
        if x+rw>width:
            y+=shelf
            x=shelf=0
        index[i]=(x+2,y+2,*tile.size,l,t)
        shelf=max(shelf,rh)
        if factor<2:index[i+1]=index[i]  # reuse the rectangle of the preceding pose
        x+=rw
    height=y+shelf
    atlas=Image.new('RGBA',(width,height))
    for _,_,i,_,_,tile in tiles:
        atlas.paste(tile,index[i][:2])
    raw=bc.compress_blocks_bc7(bc.RGBASurface(atlas.tobytes(),width,height),bc.BC7EncSettings.from_profile('alpha_basic'))
    assert len(raw)==width*height
    with out.open('wb') as f:
        f.write(struct.pack('<4siiif',b'NXA1',width,height,count,factor))
        for row in index: f.write(struct.pack('<6H',*row))
        f.write(struct.pack('<4s31I5I', b'DDS ',124,0x81007,height,width,width*height,0,1,*([0]*11),
                            32,4,int.from_bytes(b'DX10','little'),*([0]*5),0x1000,0,0,0,0,98,3,0,1,1))
        f.write(raw)
    print(out.name, width,height,len(raw)/1048576,'MiB')

if __name__=='__main__':
    folder=Path(__file__).resolve().parent
    path=Path(sys.argv[1]) if len(sys.argv)>1 else folder/'RedFox.png'
    out=folder.parent.parent/'Nex.Game'/'Assets'/'Wildlife'
    out.mkdir(parents=True,exist_ok=True)
    Image.MAX_IMAGE_PIXELS=9984*10560
    image=Image.open(path).convert('RGBA')
    assert image.size==(9984,10560)
    bake(image,1.5,out/(path.stem+'.far.nxa'),0,1280)
    for page in range(4):
        bake(image,3.25,out/(path.stem+f'.near{page}.nxa'),page*320,320)


