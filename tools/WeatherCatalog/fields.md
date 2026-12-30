# 天气字段说明源表

此表是导出工具的输入。每个键占一行，末列只列同节内相关的前置开关或正值条件。事件和风柱公共开关由工具补充。默认值和上下限以 Beta 读取器为准。数值快照及接入方法见[调试板数据说明](../../docs/WeatherCatalog/README.md)。

|字段族|分组|键|显示名|单位|含义|前置条件|
|---|---|---|---|---|---|---|
|Weather.Schedule|自动排程|Enabled|自动安排天气|开关|关闭时自动天气逐渐收晴，仍可使用手动预览。||
|Weather.Schedule|自动排程|FirstGapMin|首次最短等待|秒|第一次抽取最短等待，受预警时长约束。|Enabled|
|Weather.Schedule|自动排程|FirstGapMax|首次最长等待|秒|首次等待上限，晴朗中签时延长晴天。|Enabled|
|Weather.Schedule|自动排程|GapMin|最短晴天间隔|秒|天气结束至下一次抽取的最小间隔。|Enabled|
|Weather.Schedule|自动排程|GapMax|最长晴天间隔|秒|天气结束至下一次抽取的最大间隔。|Enabled|
|Weather.Schedule|自动排程|WarningSeconds|提前预警|秒|主天气或伴随天气任一需要预警即预报整组。0 关闭提醒。|Enabled|
|Weather.Schedule|自动排程|Companions|允许伴随天气|开关|同一场主天气只判定一次，命中时同时启用满足地形、时段和地表条件的所有已勾选成员。|Enabled|
|Weather.Schedule|地形限制|VolcanicDry|火山禁普通降水|开关|禁止火山地形上的普通降雨、雪、冰雹和海龙卷，包括手动预览。酸雨单独控制。||
|Weather.Schedule|地形限制|VolcanicAcidRain|允许火山短时酸雨|开关|仅控制火山地形上的酸雨资格。时长与冷却可在酸雨页调整，不放行其他降水。||
|Weather.Schedule|地形限制|OpenWaterCells|海龙卷水格下限|格|以水格为中心的 3×3 范围内至少有多少个可用水格。|Enabled|
|Schedule|自动排程|StartHour|开始时刻|时|当地游戏小时，含起始整点。开始大于结束时跨午夜。两者相同为全天。|Enabled|
|Schedule|自动排程|EndHour|结束时刻|时|当地游戏小时，结束整点起关闭，24 表示当日结束。|Enabled|
|Schedule|自动排程|StartHour.SNO|雪地开始时刻|时|−1 继承通用时段，0 到 23 指定雪地开始整点。|Enabled|
|Schedule|自动排程|EndHour.SNO|雪地结束时刻|时|−1 或 0 继承通用时段，1 到 24 指定雪地结束整点。|Enabled|
|Schedule|自动排程|CooldownSeconds|再次出现冷却|秒|这场天气淡出后，在同一区域再次出现前至少等待的游戏秒数。0 表示没有额外等待。|Enabled|
|Schedule|自动排程|AllDay.VOL|火山地形全天有效|开关|允许该天气在火山地形忽略时段限制，仍检查地形名单与票数。|Enabled|
|Schedule|地形票数|Weight.DES|沙漠票数|票|−1 沿用基础票数，0 禁止在沙漠抽到。须先勾选 DES。|Enabled|
|Schedule|地形票数|Weight.SNO|雪地票数|票|−1 沿用基础票数，0 禁止在雪地抽到。须先勾选 SNO。|Enabled|
|Schedule|地形票数|Weight.VOL|火山票数|票|−1 沿用基础票数，0 禁止在火山地形抽到。须先勾选 VOL。|Enabled|
|Event|自动排程|Enabled|启用天气|开关|关闭后退出随机池，命令行和天气预览按钮也会拦截该天气。||
|Event|自动排程|Theaters|允许出现的地形|地形|以英文逗号分隔。TEM 常温、URB 城市、SNO 雪地、DES 沙漠、VOL 火山。月面保持晴朗。|Enabled|
|Event|自动排程|Weight|基础票数|票|0 关闭所有地形的自动抽取。每次在当时符合条件的天气中按票数占比分配，晴朗中签会延续晴天。|Enabled|
|Event|自动排程|Warn|极端天气预警|开关|启用后会提前预告。预警时长由公共排程器决定。|Enabled|
|Event|自动排程|MinSeconds|最短持续时间|秒|自动排程中单次天气的时长下界。|Enabled|
|Event|自动排程|MaxSeconds|最长持续时间|秒|低于最短持续时间时按最短值处理。|Enabled|
|Event|自动排程|MinIntensity|最低自动强度|比例|自动排程抽取的强度下界。|Enabled|
|Event|自动排程|MaxIntensity|最高自动强度|比例|低于强度下界时按下界处理。|Enabled|
|Event|预览和环境|Preview|预览强度|比例|命令行和天气预览按钮使用此值，自动排程仍按强度区间抽取。|Enabled|
|Event|预览和环境|WaveStrength|目标海况|比例|天气生效后海浪逼近的目标值，0 最平静，1 最强。|Enabled|
|Event|预览和环境|Sound|天气声增益|倍率|调节该天气的持续声，电磁风暴的雷声也受影响。|Enabled|
|Event|局部反馈|Response|局部反馈强度|倍率|风柱和放电附近物体的视觉反馈，不改变物理伤害。|Enabled|
|Event|局部反馈|ResponseRadius|局部反馈半径|投影像素|按 1 倍视角计算。0 关闭范围反馈。|Enabled|
|Vortex|风柱形态|FocusInLab|预览镜头跟随|开关|综合试验场天气预览时对准风柱。前哨手动选点会关闭自动跟随。|Enabled|
|Vortex|风柱形态|Travel|风柱移动速度|投影像素/秒|沿风向移动，受阵风和海岸限制，0 固定中心。|Enabled|
|Vortex|风柱形态|LockToLevel|锁定生成层|开关|每根风柱只沿生成时的台面运动，遇到断崖、坡道或高差沿边偏转。|Enabled|
|Vortex|风柱形态|CliffClearance|离崖距离|格|风柱脚点距崖壁与异层地格的最小间距。设为 0 仍不可跨层。|Enabled,LockToLevel|
|Vortex|风柱形态|Height|风柱基准高度|投影像素|影响柱顶位置、空中拦截高度和风眼曲线。|Enabled|
|Vortex|风柱形态|Rotation|风柱转速|转/秒|正负值控制旋向，0 停止自转。|Enabled|
|Vortex|风柱形态|RiseSeconds|生长与消散时长|秒|单侧渐变时长最多使用本次风柱寿命的 45%。|Enabled|
|Vortex|风柱形态|Lifetime|单根风柱寿命|秒|到期后风柱重新选点，整场天气时长由自动排程决定。|Enabled|
|Vortex|风柱形态|SkirtDensity|底部尘雾密度|倍率|调节根部尘雾与碎屑遮挡。|Enabled|
|Vortex|风柱形态|FlowDetail|旋流细节强度|倍率|调节螺旋细流和机体前景遮挡，不改变卷吸力。|Enabled|
|Electric|电磁风暴|GaleStrength|狂风强度|倍率|调节风幕和飞散物的视觉强度，0 关闭。|Enabled|
|Electric|电磁风暴|ArcStrength|电弧强度|倍率|调节电流和弧光的视觉强度，0 关闭。|Enabled|
|Electric|电磁风暴|DischargeSeconds|主放电间隔|秒|主放电循环，与额外环境落雷分开计时。|Enabled|
|Thunder|落雷和雷声|Lightning|环境落雷|开关|控制闪电和雷声，不造成超级武器伤害。|Enabled|
|Thunder|落雷和雷声|FirstLightning|首道落雷延迟|秒|从本次电磁风暴的落雷计时起点计算。|Enabled,Lightning|
|Thunder|落雷和雷声|LightningMin|最短落雷间隔|秒|两组环境落雷之间的最短等待时间。|Enabled,Lightning|
|Thunder|落雷和雷声|LightningMax|最长落雷间隔|秒|小于最短值时按最短值处理。|Enabled,Lightning|
|Thunder|落雷和雷声|LightningBolts|每组闪电数|道|每组落雷尝试生成的闪电数量，实际数量受选点影响。|Enabled,Lightning|
|Thunder|落雷和雷声|LightningViewChance|镜头内落雷概率|比例|0 到 1 表示 0% 到 100%。|Enabled,Lightning|
|Thunder|落雷和雷声|ThunderGain|雷声增益|倍率|与天气声增益共同决定雷声大小。|Enabled,Lightning|
|Thunder|落雷和雷声|ThunderDelay|雷声基础延迟|秒|雷声延迟还会加上距离衰减项。|Enabled,Lightning|
|Thunder|落雷和雷声|ThunderDistance|雷声传播速度|投影像素/秒|距离除以该值即附加延迟。|Enabled,Lightning|
|Thunder|落雷和雷声|ThunderMaxDelay|雷声延迟上限|秒|限制基础延迟与距离延迟之和。|Enabled,Lightning|
|Impact|交互开关|Interaction|启用风柱交互|开关|控制新卷吸、灼伤、植被破坏和动物受惊。已开始的抛落会继续。||
|Impact|交互开关|LabPlacement|允许手动选点|开关|允许把风柱放到符合地表限制的位置。||
|Impact|交互开关|Vehicles|地面载具受力|开关|地面载具可受风推移或被卷起。||
|Impact|交互开关|Infantry|步兵受力|开关|允许地面步兵参与风柱交互。||
|Impact|交互开关|SurfaceShips|水面舰船受力|开关|水面船只可漂移，潜航单位不受影响。||
|Impact|交互开关|Animals|野生动物受力|开关|启用受惊、滑移、卷吸和灼伤。||
|Impact|交互开关|LiftVehicles|允许载具升空|开关|只控制载具卷升，关闭后仍可受地面气流影响。|Vehicles|
|Impact|交互开关|MoveDisabled|允许失能单位受力|开关|决定瘫痪状态的单位是否也可受风。||
|Impact|地面风场|ForceRadius|地面作用半径|格|外围开始推移和接触。0 关闭地面作用。||
|Impact|地面风场|CoreRadius|地面卷起半径|格|不能超过地面作用半径。0 关闭地面卷升。||
|Impact|地面风场|OrbitRadius|近地旋流参考半径|格|0 取卷起半径，正数不超过卷起半径。||
|Impact|地面风场|PullSpeed|近地向心风速|格/秒|将目标拉向风眼的速度。||
|Impact|地面风场|SwirlSpeed|近地切向风速|格/秒|控制外围环流和卷起时的扰动。||
|Impact|地面风场|DriftSeconds|滑移响应时间|秒|重量为 1 时的速度响应，离开风区后按惯性滑行。||
|Impact|地面风场|EyeRadius|风眼半径系数|比例|相对近地旋流参考半径的风速峰值位置。||
|Impact|地面风场|LiftShear|边缘升力衰减|比例|卷起范围边缘损失的升力比例，飞机也使用。||
|Impact|地面风场|MinForce|交互强度门槛|比例|实际强度低于门槛时停止新受力。||
|Impact|地面风场|LiftWeight|地面卷起重量上限|相对重量|满强度中心可卷起的地面目标重量，边缘另计衰减。||
|Impact|地面风场|InfantryWeight|步兵回退重量|相对重量|无对应型号的抗风覆盖时使用。||
|Impact|地面风场|AnimalWeight|动物回退重量|相对重量|未指定图集或型号重量时使用。||
|Impact|卷升和抛落|LiftHeight|额外升程|投影像素|重量、卷入距离和柱顶高度还会限制实际升程。||
|Impact|卷升和抛落|CarrySeconds|卷吸持续时间|秒|地面物体和飞机共用，风柱消失会提前甩出。||
|Impact|卷升和抛落|FallSeconds|地面物体下落时间|秒|作为地面物体脱离后重力计算的时间基准。||
|Impact|卷升和抛落|ThrowDistance|地面抛出距离|格|与重量、离柱速度和合法落点共同决定最终射程。||
|Impact|卷升和抛落|LandingDamage|落地基础伤害|生命值|按抛出高度与额外升程之比结算。瞬毁单独判断。||
|Impact|卷升和抛落|LandingSearch|落点搜索半径|格|预计落点不可通行时搜索邻近合法位置。||
|Impact|卷升和抛落|LiftCooldown|再次卷吸冷却|秒|幸存目标脱离后，重新可被捕获前的时间。||
|Impact|卷升和抛落|MaxLifted|同时携带上限|个|约束单位携带名额，已阵亡步兵的空中动作也占名额。||
|Impact|飞行器|Aircraft|空中卷吸|开关|按机体实际航高和弯曲风眼判定，不卷停机坪或甲板上的飞机。||
|Impact|飞行器|AircraftRadius|空中捕获半径|格|到当前航高风柱轴线的水平距离，0 关闭。|Aircraft|
|Impact|飞行器|AircraftWeightLimit|飞机重量上限|相对重量|满强度中心的上限，0 关闭。重量越大越难被卷入。|Aircraft|
|Impact|飞行器|AircraftCrash|甩出时失控坠毁|开关|开启时固定翼与飞艇必坠，直升机另判复飞概率。关闭后所有幸存机体均复飞。|Aircraft|
|Impact|飞行器|HelicopterRecoveryChance|直升机复飞率|%|每次捕获仅判定一次。填 60 表示 60%。复飞后保留弹药、原航线和已受伤害。|Aircraft,AircraftCrash|
|Impact|飞行器|AircraftDPS|卷吸期间灼伤|生命值/秒|按强度和实际接触时长结算。0 不持续扣血。|Aircraft|
|Impact|飞行器|AircraftBurnFloor|灼伤保留生命值|生命值|只限制风柱自身的灼伤，外部攻击仍可击毁飞机。|Aircraft,AircraftDPS|
|Impact|飞行器|AircraftEyeFraction|空中风眼比例|比例|切向风速峰值参考半径占空中捕获半径的比例。|Aircraft|
|Impact|飞行器|AircraftPullSpeed|空中向心风速|格/秒|捕获后把飞机带向风眼的速度。|Aircraft|
|Impact|飞行器|AircraftResponseSeconds|机体响应时间|秒|重量为 1 时，速度和姿态受风的响应时间。|Aircraft|
|Impact|飞行器|AircraftClimbFraction|前段上升气流比例|比例|开始外抛前的上升气流比例，随后逐渐增至 1。|Aircraft|
|Impact|飞行器|AircraftEjectSpeed|离柱附加速度|格/秒|沿切向与径向施加的附加速度。|Aircraft|
|Impact|飞行器|AircraftEjectAngle|离柱向外偏角|度|从切线向外偏转，0 沿切线，90 沿半径。|Aircraft|
|Impact|飞行器|AircraftEjectSpin|离柱附加角速度|弧度/秒|只影响失控机体的离柱扭矩，随后接入原有坠毁动作。|Aircraft,AircraftCrash|
|Impact|飞行器|AircraftEjectSeconds|离柱过渡时长|秒|复飞时为拉平时间，失控时为残余气流作用时间。|Aircraft|
|Impact|惯性和姿态|VehicleMomentum|载具动量积分|开关|载具卷入时继承运动速度，甩出后按惯性滑行。|Vehicles,LiftVehicles|
|Impact|惯性和姿态|KeepLandingHeading|保留落地方向|开关|落地后保持车身与炮塔相对方向。|Vehicles,LiftVehicles|
|Impact|惯性和姿态|AirDragSeconds|水平速度响应时间|秒|重量为 1 时的速度响应时间，影响飞机和惯性载具。||
|Impact|惯性和姿态|AirSwirl|切向风速倍率|倍率|调节卷升期间的环流速度。||
|Impact|惯性和姿态|AirGust|阵风扰动|比例|叠加局部风速和方向变化。||
|Impact|惯性和姿态|AirClimb|上升速度倍率|倍率|调节卷升期间的上升气流速度。||
|Impact|惯性和姿态|AirTilt|受力倾斜倍率|倍率|调节受力后的机体和车体倾斜幅度。||
|Impact|惯性和姿态|AirSpeedLimit|水平限速|格/秒|限制风场目标速度以及飞机的离柱附加速度。||
|Impact|惯性和姿态|ShedStart|开始外抛时点|携带时间占比|到此时点开始减弱向心牵引，同时提高飞机上升气流。||
|Impact|惯性和姿态|CoastDrag|甩出后的阻力|每秒|限制地面载具脱离风柱后的水平射程。|Vehicles,LiftVehicles,VehicleMomentum|
|Impact|步兵|FatalInfantry|卷入即阵亡|开关|只在实际卷起人形步兵时判定，外围滑移不触发。|Infantry|
|Impact|步兵|FatalExclude|免除卷入阵亡的型号|型号列表|匹配 ProfileType 或 Type，按步兵注册的生物可单独排除。|Infantry,FatalInfantry|
|Impact|步兵|InfantryVanishAt|人物消失时点|携带时间占比|通用卷起动作持续时间为此值乘以 CarrySeconds。|Infantry,FatalInfantry|
|Impact|步兵|TumbleInfantry|通用翻滚动作|开关|卷入时用尘雾遮挡并切换为通用动作。|Infantry|
|Impact|步兵|TumbleVeil|交接遮挡时长|秒|控制卷起动作与原人物的过渡。|Infantry|
|Impact|步兵|TumbleRate|人物翻转频率|转/秒|控制通用动作的翻转速率。|Infantry|
|Impact|步兵|TumbleExclude|排除通用动作的型号|型号列表|只影响绘制，不控制阵亡判定。|Infantry,TumbleInfantry|
|Impact|载具落姿|RandomLanding|随机落姿|开关|对 CrashTypes 中的非舰船地面车辆启用。|Vehicles,LiftVehicles|
|Impact|载具落姿|CrashTypes|参与随机落姿的型号|型号列表|按载具 ProfileType 匹配。空表没有参与者。|Vehicles,LiftVehicles,RandomLanding|
|Impact|载具落姿|NoseCrash|车头扎地瞬毁|开关|同时满足高度和重量限制时触发。|RandomLanding|
|Impact|载具落姿|RoofCrash|炮塔倒扣瞬毁|开关|同时满足高度和重量限制时触发。|RandomLanding|
|Impact|载具落姿|LandingNoseWeight|车头着地权重|权重|与其余四种落姿按权重归一。|RandomLanding|
|Impact|载具落姿|LandingRoofWeight|车顶着地权重|权重|控制炮塔倒扣的相对概率。|RandomLanding|
|Impact|载具落姿|LandingSideWeight|侧身着地权重|权重|左右两侧共享此权重。|RandomLanding|
|Impact|载具落姿|LandingRearWeight|车尾着地权重|权重|控制尾部着地的相对概率。|RandomLanding|
|Impact|载具落姿|LandingTracksWeight|底盘着地权重|权重|五项权重全为零时按底盘着地。|RandomLanding|
|Impact|载具落姿|LandingScatter|着地角随机偏移|度|在选定落姿周围增加角度偏移。|RandomLanding|
|Impact|载具落姿|SettleSeconds|幸存车辆扶正时长|秒|车辆触地后恢复正常姿态的时间。|RandomLanding|
|Impact|载具落姿|LandingBounce|着地回弹高度|投影像素|调节触地后车体抬起的幅度。|RandomLanding|
|Impact|载具落姿|CrashWeight|瞬毁重量上限|相对重量|重量不超过该值才可瞬毁。0 关闭瞬毁。|RandomLanding|
|Impact|载具落姿|CrashHeight|瞬毁最低抛出高度|投影像素|低于此高度只按实际落地伤害结算。|RandomLanding,CrashWeight|
|Impact|载具落姿|CrashSize|触地爆炸大小|倍率|控制落地爆炸的显示尺寸。|RandomLanding|
|Impact|载具落姿|CrashSeconds|触地爆炸时长|秒|控制落地爆炸的持续时间。|RandomLanding|
|Impact|燃烧和灰烬|AirBurnOnly|生物仅在空中受热|开关|生物被卷起并达到指定高度后才开始灼伤。||
|Impact|燃烧和灰烬|BurnHeight|生物开始灼伤的高度|升程占比|相对于可达升程的比例。|AirBurnOnly|
|Impact|燃烧和灰烬|BurnToAsh|烧成灰烬|开关|火焰致死的生物和燃烧的植被采用灰烬效果。||
|Impact|燃烧和灰烬|AshSeconds|灰烬持续时间|秒|燃烧成灰后的消散时间。|BurnToAsh|
|Impact|燃烧和灰烬|AshMarkSeconds|地面灰痕停留时间|秒|地面燃尽时留下的灰痕，0 不保留。|BurnToAsh|
|Impact|燃烧和灰烬|ContactDPS|接触灼伤|生命值/秒|按局部风力计伤。载具可另设数值。||
|Impact|燃烧和灰烬|BurnSeconds|离开后的余火时长|秒|通用受热路径在接触时刷新该时长。||
|Impact|燃烧和灰烬|BurnDPS|余火伤害|生命值/秒|目标离开火区后按积热量持续扣血。||
|Impact|燃烧和灰烬|VehicleContactDPS|载具接触灼伤|生命值/秒|负数沿用 ContactDPS，0 关闭载具接触伤害。|Vehicles|
|Impact|燃烧和灰烬|VehicleBurnSeconds|载具单次燃烧时长|秒|负数沿用通用余火。非负时从点燃起计时，接触期间也消耗时长。|Vehicles|
|Impact|动物|PanicRadius|动物受惊半径|格|进入范围后可触发逃离反应。|Animals|
|Impact|动物|PanicInterval|受惊间隔|秒|同一动物群两次触发受惊的间隔。|Animals|
|Impact|动物|AnimalHealth|旧版动物生命值|生命值|解析器仍接收此字段，当前野生动物受伤读取各自单位生命值。|Animals|
|Impact|植被和地表|UprootTrees|拔起树木|开关|允许风柱破坏作用范围内已登记的树木。||
|Impact|植被和地表|LooseCover|破坏松散覆盖物|开关|允许撕碎可移动的灌丛等覆盖物。||
|Impact|植被和地表|BreakForce|折断风力门槛|比例|倾倒期间记录的局部上升气流峰值须达到此值。||
|Impact|植被和地表|WoodPieces|空中木段数量|段|0 关闭木段分解，灌丛使用撕碎效果。||
|Impact|植被和地表|BreakHeight|折断或燃尽高度|升程占比|按每株植物可达到的高度计算。||
|Impact|植被和地表|FragmentSeconds|空中碎屑时长|秒|控制木段和灌丛碎片的消散时间。||
|Impact|植被和地表|StripNearest|优先破坏近处植被|开关|达到每批上限后优先保留靠近风柱的候选。||
|Impact|植被和地表|StripRadius|植被破坏半径|格|实际搜索半径乘以强度平方根，0 关闭。||
|Impact|植被和地表|StripInterval|植被扫描间隔|秒|每两轮植被搜索之间的时间。||
|Impact|植被和地表|StripCount|每批植被上限|株|每轮最多处理的植物数，0 关闭。||
|Impact|植被和地表|TrailSeconds|地表风痕时长|秒|控制风柱移动留下的表面痕迹，0 关闭。||
|Weather.View|风向和镜头|WindResponseSeconds|风向响应时间|秒|切换方向后，平滑风速达到新目标 90% 所需的时间。||
|Weather.View|风向和镜头|LensStrength|镜头附着物强度|倍率|控制镜头雨滴、薄霜、沙粒和风沙雪雾柔化。0 关闭。||
|Weather.WindLoad|抗风惯性|Bias|惯性修正量|相对重量|以重量 1 为基准，减缓极轻物体响应差异。||
|Weather.WindLoad|抗风惯性|AnimalDrift|动物滑移速度|倍率|野生动物在地面受力时的速度倍率。||
|Weather.WindLoad|抗风惯性|HeightLoss|重量导致的升程损失|比例|重量接近卷起上限时，额外升程的最大损失比例。||
|Weather.WindLoad|抗风惯性|ThrowLoss|重量导致的抛出衰减|比例|重量接近上限时，甩出速度或射程的最大衰减比例。||
|Weather.WindLoad|抗风惯性|SpinLoss|重量导致的转速衰减|比例|重量接近上限时，绕风眼转动的最大衰减比例。||
|Weather.TreeFall|树木倒伏|Gravity|倒伏重力加速度|投影像素/秒²|控制树干倒下的加速度。||
|Weather.TreeFall|树木倒伏|Gust|风致加速度|投影像素/秒²|控制阵风加快倒伏的程度。||
|Weather.TreeFall|树木倒伏|Bounce|触地回弹比例|比例|触地后反向角速度占触地前角速度的比例。||
|Weather.TreeFall|树木倒伏|PullAngle|卷起最小倾角|度|树根失稳后达到此倾角才允许拔起。||
|Weather.TreeFall|树木倒伏|ShrubHeight|灌木高度上限|投影像素|低于该可见高度的树材质按低矮灌木处理。||
|Weather.TreeFall|树木倒伏|TreeLoad|整树载荷|比例|占本风柱升力上限的比例。||
|Weather.TreeFall|树木倒伏|BrushLoad|灌丛载荷|比例|低矮植被占本风柱升力上限的比例。||
|Weather.TreeFall|树木倒伏|RestSeconds|倒木停留时间|秒|倒地后保持可见的时间，不影响清障时刻。||
|Weather.TreeFall|树木倒伏|FadeSeconds|倒木淡出时间|秒|倒木停留结束后逐渐隐去的时间。||
|NexClouds|晴天云影|Enabled|云影总开关|开关|需当前画质启用云影。0 关闭，1 开启。||
|NexClouds|晴天云影|Coverage|基础云团数量|倍率|控制晴天云团密度。||
|NexClouds|晴天云影|Variation|云量起伏|比例|调节云区与局部晴空之间的差异。||
|NexClouds|晴天云影|PatchSpan|局部云区尺度|投影像素|尺寸越大，连片云区越大。||
|NexClouds|晴天云影|ChangeSeconds|云量变化时间|秒|局部云量变化的时间尺度。||
|NexClouds|晴天云影|ClearFade|转晴渐入时长|秒|天气放晴后云影重新显现的时间。||
|NexClouds|晴天云影|RestSeconds|消散后最长等待|秒|一片云消散后的最长随机等待时间。||
|NexClouds|晴天云影|WindStretch|顺风拉伸|比例|沿风向拉伸云边的强度。||
|NexClouds|晴天云影|TrailChance|长条云比例|比例|首先分配为长条云的比例。||
|NexClouds|晴天云影|ThinChance|薄云条件比例|比例|从未分配为长条云的云团中抽取。||
|NexClouds|晴天云影|FragmentChance|碎云条件比例|比例|从剩余云团中抽取碎云，余下为积云。||
|NexClouds|晴天云影|VeilDensity|高空薄云密度|比例|超高画质下，高空薄云相对于基础云的数量。||
|NexClouds|晴天云影|VeilSpeed|高空薄云速度|倍率|高空薄云相对风速的倍率。|VeilDensity|
|NexClouds|晴天云影|VeilAlpha|高空薄云厚度|倍率|控制高空薄云的透明度。|VeilDensity|
|NexClouds|晴天云影|ShadowStrength|云影强度|倍率|调节地面云影明暗。||
|NexClouds|晴天云影|ObjectResponse|直射光与投影衰减|比例|厚云对物体直射光和阴影的最大衰减。||
|NexClouds|晴天云影|Relief|山地投影响应|倍率|地形高差对云影投射的影响，0 关闭。||
|NexClouds|穿云光|ShaftStrength|穿云光亮度|倍率|光束亮度倍率。||
|NexClouds|穿云光|SunTrack|跟随太阳方向|开关|0 固定光束，1 随昼夜调整方向、长度和色温。||
|NexClouds|穿云光|MaxSlope|晨昏光束斜率|比值|水平偏移量除以垂直距离。|SunTrack|
|NexClouds|穿云光|NoonLength|正午光束长度|投影像素|太阳高悬时的光束长度。|SunTrack|
|NexClouds|穿云光|HorizonLength|晨昏光束长度|投影像素|太阳接近地平线时的光束长度。|SunTrack|
|NexClouds|穿云光|FanSpread|光束展开斜率|比值|超高画质下，强光束向两侧展开的斜率。||
|NexClouds|穿云光|DustCount|微尘候选数|粒/百万投影像素|超高画质下的微尘候选密度，0 关闭。||
|NexClouds|穿云光|DustOpacity|微尘不透明度|比例|光束内微尘的不透明度上限。|DustCount|
|NexClouds|云图更新|BakeHz|高档云图更新上限|次/秒|高与超高画质的云图烘焙频率上限。||
|NexClouds|云图更新|MediumHz|中档云图更新上限|次/秒|中画质的云图烘焙频率上限。||
|NexClouds|云图更新|Seed|云团分布种子|整数|0 每局随机，正整数用于复现同一云团分布。||
|AlliedRadar|雷达气象响应|Enabled|盟军雷达显示开关|开关|盟军雷达通用设置。修改也会影响非天气显示。||
|AlliedRadar|雷达气象响应|JamMs|干扰建立时间|毫秒|雷达干扰画面的建立时长，也影响手动干扰。||
|AlliedRadar|雷达气象响应|DropPct|干扰强度门槛|%|进入掉线脉冲或持续干扰状态的天气强度百分比。||
|AlliedRadar|雷达气象响应|StormMs|掉线循环周期|毫秒|Storm 信号的一个完整循环。||
|AlliedRadar|雷达气象响应|FirstAtMs|首次掉线起点|毫秒|相对本周期起点。超过周期时相应脉冲不会出现。||
|AlliedRadar|雷达气象响应|FirstForMs|首次掉线时长|毫秒|0 禁用第一次掉线。||
|AlliedRadar|雷达气象响应|SecondAtMs|第二次掉线起点|毫秒|相对本周期起点。超过周期时相应脉冲不会出现。||
|AlliedRadar|雷达气象响应|SecondForMs|第二次掉线时长|毫秒|0 禁用第二次掉线。||
|AlliedAvionics|气象界面|AllowWeatherControl|航电手动天气控制|开关|开放航电气象栏的手动天气选项。||
|AlliedAvionics|气象界面|KeyWeather|气象栏快捷键|Windows VK|切换气象栏展开和收起，0 禁用该快捷键。||
|AlliedAvionics|气象界面|RailShortcuts|气象快捷入口位置|开关|开启后天气和标记入口并入资金栏，关闭后使用浮动按钮。||
|AlliedAvionics|气象界面|PanelSlideMs|航电面板过渡时间|毫秒|影响气象栏、指令栏和生产总览的展开与收起。||
|AlliedConsole|气象界面|WeatherTint|雷达天气染色|开关|开启后雷达画面随当前天气改变色调。||
|AlliedDrawer|气象界面|WeatherGlass|抽屉雷达天气层|开关|控制抽屉式雷达的气象覆盖效果。||
|OceanOptics|海面天气响应|Swell|海面涌浪|倍率|海面表现通用倍率，满强度目标值见天气总览的 waveTarget。||
|OceanOptics|海面天气响应|Whitecaps|风浪白沫|倍率|控制环境白浪的强度。||
|OceanOptics|海面天气响应|FoamDrift|风驱泡沫漂移|倍率|控制风对环境白沫和尾迹泡沫的输运。||
|OceanOptics|海面天气响应|ShoreBreak|拍岸浪强度|倍率|0 关闭拍岸浪并保留基础潮汐。||
|InlandWater|内陆水面响应|LakeWind|湖面风纹|倍率|风吹湖面和池塘时的细纹强度。||
|InlandWater|内陆水面响应|Highlights|内陆水面天气高光|比例|控制天气高光在内陆水面的保留比例。||
|InlandWater|内陆水面响应|UrbanWaves|城市河道短波|倍率|影响城市淡水水面的短波表现。||
|AlliedAvionics|气象界面|TacticalKeys|战术快捷键总开关|开关|关闭后航电天气快捷键也停止响应。||
|Frontier|前哨局部大气|AshDensity|前哨基础喷灰密度|%|前哨火山烟气浓度。烬冠布局还会读取该图独立的覆盖值。||
