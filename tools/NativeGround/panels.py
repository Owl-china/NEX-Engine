"""BC7 encoder for the color buffers emitted by the NativeGround panels command."""
import sys,os,json,time
from pathlib import Path
from concurrent.futures import ProcessPoolExecutor
import ispc_texcomp as bc
from compress import dds

def encode(task):
    index,panel,root,work=task
    width=panel['PaddedWidth']
    height=panel['PaddedHeight']
    levels=panel['Levels']
    target=(root/panel['File']).with_suffix('.dds')
    if target.exists():raise FileExistsError(target)
    settings=bc.BC7EncSettings.from_profile('basic' if levels>1 else 'slow')
    packed=[]
    with (work/f'{index:03d}.rgba').open('rb') as f:
        for i in range(levels):
            w,h=width>>i,height>>i
            buf=f.read(w*h*4)
            assert len(buf)==w*h*4 and not(w%4 or h%4)
            blocks=bc.compress_blocks_bc7(bc.RGBASurface(buf,w,h),settings)
            assert len(blocks)==w*h
            packed.append(blocks)
        assert not f.read(1)
    data=dds(width,height,b''.join(packed),mips=levels)
    with target.open('xb') as f:f.write(data)
    return len(data)

if __name__=='__main__':
    game,work=map(Path,sys.argv[1:3])
    files=json.loads((work/'panels.json').read_text(encoding='utf8'))
    start=time.perf_counter()
    with ProcessPoolExecutor(max_workers=min(5,os.cpu_count() or 2)) as p:
        total=0
        for i,size in enumerate(p.map(encode,[(i,panel,game,work) for i,panel in enumerate(files)]),1):
            total+=size
            if i%5==0:print(i,len(files),total,round(time.perf_counter()-start,1),flush=True)
        print('total',len(files),total,flush=True)
