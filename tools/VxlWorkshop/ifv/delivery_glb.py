from config import *
from gltf_assets import deliver
plans=[]
for role,tag in zip(MODES,tags):
    parts=('Hull',role)
    controls={k for k in joints if roleof(k) in parts}
    plans.append((role,tag,'IFV_'+tag,parts,ATLASES[:3]+[role],controls))
deliver('FV / Original IFV 01',plans,2)
