"""Read the embedded-buffer GLB format emitted by this toolchain."""
import struct as st, json

def read(f):
    magic,version,size,jlen,tag=st.unpack('<4sIII4s',f.read(20))
    assert magic==b'glTF' and version==2 and tag==b'JSON'
    data=json.loads(f.read(jlen))
    blen,tag=st.unpack('<I4s',f.read(8))
    assert tag==b'BIN\0' and blen+f.tell()==size and 'uri' not in data['buffers'][0]
    return data,f.tell()
