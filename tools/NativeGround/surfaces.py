"""Offline migration of active terrain colour sheets to standard DX10 BC7_UNORM.
Writes only new files in a separate staging folder. Uses ispc_texcomp 1.0.1, numpy and Pillow for PNG I/O.
"""
import argparse, hashlib, io, json, struct, zlib
from concurrent.futures import ProcessPoolExecutor, as_completed
from pathlib import Path
import numpy as np
from PIL import Image
import ispc_texcomp as tex

def sha(b):
    return hashlib.sha256(b).hexdigest()

def tasks(src, only):
    # Standalone basins follow Continental.OceanRegion.Installed. 29 is only a part of 9.
    for i in range(8,33):
        if i == 29:
            continue
        k = f"WeatherOcean/basin{i}"
        yield k+".rgba", k, 4096, 2048, 0, False
        yield k+".far.rgba", k+".far", 1536, 768, 0, False
        if i not in (15,16,17,18):
            yield k+".coast", k+".coast", 256, 512, 0, False
    yield "WeatherOcean/StoneGardens.rgba","WeatherOcean/StoneGardens",2048,1152,0,True
    for i in range(3):
        r = 440 if i == 0 else 300
        k = f"IceArt/berg{i}"
        yield k+".bin", k, 4*r, 5*r//2, 16, True
    for i in range(24):
        k = f"LabMountains/{i}"
        if only and only not in k and not only.startswith(k+".") and not only.startswith(k+"-"):
            continue
        data = list(map(int,(src/(k+".txt")).read_text().split()))
        rects = data[1+data[0]*4+(4 if data[0] else 0):]
        assert len(rects)==32
        for j in range(8):
            p = f"{k}-{j//2}-{j%2}"
            yield p+".png", p, *rects[j*4+2:j*4+4], 0, True
        yield k+".preview", k+".small", (rects[2]+3)//4, (rects[3]+19)//4, 0, True

    for i in range(16):
        k = f"LabMountains/ash{i}" if i<12 else f"LabMountains/{i}-lava"
        if only and only not in k+".png":
            continue
        with Image.open(src/(k+".png")) as img:
            yield k+".png", k, *img.size, 0, True

