"""Build Beta terrain DDS files from master PNGs. pip install Pillow ispc_texcomp==1.0.1"""
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
from struct import pack
import os
import sys
from PIL import Image
import ispc_texcomp as bc

def bake(path):
    sprite = path.parent.name in ("WaterImpacts", "Volcanic") or "FieldArt" in path.parts
    settings = bc.BC7EncSettings.from_profile("alpha_basic" if sprite else "basic")
    with Image.open(path) as source:
        image = source.convert("RGBA")
    w, h = image.size
    assert w % 4 == h % 4 == 0
    if not sprite:
        assert image.getchannel("A").getextrema() == (255, 255), path
    # Packed sprites and animation sheets have no gutters. Keep frame and shadow boundaries.
    levels = 1 if sprite else max(w, h).bit_length()
    flags = 0x81007 | (0x20000 if levels > 1 else 0)
    caps = 0x1000 | (0x400008 if levels > 1 else 0)
    header = pack("<4s31I5I", b"DDS ", 124, flags, h, w, w*h, 0, levels, *([0]*11),
                  32, 4, int.from_bytes(b"DX10","little"), *([0]*5), caps, 0, 0, 0, 0,
                  98, 3, 0, 1, 1 if sprite else 3)
    target = path.with_suffix(".dds")
    scratch = target.with_suffix(".dds.tmp")
    with scratch.open("wb") as out:
        out.write(header)
        for level in range(levels):
            if level:
                w, h = max(1,w//2), max(1,h//2)
                image = image.resize((w,h),Image.Resampling.BOX)
            padded = image if min(w,h)>=4 else image.resize((4,4),Image.Resampling.NEAREST)
            # For a 4x2 / 2x1 mip, replicate tails without shifting existing texels.
            if min(w,h)<4:
                padded.paste(image,(0,0))
            pixels = bc.RGBASurface(padded.tobytes(), *padded.size)
            data = bc.compress_blocks_bc7(pixels,settings)
            assert len(data)==((w+3)//4)*((h+3)//4)*16
            out.write(data)
    scratch.replace(target)
    return target.stat().st_size

if __name__=="__main__":
    assets = Path(__file__).resolve().parents[2] / "Nex.Game" / "Assets"
    # NativeGround handles cropped color panels separately. Keep profile and mask data intact.
    paths = sorted(p for name in ("GroundV3","GroundV4") for p in (assets/name).rglob("*.png")
                   if not {"UrbanV2","Harbor03","CliffFaces"}.intersection(p.relative_to(assets).parts)
                   and not p.is_relative_to(assets/"GroundV3"/"FieldArt"/"Shadows"))
    # OreoFX sprites retain the same alpha, UV packing and single mip as impact sheets.
    eruptions = sorted(p for size in (256, 512) for p in (assets/"Volcanic").glob(f"Lava*.{size}.png"))
    paths = eruptions if "--sea-eruptions" in sys.argv else paths + eruptions
    if "--update" in sys.argv:
        paths = [p for p in paths if not p.with_suffix(".dds").exists() or
                 p.stat().st_mtime_ns > p.with_suffix(".dds").stat().st_mtime_ns]
    with ProcessPoolExecutor(min(os.cpu_count() or 2,6)) as pool:
        total = 0
        for index,size in enumerate(pool.map(bake,paths),1):
            total += size
            if index%20==0: print(f"{index}/{len(paths)}",flush=True)
    print(f"{len(paths)} DDS files, {total/1048576:.2f} MiB")

