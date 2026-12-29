# Beta 单位死亡行为 DeathTypes

## 从这里开始

编辑工程的 INI 并重新启动 Beta。查找时先读工作目录的 rules，再读程序目录的 rules。武器规则先于死亡行为加载。存在 DeathTypes.ini 时优先使用其中的完整行为表，不会再混入旧 JSON 中的同名条目。两个目录都没有这个 INI 时，兼容读取原 DeathTypes.json。两者都缺失时使用内嵌默认 INI。

| 配置 | 职责 |
| --- | --- |
| [DeathTypes.ini](../rules/DeathTypes.ini) | [Bindings] 分配类型池，[Defaults] 设通用物理标签，[Type.A] 等写十种预设和旋翼机参数 |
| [DeathConditions.ini](../rules/DeathConditions.ini) | 根据致死来源、方向、弹头、伤害、过量比例和高度选择加权池。见[条件说明](DeathConditions.md) |
| [CrashSurfaces.ini](../rules/CrashSurfaces.ini) | 定义环境响应、反弹、摩擦、碰撞伤害和水面沉降。见[接触面说明](CrashSurfaces.md) |
| [DeathEvents.ini](../rules/DeathEvents.ini) | 配置 11 种时机、动作、概率、延时与次数。见[事件说明](DeathEvents.md) |

## 复用类型

在 [Bindings] 中把单位内部 ID 绑定到类型名。数组改为逗号分隔的名称。下例给入侵者绑定 Retaliate，example_jet 是占位 ID。示例会改变战斗伤害，未在默认表中启用。请将条目加入现有段，避免出现两个同名段。

```ini
[Bindings]
$fixed=A,B,C,D,F,G,H,I,J,K
$rotor=Rotor
orca=Retaliate
example_jet=Retaliate,D,D

[Type.Retaliate]
Base=D
Fall.RollRate=0.8
Fall.Drag=0.42
Fragments.Restitution=0.15
OnDeath.1.Animation=s_bang48
OnDeath.1.Scale=0.75
OnDeath.1.Duration=1.2
OnDeath.2.Weapon=OrcaMissile
OnDeath.2.Target=Killer
OnImpact.1.Animation=Explosion
OnImpact.1.Scale=1.1
OnImpact.2.Weapon=OrcaBomb
OnImpact.2.Target=DeathPosition
OnImpact.3.Weapon=OrcaBomb
OnImpact.3.Target=ImpactPosition
```

Release、OnDeath、OnImpact 各自从 1 连续编号，编号首次出现按升序排列。同一编号可拆为多行，列表写 `Release=[]` 即可清空。可选数值如 `Fall.Bank=null` 表示解除继承的倾角控制。采用 `Base` 时先继承父类型，物理标签按字段覆盖，列表整组替换。[Defaults] 只给根类型提供默认值。

- 类型名和单位 ID 忽略大小写。INI 字段名忽略大小写。精确单位 ID 优先，其次才为空中的飞机选择分类。固定翼默认使用十种类型，旋翼机使用独立的 Rotor 参数，保留原先 C 的旋翼机表现。未绑定的地面单位及已停靠飞机保持旧流程。
- 池中每项占一个抽选位置，重复可以增权。同一单位编号在相同配置下稳定复现。上例的 example_jet 仅为占位 ID。
- `Base` 可引用另一类型。Fall、Fragments 按字段覆盖，Release、OnDeath、OnImpact 整组替换，空数组清空父项。改为非 Scheduled 类型时请同时清空继承的 Release。循环继承、错误标签、空池、缺失引用会阻止错误配置生效。
- 若已有旧的 FlightCrash.json，把 Modes 字符串拆为逗号分隔的列表放到 Bindings，并从旧文件删去 Modes。几何与机型参数仍在 [FlightCrash.json](../rules/FlightCrash.json)。

## 时间与目标

阵亡时固定死亡类型、生前世界坐标和致命伤来源。OnDeath 在这一帧结算，OnImpact 在最后一次触地并结束滑行后结算。每个阶段执行一次，按列表顺序提交。地面单位如需死亡动画或死亡武器也可直接绑定，此时两阶段在同一帧先后执行。已绑定的单位用新配置接管旧载具火球和 DeathExplosion 自爆。步兵保留原始倒地序列，附加动画按动作生成。

| 字段 | 用途 |
| --- | --- |
| Animation | Explosion 为内置复合爆炸，Impact 为内置命中火花，也可填写资源库内的 SHP 名，如 s_bang48。缺图时回退到命中动画 |
| Scale、Duration | 画面缩放倍率和特效保留秒数。未写 Scale 沿用引擎按尺寸选择的缩放。Duration 默认 2.4，动画按原帧率播放 |
| Size、SpeedScale | 特效尺寸与撞击速度增益，默认 1 和 0。尺寸增量最高 0.9 |
| Weapon | rulesmd 中有 Damage 的已注册武器名。沿用 Burst、Projectile、Warhead、护甲和范围伤害。事件触发时一次性发射，不消耗生前弹药，不做常规索敌或射程检查 |
| Target = DeathPosition | 瞄准死亡瞬间 X、Y 下方的地面，可在两个阶段使用 |
| Target = ImpactPosition | 瞄准最终残骸落点，仅用于 OnImpact。第一次弹地或开始滑行时尚未确定最终坐标 |
| Target = Killer | 锁定致命伤来源单位或防御建筑。无来源、来源已死、已装载或自身时跳过这次发射。追踪能力由抛射体决定 |

