"""Read-only input. Create a filtered *staging* tree and audit it. Never remove a live file."""
import argparse,csv,struct,hashlib,os,shutil,json,concurrent.futures
from pathlib import Path
def sha(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f,'sha256').hexdigest().upper()
def tmp(head):
    if len(head)<16:return False
    w,h,a,b=struct.unpack('<4I',head)
    return (a,b)==(60,30) and 0<w<512 and 0<h<512
def data(path):
    with (path/'MixFiles/index.csv').open(encoding='utf-8-sig',newline='') as f:
        return list(csv.DictReader(f))
def inventory(a):
    records=data(a.backup)
    root=a.source.resolve()
    keep,drop=[],[]
    bypath={r['Path'].lower():r for r in records}
    assert len(bypath)==len(records)
    def verify(original):
        rel=original.relative_to(root)
        backup=a.backup/rel
        digest=sha(backup)
        if original.stat().st_size!=backup.stat().st_size or digest!=sha(original):raise ValueError(str(rel))
        with backup.open('rb') as f: tile=tmp(f.read(16))
        if rel.parts[0]=='MixFiles':
            r=bypath.get(rel.relative_to('MixFiles').as_posix().lower())
            if r:
                if digest!=r['SHA256'] or int(r['Bytes'])!=backup.stat().st_size: raise ValueError('index: '+str(rel))
                if tile:drop.append(r)
                else:keep.append(r)
            elif tile:raise ValueError('loose '+str(rel))
        elif tile:raise ValueError('extra '+str(rel))
        if not tile and rel.as_posix().lower() not in ['ra2.mix','ra2md.mix','mixfiles/index.csv','mixfiles/素材索引.html']:
            dest=a.stage/rel
            dest.parent.mkdir(exist_ok=True,parents=True)
            if not dest.exists() or sha(dest)!=digest:shutil.copy2(backup,dest)
        return [rel.as_posix(),digest,backup.stat().st_size]
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        files=sorted(pool.map(verify,(p for p in root.rglob('*') if p.is_file())))
    assert len(keep)+len(drop)==len(records)
    removed={r['Path'] for r in drop}
    print(len(files),'checked, indexed',len(keep),'kept',len(drop),'removed, bytes',sum(int(r['Bytes']) for r in drop),flush=True)
    (a.backup.parent/'verified.json').write_text(json.dumps(files,ensure_ascii=False),encoding='utf8')
    (a.backup.parent/'tiles.json').write_text(json.dumps(sorted(drop,key=lambda r:r['File']),ensure_ascii=False,indent=1),encoding='utf8')
    with (a.stage/'MixFiles/index.csv').open('w',newline='',encoding='utf8') as f:
        w=csv.DictWriter(f,fieldnames=list(records[0]))
        w.writeheader()
        w.writerows(r for r in records if r['Path'] not in removed)
    html=(a.backup/'MixFiles/素材索引.html').read_text(encoding='utf8')
    head,body=html.split('const data=',1)
    rows,n=json.JSONDecoder().raw_decode(body)
    cleaned=[r for r in rows if r[5] not in removed]
    assert len(cleaned)==len(keep)
    head=head.replace('13,235 个原始文件',f"{sum(r['Kind']!='BAG' for r in keep):,} 个非地形块文件")
    body=body[n:].replace("'地形':'des lun sno tem ubn urb'","'剧场物件':'des lun sno tem ubn urb'")
    (a.stage/'MixFiles/素材索引.html').write_text(head+'const data='+json.dumps(cleaned,ensure_ascii=False,separators=(',',':'))+body,encoding='utf8')
    from collections import Counter
    print(Counter(Path(r['File']).suffix for r in drop))
    print(Counter(r['Archive'] for r in drop))
if __name__=='__main__':
    parser=argparse.ArgumentParser()
    for name in ('source','backup','stage'):parser.add_argument(name,type=Path)
    a=parser.parse_args()
    if len({p.resolve() for p in vars(a).values()})!=3:raise ValueError('separate staging and backup required')
    inventory(a)
