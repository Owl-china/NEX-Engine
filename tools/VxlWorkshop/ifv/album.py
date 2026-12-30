"""Portable, still-image review gallery. Run via runner.py after orthographic boards and photos."""
from config import out, pkg, tags, titles
from framing import SCANS
from album_base import create

cards=[]
groups={}
models={}
def group(name):
    groups[name]=len(cards)
def add(card,mode=None):
    if mode is not None:
        models[len(cards)]='IFV_'+tags[mode]+'.glb'
    cards.append(card)

group('车辆')
add(('四种换装','IFV_Overview','一副底盘，四种原版换装','选择右侧条目查看各构型。点击画面放大，按左右键切换。'))
for i,explanation in enumerate([
    '两组发射舱随耳轴整体俯仰，中央光电头随架运动。下方压力座与车顶座圈同轴。',
    '圆形机枪外有开孔护筒。方框支架、柔性护罩和分瓣锥塔分别承担安装、密封与防护。',
    '双板支臂有独立销轴、可拆护箍和检修口。活动爪指内侧布置齿板，开口保持通透。',
    '低矮圆顶保留四组纵向外设，镜片和散热器仍为固定色。']):
    add((f'{i:02}  '+titles[i+1],f'IFV_{i:02}',titles[i+1]+'  /  炭黑所属色',explanation),i)
add(('04  六轮底盘','IFV_Hull','共用底盘和上装接口','前轮转向与轮胎滚动分开。五个 Blender 场景链接同一套底盘。'))
add(('车尾和后门','IFV_Hull_Rear','后门、灯组与散热舱','左右牵引点、挡泥板、折叠踏板和散热百叶各自安装在车体上。'))
add(('发射架背面','IFV_00_Rear','发射架背面','检查双舱尾盖、回转座与后部检修空间的关系。'),0)
add(('低机位','IFV_00_Low','前轮转向与俯仰演示','低机位检查轮胎接地、前灯保护架、前轮间隙和发射架下方空间。'),0)

group('所属色')
for mode,name in enumerate(titles[1:]):
    add((name+' · 对照',f'IFV_{mode:02}',name+'  /  所属色切换',
         '拖动分界线查看同一角度下的两种涂装。固定漆、识别字样、镜片与灯具保持不变。',f'IFV_{mode:02}_Blue','炭黑','盟军蓝'),mode)
group('近景')
for name,k,mode,caption in [
    ('驾驶室','Front',None,'挡风玻璃、压条、雨刮和观察窗。'),
    ('轮胎和轮毂','Wheels',None,'胎纹、压圈、螺栓和胎壁与轮眉的留空。'),
    ('动力舱','Engine',None,'独立风扇罩、检修面板、绑带与工具包。'),
    ('发射筒口','Pods',0,'方形舱体和八个圆形筒口各自保留其截面。'),
    ('机枪护套','Gun',1,'观察开孔护筒、枪口、柔性罩和外框。'),
    ('维修臂转轴','Arm',2,'下臂双板、外置管路、肘轴和腕节沿实际支点连接。'),
    ('夹爪','Claw',2,'上下两片夹爪分别安装齿板与工作面。'),
    ('高科技塔','Tech',3,'圆顶沿弧面分片，设备箱按座圈布置。')]:
    add((name,'Study/'+k,name,caption),mode)
if (out/'Lighting/3_soft_Blue.png').is_file():
    group('布光')
    for mode,name in enumerate(titles[1:]):
        for variant,color in [('Charcoal','炭黑'),('Blue','盟军蓝')]:
            code='Lighting/'+str(mode)
            add((name+' · '+color,code+'_soft_'+variant,name+'  /  同一涂装，两种光线',
                 '光线改变时观察漆面、裸金属与橡胶的高光宽度和色差。相机、模型、涂装相同。',code+'_day_'+variant,'棚内柔光','室外日光'),mode)
groups['三视图']=len(cards)
labels=[*titles,'导弹整车','机枪整车','维修整车','高科技整车']
for j,k in enumerate(SCANS):
    mode=None if j==0 else (j-1)%4
    add(('复核 · '+labels[j],'Audit/Views_'+k,'同尺度复核  /  '+labels[j],
         '左起为原件、主体、成品及差异。橙色仅在原件中，薄荷绿仅在新模型中。左栏分别列出主体和成品的交并比。'),mode)
if (out/'Audit/Arm_Iteration.png').is_file():
    add(('维修臂调整','Audit/Arm_Iteration','从侧面复查手臂的安装',
         '同步移动臂根与肘轴，给双板增厚。单独看维修臂，更容易发现车体遮住的偏移。'),2)
if (out/'Audit/Materials.png').is_file():
    add(('七套贴图','Audit/Materials','七套 4K 图集',
         '前三套服务于共用底盘，其余四套各对应一个上装。这里是缩略图，原始贴图见完整包。'))
group('原件')
for j,k in enumerate(SCANS):
    add(('原件 · '+labels[j],'Source/FV_'+k,'原件三视图  /  '+labels[j],
         '上排为 unittem 原色，下排将原始所属色带映射为盟军蓝。橙色十字表示共用装配参考位置。'))
create(out,pkg/'IFV_01_Preview.html','多功能步兵车','FV 01','Blender 5.1　/　离线渲染　/　四个上装与共用六轮底盘',
       'IFV_01.blend','IFV_00_Missile.glb',cards,groups,models)
