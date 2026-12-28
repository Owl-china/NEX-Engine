"""Encode native RGBA 4x4 blocks from the engine's baker to a DX10 BC7_UNORM page."""
from pathlib import Path
import argparse,json,struct,time,concurrent.futures,hashlib
import ispc_texcomp as bc

def dds(w,h,blocks,mode=3,mips=1):
    assert w%4==0 and h%4==0 and len(blocks)>=w*h and len(blocks)%16==0
    assert all(blocks[::16]),"reserved BC7 mode"
    flags=0x81007|(0x20000 if mips>1 else 0)
    caps=0x1000|(0x400008 if mips>1 else 0)
    return struct.pack("<4s31I5I",b"DDS ",124,flags,h,w,w*h,0,mips,*([0]*11),
           32,4,int.from_bytes(b"DX10","little"),*([0]*5),caps,0,0,0,0,98,3,0,1,mode)+blocks

def page(work,dest,climate):
    started=time.perf_counter()
    stats=json.loads((work/(climate+'.json')).read_text(encoding='utf8'))
    w,h,n=stats['width'],stats['height'],stats['used']
    buffer=(work/(climate+'.blocks')).read_bytes()
    assert len(buffer)==64*n and 0<=w*h//16-n<w//4
    # Each input group is already in 4x4 row order. A 4-wide surface streams
    # compressed blocks in exactly that order, so no atlas resampling is needed.
    buffer+=b'\0\0\0\xff'*(w*h-16*n)
    def segment(offset):
        data=buffer[offset:offset+256*1024]
        encoded=bc.compress_blocks_bc7(bc.RGBASurface(data,4,len(data)//16),bc.BC7EncSettings.from_profile('slow'))
        assert len(encoded)*4==len(data)
        return encoded
    with concurrent.futures.ThreadPoolExecutor(5) as pool:
        compressed=b''.join(pool.map(segment,range(0,len(buffer),256*1024)))
    assert len(compressed)==w*h
    result=dds(w,h,compressed)
    dest.mkdir(exist_ok=True,parents=True)
    (dest/(climate+'.dds')).write_bytes(result)
    print(climate,w,h,len(buffer),'->',len(result),hashlib.sha256(result).hexdigest()[:12],round(time.perf_counter()-started,2),'s',flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('work',type=Path)
    parser.add_argument('dest',type=Path)
    parser.add_argument('climates',nargs='+',choices=('tem','sno','des','urb','ubn','lun'))
    args=parser.parse_args()
    for key in args.climates: page(args.work,args.dest,key)
