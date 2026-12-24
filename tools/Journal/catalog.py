from inventory import *

# File families, corresponding Beta camera presets and review steps.
groups=[
 ('Wildlife|FoxMotion|WildMotion','综合试验场','野生动物','provingground 1 clear wildlife','按 F6 切换观察对象，检查动物姿态、移动和缩放。'),
 ('LabMountains','综合试验场','山体与火山','provingground 220 clear','在综合试验场切换山体，检查山脚、积雪和阴影。'),
 ('IceArt|IceDrift|IceInteraction|PolarSea|PolarView|PolarArt','海岸与潮汐','极地浮冰','provingground 174 clear','在综合试验场按 I 切换浮冰观测点，查看冰山与水面的衔接。'),
 ('GyreLife','海岸与潮汐','海洋环流','provingground 138 clear','在综合试验场按 U 查看环流和海洋生物。'),
 ('Hydrothermal|WeatherOcean/Plume','海岸与潮汐','海底热泉','provingground 112 clear','在综合试验场观察硫黄热泉群。'),
 ('OuterShelf|ShoreTransects','海岸与潮汐','海洋外缘','provingground 130 clear','在综合试验场按 L 切换外缘观测点。'),
 ('WeatherOcean','海岸与潮汐','远洋水面','provingground 6 clear','在综合试验场选择远洋，检查水面与波浪。'),
 ('OperationsMenu','地图与模式','菜单与界面','menu 0 clear','从主菜单进入对应页面，检查按钮与文字。'),
 ('TidalShore|Shoreline|OceanMesh|SeaWaves|CoastalTerrain','海岸与潮汐','潮位与浪花','coast 42 clear','沿着沙滩看白色浪尖和水线后方的湿沙，等待一轮涨落。'),
 ('Wading|Landing','海岸与潮汐','单位涉水','strand 42 clear','对比不同水深处的步兵脚部和载具底盘。'),
 ('Cliff|GroundV|Temperate|WeatherLabSlope|NatureProps|Planting|Desert|/terrain/','地形与环境','地表与崖壁','provingground 5 clear','在综合试验场选择丘陵，滚轮拉近岩面与草地的交界。'),
 ('Earth|WorldGrid','地图与模式','世界地图','worldmap 0 clear','世界地图暂时隐藏。开发取景使用 --mode worldmap。'),
 ('DeepOpening|Trench|Seabed|WaterDepth|Marine|OceanDetail|Ocean.nxm','海岸与潮汐','海床与深渊','provingground 7 clear','在综合试验场选择深渊，观察海床的深浅层次。'),
 ('Naval|Wake|Swell|Ship|Hull','单位与战斗','舰船与尾流','fleetlab 0 clear','在舰船实验场观察船体吃水、姿态与水面。'),
 ('WeatherLab|LabGround|ThreeBases','地图与模式','综合试验场','provingground 0 clear','按 4 进入综合试验场，切换观测点，用 F7 展开或收起面板。'),
 ('Snow|Blizzard','综合试验场','雪幕','provingground 2 blizzard','选择峡湾和暴风雪，再切换到晴朗比较。'),
 ('Weather|Wind(?!ow)|Rain|Cloud|Bird|WaterSplash|WaterImpact','综合试验场','天气与风场','provingground 1 rainstorm','在林河切换天气和风向，观察水陆交界。'),
 ('Conquest','地图与模式','征服模式','conquest 0 clear','选中己方部队，检查移动范围和右侧招募信息。'),
 ('Campaign','地图与模式','战役选图','campaign 0 clear','按 2 进入战役列表，选择地图并检查预览。'),
 ('Skirmish|MapSelect|MapCatalog|MapPreview|MapScenario|MapFile','地图与模式','遭遇战','skirmish 0 clear','按 1 打开遭遇战，逐项检查地图、阵营和难度。'),
 ('MainMenu|ShellArt|ClientArt|UiText|Media','地图与模式','菜单与界面','menu 0 clear','从主菜单进入对应页面，检查按钮与文字。'),
 ('Performance|BattleClock|Renderer|Rendering|GameWindow|GameHost|Native','引擎与性能','渲染与性能','provingground 5 clear hud','在对局里按 F9 查看统计，按 F10 切换帧率上限。'),
 ('Building|BuildTab|BuildPlacement|Sidebar|Radar|Structure|Allied|Product|Power|Base','建造与生产','基地与生产侧栏','provingground 0 clear','查看右侧建造栏，选择可用项目并检查放置或生产状态。'),
 ('Vehicle|Voxel|Motion|Unit|Pathfinder|Infantry|GroupControl|Weapon|Projectile|Warhead|Control|Battle|Fog','单位与战斗','单位与指令','motionlab 0 clear','观察不同单位的朝向与动作，再在对局中复现对应指令。'),
 ('Audio|Sound|\\.wav|\\.nxw','引擎与性能','游戏音效','provingground 1 rain','在对应场景中试听触发条件和音量变化。静帧只记录试听环境。'),
 ('rules/|\\.ini','建造与生产','规则与数值','provingground 0 clear','重新进入对局，核对对应单位或建筑的配置是否生效。'),
]
fallback=('','引擎与性能','开发变更','provingground 1 clear','在 Beta 中进入相关场景，复现本次变化并用 F12 补充现场。')
def group(name):
    # 0..23 are the range indices used by PrepareLabView and FocusRange.
    match=re.search(r'LabMountains/(\d+)(?:-|\.)',name,re.I)
    if match and int(match[1])<24:
        index=int(match[1])
        return ('LabMountains','综合试验场',f'山体 {index}',f'provingground {200+index} clear',
                f'检查 {index} 号山体的轮廓、积雪和地表衔接。')
    return next((g for g in groups if re.search(g[0],name,re.I)),fallback)