def encode(src, dst, task, profile):
    name, stem, w, h, offset, mask = task
    content = (src/name).read_bytes()
    if name.endswith(".png"):
        with Image.open(io.BytesIO(content)) as image:
            if image.size != (w,h):
                raise ValueError(name+" crop")
            raw = image.convert("RGBA").tobytes()
    else:
        if offset:
            r = w//4
            if struct.unpack_from("<4i",content)!=(w,h,r,3*r//2):
                raise ValueError(name+" ice anchor")
        raw = content[offset:]
    rgba = np.frombuffer(raw,np.uint8).reshape(h,w,4)
    padded = np.pad(rgba,((0,-h%4),(0,-w%4),(0,0)),mode="edge") if (w|h)%4 else rgba
    ph,pw,_ = padded.shape
    if mask:
        # The same 4x4 traversal as TileFootprint.Unpack(diamond:false). Never resample.
        blocks = padded.reshape(ph//4,4,pw//4,4,4).transpose(0,2,1,3,4).reshape(-1,16,4)
        keep = blocks[:,:,3].any(axis=1)
        visible = blocks[keep].copy()
        used = len(visible)
        if not used:
            raise ValueError(name+" empty")
        valid = visible[:,:,3]!=0
        # Coverage is lossless in the control stream. Spend all BC7 bits on RGB.
        # Fill invisible texels with the local block mean to avoid a dark colour endpoint.
        colors = visible[:,:,:3]
        mean = (colors*valid[:,:,None]).sum(axis=1)//valid.sum(axis=1)[:,None]
        np.copyto(colors,mean[:,None,:],where=~valid[:,:,None],casting="unsafe")
        visible[:,:,3] = 255
        pw,ph = 1024, ((used+255)//256)*4
        page = np.zeros((ph//4*256,16,4),np.uint8)
        page[:used] = visible
        padded = page.reshape(ph//4,256,4,4,4).transpose(0,2,1,3,4).reshape(ph,pw,4)
    surface = tex.RGBASurface(padded.tobytes(),pw,ph)
    encoded = tex.compress_blocks_bc7(surface,tex.BC7EncSettings.from_profile("slow" if mask else profile))
    if len(encoded)!=pw*ph or 0 in encoded[::16]:
        raise ValueError(name+" invalid BC7 block")
    header = struct.pack("<4s31I5I",b"DDS ",124,0x81007,ph,pw,pw*ph,0,1,*([0]*11),
                         32,4,int.from_bytes(b"DX10","little"),*([0]*5),0x1000,0,0,0,0,98,3,0,1,1)
    payload = header+encoded
    assert len(header)==148
    files = {stem+".dds": payload}
    if mask:
        # Empty snow pixels are a binary no-write instruction, never approximate it.
        control = struct.pack("<4sIII",b"NCV1",w,h,used)+hashlib.sha256(payload).digest()
        files[stem+".coverage"] = control+zlib.compress(rgba[:,:,3].tobytes(),9)
    # Validate every surface with an independent BC7 decoder.
    with Image.open(io.BytesIO(payload)) as image:
        if image.size != (pw,ph):
            raise ValueError(name+" invalid size")
        output = np.asarray(image.convert("RGBA"))
    if mask:
        decoded = output.reshape(ph//4,4,256,4,4).transpose(0,2,1,3,4).reshape(-1,16,4)
        shell = np.zeros_like(blocks)
        shell[keep] = decoded[:used]
        output = shell.reshape((h+3)//4,(w+3)//4,4,4,4).transpose(0,2,1,3,4).reshape((h+3)//4*4,(w+3)//4*4,4)[:h,:w]
        output[:,:,3] = np.frombuffer(zlib.decompress(files[stem+".coverage"][48:]),np.uint8).reshape(h,w)
        if not np.array_equal(output[:,:,3],rgba[:,:,3]):
            raise ValueError(name+" coverage")
    else:
        output = output[:h,:w]
    err = np.zeros(4,dtype=np.int64)
    sse, count, transparent = 0, 0, 0
    for start in range(0,h,128):
        orig = rgba[start:start+128]
        diff = np.abs(output[start:start+128].astype(np.int16)-orig)
        if mask:
            diff[:,:,3] = 0
        visible = orig[:,:,3]>0
        transparent += int(np.count_nonzero(orig[~visible,:3]))
        err += diff[visible].sum(axis=0)
        select = diff[visible,:3].astype(np.int32)
        sse += int((select*select).sum())
        count += select.size
    for path,b in files.items():
        target = dst/path
        target.parent.mkdir(parents=True,exist_ok=True)
        target.write_bytes(b)
    return dict(src=name,bytes=len(content),sha=sha(content),width=w,height=h,
                new=[dict(path=f,bytes=len(b),sha=sha(b)) for f,b in files.items()],
                error=err.tolist(),sse=sse,samples=count,hidden=transparent)

def main():
    arg = argparse.ArgumentParser()
    arg.add_argument("source",type=Path)
    arg.add_argument("target",type=Path)
    arg.add_argument("manifest",type=Path)
    arg.add_argument("--workers",type=int,default=4)
    arg.add_argument("--only",default="")
    arg.add_argument("--profile",default="alpha_slow",choices=["alpha_basic","alpha_slow"])
    a = arg.parse_args()
    if a.source.resolve()==a.target.resolve():
        arg.error("Choose a separate staging folder")
    entries = [t for t in tasks(a.source,a.only) if a.only in t[0]]
    if not entries or a.workers<=0:
        arg.error("No input or invalid worker count")
    for name, stem, w, h, offset, mask in entries:
        if not (a.source/name).is_file():
            arg.error("Source not found: "+name)
        if (a.target/(stem+".dds")).exists() or (a.target/(stem+".coverage")).exists():
            arg.error("Output already exists: "+stem)
    entries.sort(key=lambda item:item[2]*item[3], reverse=True)
    with a.manifest.open("x",encoding="utf-8") as f, ProcessPoolExecutor(a.workers) as pool:
        jobs = [pool.submit(encode,a.source,a.target,t,a.profile) for t in entries]
        for n,result in enumerate(as_completed(jobs),1):
            info = result.result()
            print(json.dumps(info),file=f,flush=True)
            if n%10==0 or n==1 or n==len(jobs):
                print(n,len(jobs),info["src"],flush=True)

if __name__=="__main__":
    main()
