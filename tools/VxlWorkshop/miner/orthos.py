from orthographic import project
import sys

def articulate(root,role):
    root['Unload']=float(role=='CMON')
    root.update_tag()

layers=sys.argv[sys.argv.index('--')+2:] or ('full','master')
project(('CMIN','CMON'),24,.067,layers,articulate)
