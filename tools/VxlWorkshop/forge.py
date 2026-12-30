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
    p.add_argument('unit', choices=['grizzly','ifv','miner'])
    p.add_argument('--ra2',type=Path,default=ROOT.parents[1]/'assets/YR/MixFiles/ra2')
    p.add_argument('--build',required=True,type=Path,help='dedicated build cache')
    p.add_argument('--output',required=True,type=Path,help='dedicated project output')
    p.add_argument('--images',required=True,type=Path,help='image and texture directory')
    p.add_argument('--temp',required=True,type=Path,help='scratch image directory')
    p.add_argument('--blender',default=shutil.which('blender') or str(Path(os.environ.get('ProgramFiles',''))/'Blender Foundation/Blender 5.1/blender.exe'))
    p.add_argument('--stop-after',choices=['source','shape','maps','export','check'],default='check')
    p.add_argument('--report',action='store_true',help='After check, audit directions and build local comparison pages')
    from variants import GRIZZLY
    p.add_argument('--edition', choices=tuple(GRIZZLY), default='legacy', help='GTNK rear deck layout')
    p.add_argument('--head',choices=('glass','c062'),default='glass',help='CMIN front module')
    a=p.parse_args()
    if a.unit!='miner' and a.head!='glass':
        p.error('The head option applies only to the Chrono Miner.')
    if a.report and a.stop_after!='check':
        p.error('--report requires a complete build')
    if a.unit!='grizzly' and a.edition!='legacy':
        p.error('The deck option applies only to GTNK.')
    spec={'unit':a.unit,'edition':a.edition,'blender':a.blender,'asset':str(a.ra2.resolve())}
    if a.unit=='miner':spec['head']=a.head
    seen=set()
    for k,folder in [('build',a.build),('O',a.output),('D',a.images),('T',a.temp)]:
        folder=folder.resolve()
        if folder in seen or folder.is_relative_to(ROOT) or folder.is_relative_to(a.ra2.resolve()):
            p.error('Use distinct output paths outside the source tree and input assets.')
        folder.mkdir(parents=True,exist_ok=True)
        seen.add(folder)
        spec[k]=str(folder)
    cfg=a.build/'config.json'
    if cfg.exists():
        prev=json.loads(cfg.read_text('utf8'))
        if prev.get('head','glass')!=a.head:
            p.error('Keep each head and its separate UVs in its own directory.')
        if prev.get('unit')!=a.unit or prev.get('edition','legacy')!=a.edition:
            p.error('Choose a different build cache for each vehicle and deck layout.')
    if any((a.output/n).exists() for n in [*(n+'.blend' for n in GRIZZLY.values()),'IFV_01.blend','Chrono_Miner_01.blend','Chrono_Miner_02.blend','IFV_00_Missile.glb']) or (a.images/'Textures').exists():p.error('Select a fresh output directory')
    cfg.write_text(json.dumps(spec,ensure_ascii=False,indent=2),'utf8')
    sys.path.insert(0,str(ROOT/a.unit))
    from recipe import produce
    produce(spec,a.stop_after,invoke)
    if a.report:
        import sweep
        sweep.angles(spec,8)
        if a.unit in ('miner','grizzly'):
            invoke(spec,'boards')
        subprocess.run([sys.executable,'-B',str(ROOT/'review/bundle.py'),'--'+a.unit,spec['build'],
                        '--out',str(Path(spec['O'])/'Vehicle_Review.html')],check=True)
if __name__=='__main__':main()
