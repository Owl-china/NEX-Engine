# Beta 单位数据与操作

[盟苏完整对照与例外](OriginalParity.md) · [按编号、名称和词条查询](OriginalParity.html) · [CSV](OriginalParity.csv)

## 修改哪一份

| 文件 | 用途 |
| --- | --- |
| [OriginalUnits.beta.ini](../rules/OriginalUnits.beta.ini) | 项目原版资料的单位快照、武器、弹体、弹头及导弹载荷。保留原始编号、原始量纲和原有槽位。 |
| [OriginalBuildings.beta.ini](../rules/OriginalBuildings.beta.ini) | 原版盟苏建筑、地基尺寸、关联武器、全局参数和七项超武及支援。 |
| [rulesmd.beta.ini](../rules/rulesmd.beta.ini) | 本地映射、运动、飞行、技能和差异项。日常调参在这里覆盖单个键即可。 |
| [rulesmd.ini](../rules/rulesmd.ini) | 各版共用的建筑、辅助规则和本地武器、弹道。 |
| [KeyCommands.ini](../rules/KeyCommands.ini) | 战场按键和点选、框选行为。 |

Beta 载入时先过滤基础资源包中会重复绑定的单位和被排除单位的专属武器，再读取工程共用层。原版单位快照与 Beta 覆盖层逐键合并后统一解析所有关联。段名和键名忽略大小写。同名段的后一个值覆盖前一个同名键，段名后的行内注释不会让下一段串到上一段。

修改工程中的 rules 后，重新构建 Beta 并重启。单位表先查工作目录的 rules，再查程序目录的 rules。按键设置读取程序目录的 rules。OriginalUnits、OriginalBuildings 与 rulesmd 三份 Beta 文件应一起保留，缺少配套文件时会提示。数据表加载不依赖正在挂载的媒体库，实际模型、音效和动画仍需要相应资源。Alpha 沿用共用规则。

## 中立动物步兵

23 个本地型号在 [rulesmd.beta.ini](../rules/rulesmd.beta.ini) 的 [NexUnitVariants] 继承 COW，归入 InfantryTypes。原版 COW、JOSH、ALL 的槽位保持不变。赤狐 NXREDFOX、雌梅花鹿 NXSIKADOE、雄梅花鹿 NXSIKASTAG、野鸭 NXMALLARD 等可在地图 [Infantry] 使用 Neutral 归属。放置点必须匹配栖息地，预置个体先占用地图预算，野鸭和鱼群只使用内陆淡水。沿用地图的动物总量与显示开关。

- 单位段 Wildlife=yes 启用中立群体控制，未指定时默认关闭。Strength 为生命值，Speed 按 [NexMotion] 换算逃跑速度，WalkSpeed 为格/秒。每种动物的默认值见对应单位段。Crushable 控制碾压，抗风重量按 [Weather.Weight.Infantry] 配置。
- WildArea 可设 Forest、Meadow、Desert、Snow、Fresh、Bank。WildLimit 为每图自动刷新上限，0 关闭自动投放。WildMin 和 WildMax 设定每群期望最小只数和上限。WildDelay 是补位等待秒数，之后仍检查视野和空位。
- [artmd.ini](../rules/artmd.ini) 同名段 Image 对应 NXA 图集，Sequence 指向动作段。每行依次为起帧、每方向帧数和方向步长。方向步长应与图集每方向的总帧数一致。species.json 保留烘焙信息、步幅、时长及比例。缺失或越界的动作会报告对应型号并跳过该物种。
- GameWorld.AllUnits 包含所有单位，NeutralInfantry 仅含中立动物，Units 保留原作战队列。动物由生态控制器移动和绘制，承受直接和范围伤害，无武器，不生产、不占作战位置，不参与自动索敌。
- 动物单位段 Selectable=yes 允许点选查看血量，Targetable=yes 允许武器点名。双击同种动物可选中视野内同型号个体。先选己方部队再左击动物，按武器的步兵目标规则开火。Insignificant=yes 的动物不给予击杀经验。
- [UnitPicking] 的 WildlifeBoxSelect 默认 yes，拖框优先选己方，无己方时选框中动物。WildlifeAlphaThreshold 默认 96，WildlifeBlackThreshold 默认 8，范围均为 0–254。透明度通道不高于前者或三个颜色通道均不高于后者的像素不参与拾取。血条复用 [UnitHealthBar] 的 Height.型号，单位为 1 倍缩放像素。

