from pathlib import Path
from argparse import ArgumentParser
import hashlib, json, struct, math
from collections import deque
import numpy as np

DIRECTIONS = ['+X', '+Y', '+Z', '-X', '-Y', '-Z']
KEYS = ['solid', 'exterior', 'buried'] + DIRECTIONS
def check(ok, why):
    if not ok:
        raise ValueError(why)

def name(raw):
    return raw.partition(b'\0')[0].decode('ascii',errors='replace')

def readsections(path):
    check(802 <= path.stat().st_size <= 256*1024**2, 'Unexpected VXL length')
    raw=path.read_bytes()
    sig,n_pal,ns,nt,size,lo,hi=struct.unpack_from('<16s4I2B',raw)
    base=802+28*ns
    footer=base+size
    check(name(sig)=='Voxel Animation' and n_pal==1 and 0<ns==nt<=4096 and footer+92*nt==len(raw),
          'Requires standard VXL, a single palette and matching section headers/tails')
    body=memoryview(raw)[base:footer]
    for sec in range(ns):
        part,idx,*_=struct.unpack_from('<16s3I',raw,802+sec*28)
        so,eo,data,scale,*info=struct.unpack_from('<3I19f4B',raw,footer+92*sec)
        x,y,z,norm=info[18:]
        n=x*y
        check(n*z>0 and so+n*4<=eo and eo+n*4<=data<=size and all(map(math.isfinite,[scale]+info)),
              'Invalid section or tables')
        grid=np.full((x,y,z),-1,dtype=np.int16)
        for i in range(n):
            start=struct.unpack_from('<i',body,so+i*4)[0]
            end=struct.unpack_from('<i',body,eo+i*4)[0]
            if start==end==-1:
                continue
            check(0<=start<=end<size-data, 'Invalid span address')
            k=0
            at=data+start
            until=data+end+1
            while at<until:
                check(at+3<=until, 'Truncated run')
                skip,count=body[at:at+2]
                k+=skip
                last=at+2+count*2
                check(last<until and k+count<=z and count==body[last] and count+skip>0, 'Invalid run length')
                if count:
                    grid[i%x,i//x,k:k+count]=list(body[at+2:last:2])
                k+=count
                at=last+1
            check(k==z and at==until, 'Invalid column height')
        yield dict(file=path.name,sha256=hashlib.sha256(raw).hexdigest(),section=sec,name=name(part),id=idx,
                   grid=[x,y,z],remap_hint=[lo,hi],raw_scale=scale,transform=info[:12],
                   min_xyz=info[12:15],max_xyz=info[15:18],normal_mode=norm),grid
