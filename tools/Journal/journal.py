from catalog import *
import time, threading, subprocess, traceback, uuid, shutil, sys, webbrowser, msvcrt
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
from PIL import Image, ImageStat
from urllib.parse import urlsplit
tool=Path(__file__).resolve().parent
base=tool.parent.parent
site=base/'docs/Journal'
private=tool/'local'
inbox=site/'inbox'
for p in [private,site/'frames',inbox]:p.mkdir(parents=True,exist_ok=True)
mirror=load(tool/'mirror.json',None)
mirror=Path(mirror) if mirror and Path(mirror).is_dir() else None
db=private/'entries.json'
index=private/'index.json'
lock=threading.RLock()
items=[]
armed=None
url=''
quiet=0
status='正在比对项目文件'
stop=threading.Event()

def log(message):
    with (private/'journal.log').open('a',encoding='utf8') as f:print(stamp(),message,file=f)

def save():
    with lock:
        write(db,dump(items))
        write(site/'data.js','window.records='+dump(items)+';\n')
        if mirror:
            try:
                (mirror/'frames').mkdir(exist_ok=True)
                for item in items:
                    if item.get('image') and not (mirror/item['image']).exists():
                        shutil.copyfile(site/item['image'],mirror/item['image'])
                write(mirror/'data.js',(site/'data.js').read_text(encoding='utf8'))
            except OSError:log(traceback.format_exc())

def pulse():
    with lock:
        write_pulse()

def write_pulse():
    s='window.live='+dump(dict(at=time.time(),status=status,url=url,armed=armed))+';'
    write(site/'pulse.js',s)
    if mirror:
        try:write(mirror/'pulse.js',s)
        except OSError:pass

def entry(**record):
    return dict(id=uuid.uuid4().hex[:16],date=stamp(),source='自动记录',state='等待抓帧',**record)

def frame(bmp):
    with Image.open(bmp) as im:
        if im.format!='BMP' or im.width<320 or max(ImageStat.Stat(im).stddev)<2:raise ValueError('帧内容为空')
        name='frames/'+uuid.uuid4().hex+'.png'
        im.save(site/name,compress_level=3)
        return dict(image=name,captured=datetime.fromtimestamp(bmp.stat().st_mtime).isoformat(timespec='seconds'),size=f'{im.width} × {im.height}')

def attach(it,picture,kind):
    if it.get('image'):
        it.setdefault('history',[]).append({k:it.get(k) for k in ['image','captured','kind','size']})
    it.update(picture,kind=kind,state='待核对',error='')

def manual():
    global armed
    for p in sorted(inbox.glob('*.bmp')):
        if not re.fullmatch(r'\d{8}-\d{6}-\d{3}-[a-f0-9]{32}',p.stem):continue
        picture=frame(p)
        with lock:
            rec=next((r for r in items if r['id']==armed),None)
            if not rec:
                rec=entry(title='现场记录 · '+picture['captured'][11:],cat='游戏现场',body='在 Beta 游戏内按 F12 抓取的当前画面。',steps='在编辑页填写操作过程。',result='等待补充观察结果。',files=[],scene='')
                rec['source']='手动记录'
                items.insert(0,rec)
            armed=None
            attach(rec,picture,'F12 现场')
            pulse()
            save()
        p.unlink()

def scene_args(scene):
    parts=scene.split()
    if len(parts) not in (3,4) or not re.fullmatch('[a-z][a-z0-9]{0,30} c?[0-9]{1,5} [a-z0-9]{1,25}( hud| wildlife)?',scene):
        raise ValueError('场景格式应为模式、地图编号、天气，例如 provingground 2 snow')
    return ['--mode',parts[0],'--map',parts[1],'--weather',parts[2],'--reveal','1']

