"""Export both static poses from the same five transforms, retaining all texture channels."""
import shutil,math,struct
from config import *
from rig import stroke
from gltf_assets import deliver,inspect
from glb_io import read
deliver('CMIN / Chrono Miner',[('Vehicle','material',base_name,roles,ATLASES,set(joints))],2)
survey=json.loads((build/'gltf.json').read_text('utf8'))
for end,dim in [('',4096),('_1K',1024)]:
    src=pkg/(base_name+end+'.glb')
    dst=pkg/(base_name+'_CMON'+end+'.glb')
    with src.open('rb') as f,dst.open('wb') as w:
        meta,off=read(f)
        meta['asset']['extras']['unit']='CMON / Chrono Miner (unloading)'
        arm=stroke(ANGLE)[0]
        rot={'Hopper':ANGLE,'Cylinder':arm,'Piston':arm-ANGLE}
        for obj in meta['nodes']:
            if obj['name'] in rot:
                assert 'matrix' not in obj
                q=math.radians(rot[obj['name']])*.5
                obj['rotation']=[0.,0.,math.sin(q),math.cos(q)]
        chunk=json.dumps(meta,ensure_ascii=False,separators=(',',':')).encode('utf8')
        chunk+=b' '*((-len(chunk))%4)
        blen=src.stat().st_size-off
        w.write(struct.pack('<4sIII4s',b'glTF',2,28+len(chunk)+blen,len(chunk),b'JSON'))
        w.write(chunk);w.write(struct.pack('<I4s',blen,b'BIN\0'))
        shutil.copyfileobj(f,w,2**20)
    survey.append(inspect(dst,dim,'Unloading',roles,ATLASES,set(joints),2))
(build/'gltf.json').write_text(json.dumps(survey,indent=2),'utf8')