## 选中与移出

按住 Shift 点单位，或按住 Shift 用左键拖框。以手势前的队伍为准，已选中的命中单位退出，未选中的命中单位加入，框外成员保持原状。重复命中同一对象只切换一次。允许移出最后一个成员。Shift 点空地或框空保留队伍。普通选择、Ctrl 强制攻击和编队标签沿用已有操作。

[Battle] 下的开关缺省为 yes。可写 yes / true / 1 或 no / false / 0。

| 键 | 默认 | 用途 |
| --- | --- | --- |
| ShiftToggleClick | yes | Shift 点选反选。关闭后只追加。 |
| ShiftToggleBox | yes | Shift 框选反选。关闭后只追加。 |
| KeepSelectionShift | yes | 左键按下时已按 Shift，先松开 Shift 仍保留这次手势。关闭时按结束时的键态处理。 |

## 范围与排除

数据来自项目既有 YR 资源的 rulesmd.ini，并核对基础版 rules.ini 的三张类型表。157 个编号中有 133 个实体，包含步兵类 56、载具类 67、飞行器类 10。以原版类型表分类，步兵含平民和动物，载具含舰船及部分飞行器，飞行器含导弹子体。隐藏、任务和旧测试定义保留，不会据此给生产栏增加 133 个按钮。

- 按所属国家、允许与排除国家、阵营前置排除 21 个尤里专属编号。完整列表在 [NexExcludedUnits]。YURI 的前置为 YABRCK,NAPSIS。
- YDUM、APACHE 只有列表编号，原版没有可用实体段。DeathDummy 只保留死亡武器引用。
- 非尤里单位所用的共享定义保留。例如 PTROOP 使用 MindControl，FV 的 Virus 是弹头。没有注册 VIRUS 步兵或加载尤里专属 SuperMindControl。
- ORCA_CV、BEAG_CV 是两个本地舰载改型，继承基础机型并沿用甲板管理，不计入 133。
- 原始实体段共 5,773 个键值，快照保留 5,549 个。224 个旧运动控制项由本引擎代管。关联到 147 个武器、35 个弹体和 74 个弹头引用，其中 Special 为空引用，已剔除同名阵营段。

## 查找和覆盖单位

普通段名与原版编号相同，运行时类型默认将编号转为小写。原始编号、覆盖段和运行时类型不同的情况如下。

| 原始编号 | 覆盖段 | 运行时类型 |
| --- | --- | --- |
| E1 / E2 | E1 / E2 | gi / cons |
| MTNK / APOC | GTNK / APOC | gtnk / mtnk |
| CMIN / HARV | HARV / WARMINER | harv / warminer |
| MGTK / SREF / BFRT | MGTK / SREF / BFRT | mirage / prism / bfort |
| V3ROCKET | V3BODY | v3rocket |

[NexUnitTypes] 管理运行时代号，[NexUnitSections] 管理覆盖段，[NexUnitVariants] 管理继承关系。地图原始编号明确时优先按编号生成。[NexFactionProfiles] 根据共享入口和阵营查找实际资料，[NexUnitRoles] 保持本地操作入口。例如苏军的 harv、engineer、adog 分别读取 warminer、sengineer、dog。语音和表现按实际资料查找。

要调整夜鹰高度，在 [SHAD] 改 FlightAltitude。要改灰熊生命，在 [GTNK] 写 Strength。要调整恐怖分子伤害，在 [TerrorBomb] 写 Damage。要改爆炸范围，在 [TerrorBombWH] 写 CellSpread。无需复制整个原版段。武器位可以填 none 或 <none> 清空。

## 原版数值、换算和引擎设置

