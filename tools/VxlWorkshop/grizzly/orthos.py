from orthographic import project
from config import roles,sys

layers=sys.argv[sys.argv.index('--')+2:] or ('full','master')
project(('Vehicle',*roles),11,.15,layers)