发射原点随事件阶段变化。OnDeath 从生前位置和高度发射，OnImpact 从最终落点发射。坐标弹没有直接命中对象，需要选用带 CellSpread 的范围弹头才能伤及附近单位。新弹从下一次模拟更新开始推进，避免同帧递归引爆。默认十种类型没有死亡武器。

## VXL 与断裂时机

| Vxl | 行为 |
| --- | --- |
| Intact | 保留完整机体，默认值 |
| Immediate | 死亡时把所有部件抛出 |
| Scheduled | 按 Release 脱落，最终撞击时散开剩余部件 |
| Impact | 落地前保持完整，最终撞击时解体 |

Release 每项需指定 Part，可取 Cabin、Center、Tail、Port、Starboard、FirstWing 或 OtherWing。后两项根据自旋方向选择两侧。空中可用 Seconds 或 Progress，分别表示阵亡后秒数和已损失高度比例 0 到 1。地面可用 Bounce 指定第几次反弹，从 1 开始，也可用 SlideSeconds 指定开始滑行后的秒数。多个条件中任一满足就释放，每个部件只分离一次。

地面 VXL 载具直接执行落地阶段，非 Intact 策略均在原地散开。模型沿用五区预切缓存，详见 [飞行器坠毁系统](FlightCrash.md)。不修改原始 VXL/HVA。SHP 单位没有三维碎块。

## 惯性、质量与碎片

每个活体飞行帧记录实际位移、高度差与三轴角度差。风力取当前对局天气与方向。触地先用接触前的三维速度计算 `0.5 × 质量 × 速度²`，之后再分解切向与法向速度。每次反弹单独记录能量，滑行中途没有新接触面时保留最近一次冲击能量。默认建筑与航母按配置承受有限碰撞伤害，无阵营豁免。要关闭该伤害，请把 CrashSurfaces.ini 中 Building 和 Deck 的 DamagePerEnergy 改为 0。

| 标签 | 默认值、单位与范围 |
| --- | --- |
| Fall.LinearInertia、VerticalInertia、AngularInertia | 均为 1，范围 0 至 1。0 表示完全使用预设速度或不继承旋转。1 表示完整保留实测分量 |
| Fall.AngularDamping | 2.6，每秒衰减率，非负 |
| Fall.WingLiftLoss、WingDrag、WingTorque | 每侧损失 0.47 升力，范围 0 至 0.5。每侧增加阻力 0.095，非负。滚转角加速度系数 1.6，按损坏侧和相对动压施加 |
| Fall.TailStability、TailPitchTorque、TailYawTorque | 尾段脱落后姿态响应倍率 0.68，范围 0 至 1。失稳角加速度系数 0.72、0.45，可带方向 |
| Fall.Mass、ReferenceMass、WindResponse | 0 表示使用单位 Weight，正数覆盖。参考质量 3.5，必须为正。满风强度下参考质量机体的横向加速度 1.8 格/秒²，非负 |
| Fall.MaxAirTime、StepSeconds、MaxStepDistance | 30 秒后停用额外升力和拉起，必须为正。单步 0.016666667 秒，可设 0.001 至 0.05。主机体按水平距离加密采样，默认 0.25 格，范围 0.01 至 1 |
| Fall.BounceBank、RepeatBank、MinBouncePitch、MaxBouncePitch | 首跳和后续倾角 0.42、-0.32。反弹俯仰范围 -0.32 至 0.49，单位弧度 |
| Fragments.WindResponse、WingMass、TailMass、CabinMass、CenterMass | 横风响应 0.65，每侧翼、尾、前、中质量比例依次为 0.14、0.12、0.22、0.38，质量比例必须为正 |
| Fragments.UseCentroids、TangentialInertia | 前者默认为 1，使用已载入模型的五区体素质心。后者为 0.48，控制转动产生的切向速度。均为 0 至 1 |
| Fragments.SideArm、TailArm、CabinArm、BodyArm | 无 VXL 或无对应分区时，用 0.55、-0.61、0.54、-0.08 格作为局部位置 |
| Fragments.LaunchRetention、ImpactRetention、LongitudinalSpread | 空中与撞击时继承母体速度的比例 0.86、0.63，均非负。纵向抛出倍率 1.6 |
| Fragments.EjectSpeed、EjectVariation、ImpactEjectSpeed、ImpactEjectVariation | 空中和撞地时竖直抛出速度的起值与随机幅度分别为 0.45、1.1 和 0.6、1.3 格/秒 |
| Fragments.BounceThreshold、TangentRetention、BounceSpin、SpinFriction、LevelRate | 弹跳最低法向速度 0.92，切向和自旋保留比例 0.64、0.52，范围 0 至 1。自旋摩擦与回正率 7、10，非负 |

