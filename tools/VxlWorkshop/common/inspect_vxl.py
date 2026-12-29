"""Read-only Westwood VXL/HVA and raw PAL inventory. Python 3.9+, no dependencies."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import struct
import sys

I34 = (1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0)


def require(ok, message):
    if not ok:
        raise ValueError(message)


def read(path, ext, limit):
    p = Path(path)
    require(p.suffix.lower() == ext, f"Expected {ext} input")
    require(p.is_file() and p.stat().st_size <= limit, f"Missing or oversized input: {p.name}")
    return p.read_bytes()


def label(b):
    return b.split(b"\0", 1)[0].decode("ascii", "backslashreplace")


def is_identity(mat):
    return all(abs(x - y) < 1e-6 for x, y in zip(mat, I34))


def parse_hva(raw):
    _, nf, ns = struct.unpack_from("<16sII", raw)
    start = 24 + ns * 16
    require(nf and ns and len(raw) == start + nf * ns * 48, "Invalid HVA frame/section table")
    names = [label(raw[p:p + 16]) for p in range(24, start, 16)]
    first = []
    changed = [0] * ns
    moving = [False] * ns
    for i, mat in enumerate(struct.iter_unpack("<12f", memoryview(raw)[start:])):
        require(all(map(math.isfinite, mat)), "Non-finite HVA transform")
        j = i % ns
        if i < ns:
            first.append(mat)
        changed[j] += int(not is_identity(mat))
        moving[j] |= first[j] != mat
    return dict(frame_count=nf, names=names, first_frame_raw_3x4=first,
                non_identity_frames_by_section=changed, varies_by_section=moving)


def parse_section(body, header, tail):
    name, part_id, _, _ = struct.unpack("<16s3I", header)
    so, eo, data, scale, *f = struct.unpack("<3I19f4B", tail)
    transform, lo, hi, dims = f[:12], f[12:15], f[15:18], f[18:21]
    require(all(map(math.isfinite, [scale] + f[:18])), "Non-finite VXL values")
    x, y, z = dims
    n = x * y
    require(n and z and so + n * 4 <= eo and eo + n * 4 <= data <= len(body),
            "Unexpected VXL span table layout")
    step = [(b - a) / c for a, b, c in zip(lo, hi, dims)]
    colors, normals = Counter(), Counter()
    low, high = list(dims), [-1] * 3
    for i in range(n):
        s = struct.unpack_from("<i", body, so + 4*i)[0]
        e = struct.unpack_from("<i", body, eo + 4*i)[0]
        if s == e == -1:
            continue
        require(0 <= s <= e < len(body) - data, f"Invalid span offsets at column {i}")
        k, at, end = 0, data + s, data + e + 1
        while at < end:
            require(at + 3 <= end, f"Incomplete span at column {i}")
            skip, count = body[at:at+2]
            k += skip
            at += 2
            last = at + count * 2
            require(last < end and body[last] == count and k + count <= z and (skip or count),
                    f"Invalid span length at column {i}")
            if count:
                u, v = i % x, i // x
                low = [min(low[0], u), min(low[1], v), min(low[2], k)]
                high = [max(high[0], u), max(high[1], v), max(high[2], k + count - 1)]
                colors.update(body[at:last:2])
                normals.update(body[at+1:last:2])
            k += count
            at = last + 1
        require(k == z and at == end, f"Unexpected column extent at {i}")
    return dict(name=label(name), section_id=part_id, grid=dims, bounds=[lo, hi], step=step,
                raw_scale=scale, raw_transform_3x4=transform, normal_mode=f[-1],
                occupied=sum(colors.values()), occupied_ijk_inclusive=[low, high] if colors else None,
                palette_counts=dict(sorted(colors.items())), normal_indices_used=len(normals))


def parse_vxl(raw):
    sig, npal, ns, nt, size, a, b = struct.unpack_from("<16s4I2B", raw)
    require(label(sig) == "Voxel Animation", "Unsupported VXL signature")
    require(npal == 1 and ns == nt and ns > 0, "Expect one palette block and matching VXL headers/tailers")
    head = 34 + 768
    base = head + 28*ns
    footer = base + size
    require(len(raw) == footer + 92*nt, "Unexpected VXL length")
    body = memoryview(raw)[base:footer]
    sections = []
    for i in range(ns):
        h, t = head + 28*i, footer + 92*i
        sections.append(parse_section(body, raw[h:h+28], raw[t:t+92]))
    return dict(header_remap_hint=[a, b], sections=sections)


def review_pair(vxl, hva):
    reasons = []
    sections = vxl["sections"]
    names = [s["name"] for s in sections]
    if len(names) > 1:
        reasons.append("Resolve all VXL sections, local transforms and parenting")
    if not all(names) or len(names) != len(set(names)):
        reasons.append("Empty or duplicate section names")
    for s in sections:
        if not s["occupied"]:
            reasons.append("Empty section: " + s["name"])
        if any(abs(k - 1) > 1e-6 for k in s["step"]) or not is_identity(s["raw_transform_3x4"]):
            reasons.append("Check VXL bounds, transform and units: " + s["name"])
    if hva is None:
        reasons.append("No HVA supplied. Pose unknown")
    else:
        if hva["names"] != names:
            reasons.append("Check VXL/HVA name mapping and order")
        if hva["frame_count"] != 1 or any(hva["non_identity_frames_by_section"]):
            reasons.append("Interpret raw HVA transforms, frame selection and scale")
    return reasons


def inventory(pairs, pal=None, bits=None):
    totals, checks, errors = Counter(), [], []
    units = []
    for model, pose in pairs:
        item = dict(vxl=str(model), hva=None if pose == "-" else str(pose))
        units.append(item)
        try:
            item.update(parse_vxl(read(model, ".vxl", 128 * 1024**2)))
        except (ValueError, OSError, struct.error) as exc:
            errors.append(f"{model}: {exc}")
            continue
        for section in item["sections"]:
            totals.update(section["palette_counts"])
        hva = None
        if pose != "-":
            try:
                hva = parse_hva(read(pose, ".hva", 32 * 1024**2))
                item["pose"] = hva
            except (ValueError, OSError, struct.error) as exc:
                errors.append(f"{pose}: {exc}")
        item["review"] = review_pair(item, hva)
        checks.extend(f"{model}: {msg}" for msg in item["review"])
    palette = None
    if pal:
        try:
            raw = read(pal, ".pal", 768)
            require(len(raw) == 768, "Expected a raw 256 x RGB palette")
            peak = max(raw)
            require(bits != 6 or peak <= 63, "Channel exceeds 6-bit range")
            palette = dict(file=str(pal), max_channel=peak, declared_bits=bits)
            if bits:
                palette["used_rgb8"] = {i: [round(v * 255 / (2**bits - 1)) for v in raw[3*i:3*i+3]]
                                        for i in sorted(totals)}
            else:
                checks.append("Confirm palette channel depth before applying color")
        except (ValueError, OSError) as exc:
            errors.append(f"{pal}: {exc}")
    else:
        checks.append("No external PAL supplied. Verify palette source before coloring")
    code = 2 if errors else 1 if checks else 0
    return dict(status=["read", "review", "partial_or_unsupported"][code], files=units,
                external_palette=palette, occupied_sum_before_assembly=sum(totals.values()),
                palette_counts=dict(sorted(totals.items())), review=checks, errors=errors), code