| 范围 | 采用方式 |
| --- | --- |
| 基础数值 | Strength、Sight、Size、SizeLimit、Passengers、Storage 及已有生产项的 Cost 等沿用原始数据。Sight 可为 0。价格仍会经过本地经济修正。 |
| 生产 | 正数 BuildLimit 统计场上与队列。建造时长按原版造价、工期倍率、电力与工厂数分阶段计算。读取原版前置组和渗透要求，合并同阵营各国特色单位。 |
| 运动 | [NexMotion] FramesPerSecond 默认为 45，范围 1 至 120。Speed 取 0 至 100 的整数，乘 256 除 100 后向下取整，单帧最多 255，再按每格 256 换算。ROT 取 0 至 127，每圈 256 方向。 |
| 武器 | Primary、Secondary、Elite 系列、WeaponN、OccupyWeapon、EliteOccupyWeapon、DeathWeapon 等按实际槽位绑定。Damage、Range、MinimumRange、Burst、Projectile、Warhead 读武器段。ROF 按每秒 15 战斗帧换算。 |
| 护甲和弹头 | [NexUnitArmor] 把原版 Armor 依次映射到 Verses 的 11 列。CellSpread 以格计，PercentAtMax 表示半径边缘伤害比例。 |
| 武器操作 | Targets、DeployTargets 使用引擎目标类别。AntiAirSecondary 控制对空切换，FireOnMove 控制行进开火。RollingTurnDegrees 限 0 至 45 度，FireWindup 和 FireRecovery 限 0 至 2 秒。 |
| 飞行 | 用 Helicopter、FlightAltitude、JetHeight、Hover 及本地寻路与起降流程。高度为格。旧 Locomotor、Jumpjet 系列、BalloonHover、HoverAttack、PitchSpeed、PitchAngle 不重复加载。保留 JUMPJET 飞行兵本身。 |
| 弹仓和甲板 | [NexAircraftStores] 配置机型的对空武器，AirAmmo 为独立对空弹数。SHAD 的 Ammo=-1 表示无限机炮。母舰自带黄蜂与鱼鹰使用原版机型及补给时间，玩家自购舰载改型仍用 NEX 甲板。 |
| 导弹 | [NexRocketLaunchers] 依次指定伤害前缀、飞行弹体、普通弹头、精英弹头。General 提供 V3 和无畏级普通及精英载荷，OriginalRocketDamage 用于旧版单表兼容。子体可以被防空武器击落。 |
| 技能和资源 | [NexAbilities] 统一管理技能和返矿参数。EliteRank 默认 2。RefineryUnloadRange 默认为 1.5 格，RefineryRetrySeconds 默认为 1 秒，两者应为非负有限数。 |
| 表现 | 读取模型引用、VoiceSelect、VoiceMove、VoiceAttack、DieSound、MoveSound 等。VoiceHarvest 和 VoiceEnter 对应手动采矿与交货，VoiceCapture 对应工程师占领，VoiceSecondaryWeaponAttack 对应直升机落地副炮。遥控坦克的停机选择和电力变化由 VoiceSelectDeactivated、DeactivateSound、ActivateSound 控制。未配置的指令语音沿用通用回应。现有挂点、美术覆盖、音效库和画质分级继续生效。 |

原版前置、军衔、建筑防御与支援已接入 Beta。伊文炸弹、寄生、鲍里斯空袭、辐射、声呐和反击使用专用规则和测试。保留原始键值不代表每个历史机制均已实现。旧 AI 权重、部分任务、动画与扩展字段仍供查阅。国别入口按阵营合并。

## 复核

在项目根目录运行 `dotnet run --project Nex.Tests -c Beta`。可将环境变量 `RA2_DIR` 指向已有资源目录，或留空验证无媒体的规则加载。

- [TERROR] 的 Strength=75，Primary 与 DeathWeapon 同为 TerrorBomb。射程 1.5 格，基础伤害 225，半径 2 格，边缘伤害比例 0.5。攻击自爆和被击毙都只结算一次，地面爆炸不命中飞行单位。
- [SCHP] 飞行时用机炮，手动降落后切换 160mm，起飞恢复机炮。SHAD 使用 3.5 格原生悬停。
- 盟军矿车仓容 20，超时空返矿。苏军矿车仓容 40，走道路返矿，可受令使用 20mmRapid。
- E1 和 E2 驻军后按军衔分别读取普通或精英驻军武器。普通、精英美国大兵的基础伤害分别为 30、40，动员兵为 20、30。
- 选中甲和乙，Shift 框住乙和丙，结果为甲和丙。再 Shift 点甲，结果只剩丙。Shift 框空保持丙，Shift 点丙清空队伍。
