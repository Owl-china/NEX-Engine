"""Standalone offline model builder. It does not touch the game configuration."""
import argparse, os, json, shutil, sys, subprocess
from pathlib import Path
ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / 'common'))
def invoke(spec, module, *args, blender=False):
    unit, build = spec['unit'], spec['build']
    py = ROOT / 'runner.py'
    run = [sys.executable, '-B', str(py), '--']
    if blender:
        run = [spec['blender'], '-b', '--factory-startup', '-t', '16', '--python-exit-code', '1', '-P', str(py), '--']
    run += [build, unit, module, *args]
    env = os.environ.copy()
    env.update(PYTHONUTF8='1', PYTHONDONTWRITEBYTECODE='1', TEMP=spec['T'], TMP=spec['T'],
               BLENDER_USER_CONFIG=str(Path(build) / 'profile' / 'config'),
               BLENDER_USER_EXTENSIONS=str(Path(build) / 'profile' / 'extensions'))
    subprocess.run(run, cwd=build, env=env, check=True)

def main():
    p=argparse.ArgumentParser(description='NEX | VXL visual reconstruction')
    p.add_argument('unit', choices=['grizzly','ifv'])
    p.add_argument('--ra2',type=Path,default=ROOT.parents[1]/'assets/YR/MixFiles/ra2')
    p.add_argument('--build',required=True,type=Path,help='dedicated build cache')
    p.add_argument('--output',required=True,type=Path,help='dedicated project output')
    p.add_argument('--images',required=True,type=Path,help='image and texture directory')
    p.add_argument('--temp',required=True,type=Path,help='scratch image directory')
    p.add_argument('--blender',default=shutil.which('blender') or str(Path(os.environ.get('ProgramFiles',''))/'Blender Foundation/Blender 5.1/blender.exe'))
    p.add_argument('--stop-after',choices=['source','shape','maps','export','check'],default='check')
    a=p.parse_args()
    spec={'unit':a.unit,'blender':a.blender,'asset':str(a.ra2.resolve())}
    seen=set()
    for k,folder in [('build',a.build),('O',a.output),('D',a.images),('T',a.temp)]:
        folder=folder.resolve()
        if folder in seen or folder.is_relative_to(ROOT) or folder.is_relative_to(a.ra2.resolve()):
            p.error('Use distinct output paths outside the source tree and input assets.')
        folder.mkdir(parents=True,exist_ok=True)
        seen.add(folder)
        spec[k]=str(folder)
    cfg=a.build/'config.json'
    if cfg.exists() and json.loads(cfg.read_text('utf8')).get('unit')!=a.unit:
        p.error('This build cache belongs to another task')
    if any((a.output/n).exists() for n in ['Grizzly_V6.blend','IFV_01.blend','IFV_00_Missile.glb']) or (a.images/'Textures').exists():p.error('Select a fresh output directory')
    cfg.write_text(json.dumps(spec,ensure_ascii=False,indent=2),'utf8')
    sys.path.insert(0,str(ROOT/a.unit))
    from recipe import produce
    produce(spec,a.stop_after,invoke)
if __name__=='__main__':main()
