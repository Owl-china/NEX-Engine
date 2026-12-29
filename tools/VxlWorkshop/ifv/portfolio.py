"""Optional orthographic audit, close-ups and film frames for a completed IFV build."""
from pathlib import Path
import argparse, json, os, shutil, subprocess, sys
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from forge import invoke

VIEWS = ('Hull', 'Missile', 'Cannon', 'Recovery', 'Special', 'FV0', 'FV1', 'FV2', 'FV3')
CHOICES = ('source','angles','draft','photos','swatches','boards','framing','film')

def angles(job, jobs):
    pwsh = shutil.which('pwsh')
    if not pwsh:
        raise RuntimeError('PowerShell 7 required for the angle audit')
    env = os.environ.copy()
    env.update(TEMP=job['T'], TMP=job['T'], FV_BUILD=job['build'], FV_THREADS=str(jobs),
               FV_CODE=str(ROOT / 'common/SilhouetteSweep.cs'))
    code = """
    $ErrorActionPreference = 'Stop'
    Add-Type -Path $env:FV_CODE
    $parts = [string[]]@('body','launcher','gun','repair','tech')
    foreach ($folder in @('master','full')) {
        $work = Join-Path -Path $env:FV_BUILD -ChildPath $folder
        [SilhouetteSweep]::Compare($work, 'FV', $parts, 1, 32, [int]$env:FV_THREADS)
    }
    """
    subprocess.run([pwsh, '-NoProfile', '-NonInteractive', '-Command', code], check=True, env=env)

def produce(job, steps, jobs):
    if job.get('unit') != 'ifv':
        raise ValueError('Expected an IFV build')
    def blender(name, *args):
        invoke(job, name, *args, blender=True)
    for step in steps:
        if step == 'source':
            invoke(job, 'boards', 'source')
        elif step == 'angles':
            angles(job, jobs)
        elif step == 'draft':
            blender('assemble', 'main')
            blender('draft', 'main', 'orthos', *VIEWS)
        elif step == 'photos':
            blender('stage', 'evening', '3200', '84', '!rear:IFV_00_Rear', 'blue',
                    'mode1', '!front:IFV_01_Blue', 'mode2', '!front:IFV_02_Blue',
                    'mode3', '!front:IFV_03_Blue', 'black', 'mode-1', '!front:IFV_Hull', '!rear:IFV_Hull_Rear')
            blender('stage', 'day', '2520', '65', 'mode0', '!face:Study/Pods', '!glass:Study/Front',
                    '!wheels:Study/Wheels', '!tail:Study/Engine', 'yaw-18_7_-6', '!low:IFV_00_Low',
                    'yaw0_0', 'mode2', '!claw:Study/Claw', '!hinge:Study/Arm',
                    'mode3', '!iris:Study/Tech', 'mode1', '!mg:Study/Gun')
        elif step == 'swatches':
            for light in ('soft', 'day'):
                opts=[]
                for k in range(4):
                    opts.extend([f'mode{k}', 'black', f'!front:Lighting/{k}_{light}_Charcoal',
                                 'blue', f'!front:Lighting/{k}_{light}_Blue'])
                blender('stage', light, '1680', '42', *opts)
        elif step == 'boards':
            for phase in ('main', 'ortho'):
                invoke(job, 'boards', 'check', phase)
            invoke(job, 'boards', 'boards')
        elif step in ('framing', 'film'):
            blender('reel', 'check' if step == 'framing' else 'render')
        else:
            raise ValueError(step)

def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('build', type=Path, help='trusted build folder made by forge.py')
    p.add_argument('steps', choices=CHOICES, nargs='+')
    p.add_argument('--threads', type=int, default=8, choices=range(1,33))
    args = p.parse_args()
    root = args.build.resolve()
    job = json.loads((root / 'config.json').read_text('utf8'))
    if Path(job['build']).resolve() != root:
        p.error('Use the original working folder for this job.')
    produce(job, args.steps, args.threads)

if __name__ == '__main__':
    main()
