"""Compare fixed stacks and interchangeable assemblies against their voxel shells."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess

import numpy as np

ROOT = Path(__file__).resolve().parent
# Part ordering also determines the role labels in the reviewer's exact-angle index.
PROFILES = {
    'raised': dict(stem='CMON',mesh='Mesh',stack=False,centre=[],parts=dict(Hull='raised')),
    'miner': dict(stem='CMIN',mesh='Mesh',stack=False,centre=[],parts=dict(Hull='body')),
    'ifv': dict(stem='FV', mesh='Mesh', stack=False, centre=[],
                parts=dict(Hull='body', Missile='launcher', Cannon='gun', Recovery='repair', Special='tech')),
    'grizzly': dict(stem='GTNK', mesh='V5', stack=True, centre=[4, 0, 9],
                    parts=dict(Hull='body', Turret='tur', Barrel='gun'))
}
LAYERS = ('master', 'full')
AXES = np.array([(a, e) for e in range(91)
                 for a in range(1 if e == 90 else 180 if e == 0 else 360)], dtype=np.int16)


def fields(spec):
    """Pairs of CSV headings and the ordered lists of roles passed to the renderer."""
    parts = spec['parts']
    base = next(iter(parts))
    for role, key in parts.items():
        yield key, role
        if not spec['stack'] and role != base:
            yield 'with_' + key, base + '+' + role
    if spec['stack']:
        yield 'all', '+'.join(parts)


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def inputs(build, spec):
    files = []
    for part in spec['parts'].values():
        ref = 'VXL_' + part + '.bin'
        files += [ref]
        for layer in LAYERS:
            files += [layer + '/' + ref, layer + '/' + spec['mesh'] + '_' + part + '.bin']
    hashes = {name: digest(build / name) for name in files}
    for part in spec['parts'].values():
        ref = 'VXL_' + part + '.bin'
        if any(hashes[ref] != hashes[layer + '/' + ref] for layer in LAYERS):
            raise ValueError('Source differs between stages for ' + part)
    return hashes


def parse(path, spec):
    cols = dict(fields(spec))
    with path.open(encoding='utf-8-sig') as stream:
        if stream.readline().strip().split(',') != ['az', 'el', *cols]:
            raise ValueError('Unexpected sweep columns in ' + str(path))
        table = np.loadtxt(stream, delimiter=',')
    if table.shape != (len(AXES), 2 + len(cols)) or not np.array_equal(AXES, table[:, :2]):
        raise ValueError('Expected the complete direction grid in ascending order')
    values = table[:, 2:]
    if not np.isfinite(values).all() or np.min(values) < 0 or np.max(values) > 100:
        raise ValueError('Invalid silhouette scores')
    # Five decimal places in percent, just as in the CSV. No further rounding for display.
    return {role: np.rint(values[:, i] * 100000).astype('<u4') for i, role in enumerate(cols.values())}


def report(build, unit):
    spec = PROFILES[unit]
    return dict(schema=1, unit=unit, spec=spec, order=[list(pair) for pair in fields(spec)], step=1,
                pixels=32, samples=len(AXES), sources=inputs(build, spec),
                results={layer: digest(build / layer / (spec['stem'] + '.csv')) for layer in LAYERS})


def data(build, unit):
    """Omit the panel on builds without a sweep. Reject a stale or partially updated audit."""
    stamp = build / receipt(unit)
    if not stamp.exists():
        return {}
    if json.loads(stamp.read_text('utf8')) != report(build, unit):
        raise ValueError('Sweep is stale. Rerun sweep.py with this build.')
    spec = PROFILES[unit]
    result = {}
    for layer in LAYERS:
        table = parse(build / layer / (spec['stem'] + '.csv'), spec)
        for label, values in table.items():
            result.setdefault(label, {})[layer] = base64.b64encode(values.tobytes()).decode('ascii')
    return result


def receipt(unit):
    return 'sweep_raised.json' if unit=='raised' else 'sweep.json'

def angles(job, jobs):
    measure(job,jobs)
    if job['unit']=='miner':
        measure(dict(job,unit='raised'),jobs)

def measure(job, jobs):
    build = Path(job['build'])
    unit = job['unit']
    spec = PROFILES[unit]
    before = inputs(build, spec)
    if not 1 <= jobs <= 32:
        raise ValueError('Specify 1 to 32 workers')
    pwsh = shutil.which('pwsh')
    if not pwsh:
        raise RuntimeError('PowerShell 7 required for the angle audit')
    env = os.environ.copy()
    env.update(TEMP=job['T'], TMP=job['T'], SWEEP_BUILD=str(build), SWEEP_THREADS=str(jobs),
               SWEEP_CODE=str(ROOT / 'common/SilhouetteSweep.cs'),
               SWEEP_CONFIG=json.dumps(dict(spec, keys=list(spec['parts'].values()), layers=LAYERS)))
    code = """
    $ErrorActionPreference = 'Stop'
    Add-Type -Path $env:SWEEP_CODE
    $profileData = ConvertFrom-Json -InputObject $env:SWEEP_CONFIG
    foreach ($folder in $profileData.layers) {
        $work = Join-Path -Path $env:SWEEP_BUILD -ChildPath $folder
        [SilhouetteSweep]::Measure($work, $profileData.stem, [string[]]$profileData.keys,
            $profileData.mesh, [bool]$profileData.stack, [double[]]$profileData.centre,
            1, 32, [int]$env:SWEEP_THREADS)
    }
    """
    subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', code], check=True, env=env)
    for layer in LAYERS:
        parse(build / layer / (spec['stem'] + '.csv'), spec)
    record = report(build, unit)
    if before != record['sources']:
        raise ValueError('Geometry changed during the sweep. Rerun with a stable build.')
    (build / receipt(unit)).write_text(json.dumps(record, indent=2) + '\n', encoding='utf8')


if __name__ == '__main__':
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('build', type=Path, help='trusted build directory made by forge.py')
    cli.add_argument('--threads', type=int, default=8, choices=range(1, 33))
    args = cli.parse_args()
    folder = args.build.resolve()
    conf = json.loads((folder / 'config.json').read_text('utf8'))
    if Path(conf['build']).resolve() != folder:
        cli.error('Use the original working directory for this build.')
    angles(conf, args.threads)