def run(cmd,cwd,env,timeout):
    proc=subprocess.Popen(cmd,cwd=cwd,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
    until=time.monotonic()+timeout
    while True:
        try:
            out=proc.communicate(timeout=.5)[0].decode('utf8','replace')
            if proc.returncode:raise RuntimeError(out[-1600:] or f'退出码 {proc.returncode}')
            return
        except subprocess.TimeoutExpired:
            if stop.is_set() or time.monotonic()>until:
                proc.kill();proc.communicate()
                raise TimeoutError('已停止' if stop.is_set() else '操作超时')

def capture_batches(waiting):
    # One fresh frame per camera, weather and overlay, only within this build.
    batches={}
    for it in waiting:
        batches.setdefault(it['scene'],[]).append((it,it.get('revision')))
    return batches

def pending(batch,scene):
    return [it for it,revision in batch if it['state']=='等待抓帧'
            and it['scene']==scene and it.get('revision')==revision]

def worker():
    global status
    build=private/'build'
    folder=build/'bin/Nex.Game/beta'
    env=dict(os.environ,RA2_DIR=str(base/'assets/YR'),NEX_JOURNAL_CAPTURE='1',DOTNET_NOLOGO='1',DOTNET_CLI_TELEMETRY_OPTOUT='1')
    while not stop.wait(.6):
        with lock:
            waiting=[i for i in reversed(items) if i['state']=='等待抓帧']
            batches=capture_batches(waiting)
        if not waiting or time.monotonic()<quiet:continue
        try:
            status='独立编译 Beta'
            run(['dotnet','build','Nex.Game/Nex.Game.csproj','-c','Beta','--artifacts-path',str(build),'-p:NuGetAudit=false','-v:q'],base,env,180)
        except Exception as exc:
            log(traceback.format_exc())
            with lock:
                for scene,batch in batches.items():
                    for it in pending(batch,scene):
                        it.update(state='编译失败',error=str(exc))
                save()
            status='编译未通过，已保留变更'
            continue
        for scene,batch in batches.items():
            if stop.is_set():return
            with lock:
                active=pending(batch,scene)
                if not active:continue
            bmp=private/(uuid.uuid4().hex+'.bmp')
            status=f'正在抓帧 · {scene} · {len(active)} 条记录'
            try:
                args=scene_args(scene)
                before=time.time()
                run([str(folder/'Nex.exe'),'--shot',str(bmp),'85','13',*args],folder,
                    dict(env,NEX_PERF_HUD='1' if scene.endswith(' hud') else '0',
                         NEX_WILDLIFE_FOCUS='1' if scene.endswith(' wildlife') else '0'),150)
                if not bmp.exists() or bmp.stat().st_mtime<before-.1:raise ValueError('本次没有生成新画面，请检查独立构建目录的 crash.log。')
                picture=frame(bmp)
                with lock:
                    targets=pending(batch,scene)
                    for it in targets:
                        attach(it,picture,'Beta 自动抓帧' if len(targets)==1 else 'Beta 同场景共用截图')
                    log(f'{scene} 抓帧完成，关联 {len(targets)} 条记录')
                    save()
            except Exception as exc:
                log(traceback.format_exc())
                with lock:
                    if not stop.is_set():
                        for it in pending(batch,scene):
                            it.update(state='抓帧失败',error=str(exc))
                    save()
            finally:bmp.unlink(missing_ok=True)
        status='正在监听'

def scan_changes():
    global old,quiet
    fresh=scan(base,old)
    if fresh==old:return
    changes=list(delta(old,fresh))
    if changes:
        new=[entry(**data) for data in describe(changes)]
        with lock:
            quiet=time.monotonic()+15
            for it in items:
                if it['state']=='编译失败':it['state']='等待抓帧'
            for it in new:
                same=next((r for r in items if r['state']=='等待抓帧' and r['title']==it['title'] and r['files']==it['files']),None)
                if same:same.update(body=it['body'],date=it['date'],revision=it['id'],steps=it['steps'],result=it['result'],scene=it['scene'])
                else:items.insert(0,it)
            save()
            log(f'{len(changes)} 个文件变动，生成 {len(new)} 条说明')
    write(index,dump(fresh))
    old=fresh

class Handler(BaseHTTPRequestHandler):
    def log_message(self,*a):pass
    def reply(self,data,mime='text/plain',code=200):
        self.send_response(code)
        self.send_header('Content-Type',mime+'; charset=utf-8')
        self.send_header('Cache-Control','no-store')
        self.send_header('X-Frame-Options','DENY')
        self.send_header('X-Content-Type-Options','nosniff')
        self.send_header('Content-Length',str(len(data)))
        self.end_headers()
        self.wfile.write(data)
    def allowed(self):return 'http://'+self.headers.get('Host','')==url
    def do_GET(self):
        name=urlsplit(self.path).path[1:] or 'index.html'
        if not self.allowed() or (name not in ('index.html','pulse.js','data.js') and not re.fullmatch('frames/[0-9a-f]{32}\\.png',name)):
            return self.send_error(404)
        try:self.reply((site/name).read_bytes(),{'html':'text/html','js':'text/javascript','png':'image/png'}[name.split('.')[-1]])
        except FileNotFoundError:self.send_error(404)
    def do_POST(self):
        global armed,quiet
        if self.path!='/edit' or not self.allowed() or self.headers.get('Origin')!=url or self.headers.get('Content-Type')!='application/json':
            return self.send_error(403)
        try:
            length=int(self.headers['Content-Length'])
            if not 0<length<50000:raise ValueError('内容过长')
            data=json.loads(self.rfile.read(length))
            with lock:
                it=next(x for x in items if x['id']==data['id'])
                action=data['action']
                if action=='arm':armed=None if armed==it['id'] else it['id']
                elif action=='retry':
                    scene_args(data['scene'])
                    it.update(scene=data['scene'],manualScene=True,state='等待抓帧',error='',revision=uuid.uuid4().hex)
                    quiet=time.monotonic()+1
                elif action=='edit':
                    values={key:str(data[key]).strip() for key in ('title','body','steps','result','cat')}
                    if not all(values.values()):raise ValueError('请补全说明')
                    it.update(values)
                    if it.get('image') and it['state'] in ('已核对','待核对'):it['state']='已核对' if data.get('checked') else '待核对'
                else:raise ValueError('未知操作')
                save()
                pulse()
            self.reply(b'ok')
        except Exception as exc:self.reply(str(exc).encode(),code=400)

def main():
    global items,old,url,status
    handle=(private/'watch.lock').open('a+b')
    try:msvcrt.locking(handle.fileno(),msvcrt.LK_NBLCK,1)
    except OSError:
        if '--open' in sys.argv:
            for i in range(12):
                try:
                    info=json.loads((site/'pulse.js').read_text(encoding='utf8').split('=',1)[1].rstrip(';'))
                    if time.time()-info['at']<8 and re.fullmatch(r'http://127\.0\.0\.1:\d+',info['url']):
                        webbrowser.open(info['url']);break
                except Exception:pass
                time.sleep(.5)
        return
    items=load(db,[])
    for it in items:
        if it.get('image') and not (site/it['image']).exists():
            it.pop('image')
            it.update(state='等待抓帧' if it['scene'] else '缺少现场图')
        migrate_pending(it)
    for path in (site,mirror):
        if path:shutil.copyfile(tool/'index.html',path/'index.html')
    old=load(index,None)
    if old is None:
        old=scan(base,{})
        write(index,dump(old))
    server=ThreadingHTTPServer(('127.0.0.1',0),Handler)
    url='http://127.0.0.1:'+str(server.server_port)
    save()
    status='正在监听'
    pulse()
    threading.Thread(target=server.serve_forever,daemon=True).start()
    captures=threading.Thread(target=worker,daemon=True)
    if '--open' in sys.argv:webbrowser.open(url)
    log('启动 '+url)
    while not (private/'stop').exists():
        try:
            manual()
            scan_changes()
            # Include edits made while stopped in the first capture batch.
            if captures.ident is None:captures.start()
            pulse()
        except Exception:log(traceback.format_exc())
        time.sleep(2)
    stop.set()
    server.shutdown()
    status='监听已停止';url=''
    pulse()
    (private/'stop').unlink(missing_ok=True)
    log(status)

if __name__=='__main__':
    try:main()
    except Exception:
        log(traceback.format_exc())
        raise
