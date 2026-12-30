"""Shared module loader for ordinary CPython and Blender's embedded interpreter."""
from pathlib import Path
import sys,runpy
sys.dont_write_bytecode=True
base=Path(__file__).resolve().parent
idx=sys.argv.index('--')
build,unit,module=sys.argv[idx+1:idx+4]
if unit not in ('grizzly','ifv','miner') or not module.isidentifier():
    raise ValueError('Unknown model or build step')
sys.path[:0]=[str(base/unit),str(base/'common')]
sys.argv=sys.argv[:idx+2]+sys.argv[idx+4:]
file=base/unit/(module+'.py')
if not file.exists():file=base/'common'/(module+'.py')
runpy.run_path(str(file),run_name='__main__')
