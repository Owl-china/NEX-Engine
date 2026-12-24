import os, hashlib, json, re, difflib
from pathlib import Path
from datetime import datetime

def stamp():
    return datetime.now().isoformat(timespec='seconds')

def write(path, data):
    path.parent.mkdir(exist_ok=True,parents=True)
    tmp=path.with_suffix(path.suffix+'.new')
    tmp.write_text(data,encoding='utf-8')
    os.replace(tmp,path)

def dump(x):
    return json.dumps(x,ensure_ascii=False,separators=(',',':'))

def load(path,default):
    return json.loads(path.read_text(encoding='utf-8-sig')) if path.exists() else default

roots=['Nex.Core','Nex.Engine','Nex.Game','rules','assets','features']
def files(base):
    def walk(folder,prefix):
        with os.scandir(folder) as entries:
            for item in entries:
                name=item.name
                if name.startswith(('~','.')) or item.is_symlink() or item.is_junction():continue
                if item.is_dir():
                    if name.lower() not in ('obj','bin','cache','reports','screenshots','__pycache__'):
                        yield from walk(item.path,prefix+name+'/')
                elif not name.lower().endswith(('.tmp','.bak','.log','.new','.swp','.user')):
                    yield prefix+name,item
    for top in roots:
        if (base/top).is_dir():yield from walk(base/top,top+'/')
    for name in ('docs/FEATURES.md','Directory.Build.props','Directory.Build.targets','NexEngine.slnx'):
        if (base/name).is_file():yield name,base/name

def scan(base,old):
    snap={}
    for name,path in files(base):
        s=path.stat()
        key=[s.st_mtime_ns,s.st_size]
        prev=old.get(name)
        if prev and prev[:2]==key:
            snap[name]=prev
            continue
        path=Path(path)
        text=path.suffix.lower() in ('.cs','.csproj','.md','.json','.ini','.props','.hlsl','.fx','.h','.cpp','.xml','.lua','.py') and s.st_size<4000000
        if text:
            raw=path.read_bytes()
            key.extend([hashlib.sha256(raw).hexdigest(),raw.decode('utf-8-sig','replace')])
        snap[name]=key
    return snap

def delta(old,new):
    for name in sorted(old.keys()|new.keys()):
        a,b=old.get(name),new.get(name)
        if a==b or (a and b and len(a)>2 and len(b)>2 and a[2]==b[2]):continue
        action='新增' if not a else '移除' if not b else '修改'
        lines=[]
        if b and len(b)>3:
            before=a[3].splitlines() if a and len(a)>3 else []
            lines=[s[1:].strip() for s in difflib.unified_diff(before,b[3].splitlines(),n=0) if s.startswith('+') and not s.startswith('+++')]
        yield name,action,lines