### 碎片落地与静止

在 [Defaults] 或 [Type.名称] 中设置以下非负参数。首次撞击快于 BounceThreshold 时允许反弹，持续接地时只沿表面滑行，离开边缘后恢复空中运动。碎片可正面或反面着地，不会为回正倒转之前累计的圈数。低速且低自旋时同时清零线速度与角速度并锁定当前位置和朝向。水面漂浮与下沉由环境参数单独控制。

| 标签 | 默认值 | 含义 |
| --- | --- | --- |
| Fragments.MaxLevelSpeed | 3.2 | 向支撑面回正的最大角速度，弧度/秒 |
| Fragments.RestSpeed | 0.10 | 静止判定的最大滑行速度，格/秒 |
| Fragments.RestSpin | 0.20 | 静止判定的最大自旋速度，弧度/秒 |
| Fragments.ContactMargin | 0.015 | 已接地碎片贴合坡面的高度容差，格 |

## 运动标签

长度用格，时间用秒，角度用弧度。Fall 作用于坠机主体，Fragments 作用于脱落大部件。默认单步最长 1/60 秒。参数是游戏物理近似，模型切割不参与空气动力计算。

飞行中被击毁时，`[Defaults]` 的 `Fall.TimeScale=1.12` 让十种固定翼预设和 Rotor 的机身运动、翻滚、解体、反弹、滑行和脱落部件同步加快。比如 1.12 个坠机模拟秒约用 1 个对局秒。可在单个类型下写 `Fall.TimeScale=1` 恢复原速。倍率在死亡时确定，先换算时间再按步长和距离上限拆分。

`Release.Seconds`、`Release.SlideSeconds` 和 Fall 内的时长按坠机模拟秒计。碰撞和脱落事件随实际接触与分离提前，DeathEvents 的 Delay、Interval、烟火粒子寿命和落地后的残骸保留时间仍按对局秒计。地面载具、停机坪上被毁的飞机和正常飞行不使用此倍率。

| Fall 标签 | 效果与默认值 |
| --- | --- |
| TimeScale | 无量纲，0.25 至 3，随附 INI 为 1.12，旧配置缺省为 1。不会直接倍乘撞击速度或伤害 |
| SpeedScale、MinSpeed、Sink | 实测速率乘 SpeedScale，默认 1。没有采样时按机头速度和 MinSpeed 下限 2.2 起步，初始向下速度 0.68 |
| Gravity、Lift、LiftDecay | 重力 3.55、升力系数 0、升力衰减 0。升力还受速度平方、滚转和剩余翼面影响 |
| Drag、VerticalDrag、Turn | 水平阻力 0.3、竖直二次阻力 0.058、航迹跟随机头角速度 0。水平阻力还乘机型 DragScale |
| InitialDrag、InitialDragTime、PullUp、PullUpTime | 前段阻力及其时长，额外拉起加速度及其时长。默认不启用 |
| SpinDirection | 0 按单位编号选旋向，1 或 -1 固定方向 |
| YawRate、YawGain、YawRamp、YawVariation、BankTurn | 偏航基础角速度、附加角速度、加速秒数、随机幅度比例、倾侧转向系数 |
| Bank、TornBank、BankSpeed | 目标倾角、断翼后倾角、接近目标的角速度。设置 Bank 后优先执行倾角控制 |
| RollWave、RollFrequency | 滚转摆幅与角频率。未指定 Bank 时优先于连续滚转 |
| RollRate、RollGain、RollDelay、RollRamp | 连续滚转的初速度、增量、开始加速前等待秒数、加速秒数 |
| PitchRate、PitchRamp | 非零时连续翻转，给定目标角速度和加速秒数 |
| Pitch、PitchSpeed、PitchWave、PitchFrequency | 常规目标俯仰角、响应速度、摆幅和角频率。省略 Pitch 时跟随运动方向 |
| InitialPitch、InitialPitchTime、Flare、FlareHeight | 前段固定俯仰及其时长，近地抬头角与开始抬头高度 |
| Restitution、BounceThreshold、BounceRetention、BouncePitch | 逐次法向恢复系数数组，留空不弹。反弹最低下沉速度、水平速度保留比例、反弹俯仰系数。K 为 [0.57, 0.42] |
| SlideTime、Friction、SlideYaw、SlideBank | 滑行时长、摩擦衰减、滑行偏航速度和倾角。时长为 0 时无滑行 |

Fragments 支持 Gravity、Drag、WingDrag、TailDrag、Spin、SpinDrag、Spread、Restitution、Friction。分别控制重力、主体碎块阻力、侧翼阻力、尾部阻力、自旋倍率、自旋衰减、横向散开速度、落地弹性和地面摩擦。可参照 D 的完整片段。碎块本身不附带杀伤。

定义与校验见 Nex.Core/DeathTypes/DeathTypes.cs，事件结算见 DeathBehavior.cs，回归测试见 Nex.Tests/DeathTypeTests.cs。