def migrate_pending(it):
    # Never rewrite completed frames, F12 records or a manually chosen retry.
    if it.get('source')!='自动记录' or it.get('state') not in ('等待抓帧','编译失败') or it.get('manualScene'):
        return
    scene=it.get('scene','')
    name=next(iter(it.get('files',[])),'').partition(' ')[2]
    if scene.startswith('buildings ') or re.search('Wildlife|FoxMotion|WildMotion|LabMountains|WeatherOcean',name,re.I):
        _,cat,_,scene,steps=group(name)
        it.update(cat=cat,steps=steps)
    it['scene']=re.sub('^weatherlab ','provingground ',scene)

def describe(changes):
    batches={}
    for name,action,lines in changes:
        notices=[]
        for line in lines:
            if '@manual ' in line and line.startswith(('/','#',';')):
                notices.append(line.split('@manual ',1)[1])
            elif name=='docs/FEATURES.md' and line.startswith('- '):
                notices.append(line[2:].replace('：','|',1))
        if notices:
            for note in dict.fromkeys(notices):
                parts=[x.strip() for x in note.split('|')]
                _,cat,label,scene,step=group(parts[0]+' '+name)
                title=parts[0][:70]
                desc=parts[1] if len(parts)>1 and parts[1] else note
                yield dict(title=title,cat=cat,body=desc,steps=parts[2] if len(parts)>2 else step,
                           result=parts[3] if len(parts)>3 else '现场画面与说明需核对。',
                           scene=parts[4] if len(parts)>4 else scene,files=[action+' '+name])
        else:
            g=group(name)
            key=(g,Path(name).stem if g==fallback or (action=='新增' and name.endswith('.cs')) else '')
            batches.setdefault(key,[]).append((name,action,lines))
    for ((_,cat,label,scene,step),unit),items in batches.items():
        files=[a+' '+n for n,a,l in items]
        notes=[]; api=[];strings=[]
        for name,action,lines in items:
            for line in lines:
                if line.startswith(('/', ';','# ')) and re.search('[一-龥]',line):
                    s=re.sub('<[^>]+>','',line).strip('/;# ')
                    if len(s)>5: notes.append(s[:160])
                if name.endswith('.ini') and '=' in line and not line.startswith(';'):
                    api.append(line[:60])
                match=re.search(r'\b(?:class|struct|enum|interface|record|void|bool|float|int|string)\s+([A-Z]\w+)',line)
                if match: api.append(match[1])
                strings.extend(re.findall(r'"([^"\n]{0,16}[一-龥][^"\n]{0,18})"',line))
        notes=list(dict.fromkeys(notes));api=list(dict.fromkeys(api));strings=list(dict.fromkeys(strings))
        title=label+' · '+(unit or (strings or api or [Path(items[0][0]).stem])[0])
        body='。'.join(x.rstrip('。') for x in notes[:3])
        if strings:body+=('。' if body else '')+'涉及界面文字「'+'」「'.join(strings[:5])+'」'
        if not body:body='、'.join(a+' '+Path(n).name for n,a,l in items[:4])+'。本次共涉及 '+str(len(items))+' 个文件。'
        if api:body+='\n涉及的代码或参数有 '+'、'.join(api[:7])+'。'
        yield dict(title=title,cat=cat,body=body,steps=step,result='自动选取相关场景。请核对新功能是否已在图中出现。',scene=scene,files=files)
