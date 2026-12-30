# NEX Beta 单位运动与力场

普通移动、外力和临时接管共用运动计算。需要改转向、飞行、吸引、推开、升降、落地或占格时，从本页找入口。弹体和单位使用同一个 [MotionPath](MotionPaths.md)，武器、主动技能和拦截的绑定见 [通用运动系统](Motion.md)。

## 先确定谁在移动

- `Unit.Driver` 决定普通航点和追击如何推进。可用驱动包括 `Infantry`、`Surface`、`FixedWing`、`Helicopter` 和 `Airship`。单位配置、驾驶方式、通行类别和受力重量是不同维度。
- `Unit.PositionOwner` 表示当前平移控制权。`Unit` 自行移动，`Path` 执行独占位移，`Wind` 被风柱携带，`Deck` 随甲板，`Cargo` 装载或寄生，`Missile` 跟随弹体，`Wildlife` 由生态逻辑更新，`Death` 执行死亡流程，`Suspended` 包括瘫痪、被缠住、被抹除和相位延迟。此属性不会替代死亡动画、机位同步和装卸更新。
- `InFlightField` 表示飞行中叠加气流，飞机继续执行自己的航点。水面海流与未卷起时的风力滑移也有独立状态。`InMotion` 只表示独占路径。`ExternallyLifted` 表示地面单位被路径或风柱抬起。
- `IsAirTarget` 决定空中目标分类，`IsAirborne` 还要求高度超过 0.5 格。甲板停靠要求已绑定母舰与机位、不在进近，且高度至多 0.01 格。飞行死亡分支的高度阈值为 0.05 格。地面占格和挤压分别读 `FreeOfGroundCells` 与 `FreeOfGroundPush`。

### 按单位查入口

| 对象和示例 | 普通运动与特殊阶段 | 参数及代码 |
|---|---|---|
| 步兵 `gi`、重步兵 `ggi` | 2×2 子格停靠，等速八向行走，先沿对角线再沿余轴。追击沿用步法。 | [MotionSurface](../Nex.Core/MotionSurface.cs) 的 `InfantryLegEnd`、`WalkInfantry`，步兵 `Speed` |
| 跨水步兵 `ghost`、`tany` | 步法保持不变，水域使用 Hover 通行。 | `Hover`、[CoastalTerrain](../Nex.Core/CoastalTerrain.cs) |
| 喷气步兵 `jumpjet`、`lunr` | 走空中直达命令，沿用步兵方向与步速，移除地面探针。高度由能力配置给出，只接收气流水平分量。 | [UnitAbilities](../Nex.Core/UnitAbilities.cs) 的 `HasJetpack`、`GameWorld.MoveCore` |
| 超时空 `cleg`、`civan`、`ccomand` | 小格吸附后瞬移，保留相位延迟。超时空矿车回矿则由采矿任务处理。 | [AlliedOperations](../Nex.Core/AlliedOperations.cs) 的 `Warp`、`WarpToRefinery` |
| 轮式、履带、重车、矿车 | 普通航点、转向、路口提前转弯、受阻重规划、编队跟速和追击。炮塔与车身分开转向。 | `Speed`、`ROT`、`TurretROT`、`TurnWhileMoving`、`RollingTurnDegrees`，`DriveHeading`、`SafeArc`、`DriveSurface` |
| 悬浮车 `robo`、`dron`，气垫艇 `lcrf`，两栖艇 `sapc` | 共用 Surface。前几类走 Hover 通行，`sapc` 有独立的 Amphibious 深度限制。悬浮显示高度 0.3 格，仍占地面格。 | `Hover`、`Naval`、`AccessOf`、`SurfaceSpeed` |
| 水面舰艇 `hyd`、`dest`、`carrier` 等 | Surface 推进后接受海流。通行类别决定水深与岸线限制，排水量影响受流和沉没。甲板随母舰移动。 | `[ShipWeights]`、`[SeaGyre]`、[SeaGyre](../Nex.Core/SeaGyre.cs)、`UpdateAircraft` |
| 潜艇 `sub`、海豚 `dlph`、巨型乌贼 `sqd` | 下潜、上浮、隐蔽与推进分开。潜航状态不接收独占位移。两种生物没有船体排水量级别。 | `ToggleDive`、`DiveProgress`、`AffectSubmerged`、`Ship.Class` |
| 固定翼 `orca`、`beag` 与舰载机 | 沿机头前进，抵达盘旋，投弹后直飞脱离。进近按剩余距离下降。 | `Aircraft`、`AirportBound`、`FlightAltitude`、`Flight.TurnRadius`、[MotionAir](../Nex.Core/MotionAir.cs) |
| 飞艇 `zep` | 到点制动浮空，机头与速度分开收敛。攻击沿用前飞、投弹和脱离，坠毁沿用固定翼取样。关闭试验后恢复固定翼驱动。 | `[Drive.zep]`、`HoldPosition`、[DriveAir](../Nex.Core/DriveAir.cs) |
| 旋翼机 `shad`、`hind`、`schp`、`schd` | 远处转向前飞，近处减速平移，到点悬停。降落时先对准再垂降，起飞预转和停桨独立。 | `Helicopter`、`JumpJet`、`Flight.CaptureFactor`、`Flight.ApproachFactor`、[FlightTuning](../Nex.Core/FlightTuning.cs) |
| 进近、停机、失控坠毁 | 进近时撤销外加气流。甲板停机不独占地面格。死亡使用最后完整的运动与角速度样本。 | `BeginLanding`、`UpdateAircraft`、[CrashMotion](../Nex.Core/FlightCrash/CrashMotion.cs) |
| 装载、寄生、导弹代理、中立动物 | `EnterCargo` 暂停自主移动，寄生体跟随宿主。`dmisl`、`v3rocket` 发射时随弹体。中立动物的实际行走和游动由生态逻辑驱动。 | [Parasites](../Nex.Core/Parasites.cs)、[MissileTracking](../Nex.Core/MissileTracking.cs)、[Wildlife](../Nex.Game/Wildlife.cs) |

`[NexMotion] FramesPerSecond` 保留现有速度与转速换算。航路、拥堵、舰船吃水、机位、部署、受伤与死亡依然由各自模块负责。新增单位时先选现有驱动并填上述配置。分类表可从实际加载的规则重新生成，无需另建单位白名单。

### 当前动力配置

普通地面单位保留试验前的移动规则。`[Drive.gtnk]` 为 `Enabled=no`，`GroundKeepSpeedDegrees=0`。机器人坦克和两种气垫运输艇只在行进中增加漂移和压身。步兵、恐怖机器人、潜艇和水生生物未启用这些动力配置。

在 [rulesmd.beta.ini](../rules/rulesmd.beta.ini) 的 `[NexDrive]` 和相应 `[Drive.运行时类型]` 中分别设置 `Enabled=yes`。两者缺省均为 `no`。非飞行载具可用 `[DriveBindings]` 复用另一单位的整段参数，仅解析一层。独立段优先，设为 `Enabled=no` 即可单独退出。飞机独立读取各自的动力段。常规对局生成时读取，五境前哨的调试台会给场上飞机同步草稿，详见[规则面板](规则面板.md)。

| 样本 | 起步 / 制动秒数 | 五境前哨验证方式 |
|---|---|---|
| 灰熊 gtnk | 原版即时 | 恢复 `RollingTurnDegrees=25`，小角度行进转向，大角度原地转正。 |
| 机器人坦克 robo | 0 / 0 | 保留 `TurnWhileMoving=yes`。接通电厂和机器人控制中心，跨滩头往返，行进中改向或切入追击。 |
| 两栖运输艇 lcrf、sapc | 0 / 0 | 从静止出发仍按原规则对准。行进中换向时保持余速，舰首与航迹可以分开。 |
| 水面舰船 dest、aegis、carrier、cdest、cruise、dred、hyd、tug、vlad | 0 / 1.40 | 起步直接取航速上限，靠近停车点时按余程制动。原有转舵、航速、舰艏瞄准、海流、浅海限速和浮冰禁入保持各自规则。没有舰船回转半径参数。 |
| 入侵者 orca | 保持巡航速度 | 途经点后掉头，持续沿机头前进。稳态半径 4.5 格，角速度建立时间 0.25 秒，最终待命点可从盘旋圈切入。舰载型独立。 |
| 夜鹰 shad | 0.75 / 0.65 | 悬停时点侧后方两格内，保留机头朝向侧移或倒飞，再试垂降和预转。 |
| 基洛夫 zep | 3.00 / 2.50 | 满速掉头，先保留旧方向余速。最大偏航每秒 35 度，定点浮动仅用于显示。 |

短程按剩余距离提前制动。同向路径和重寻路继承速度。明确停止、碰撞和外部接管优先，避免滑过终点。

悬浮载具用 [DriveSurface](../Nex.Core/DriveSurface.cs) 在保留位移预算的前提下旋转速度方向。`DriftSeconds` 为速度转过 180 度所需秒数，0 关闭。机器人坦克 0.54 秒，运输艇 0.80 秒。压身读 `DriftDip`、`DriftPitch`、`DriftResponseSeconds`，依次为最大下压格数、俯仰角度与响应秒数。机器人坦克用 0.11、−4、0.08，运输艇用 0.13、−3、0.12。模型和水迹跟随运动，碰撞高度不变。若弧段、后续直线或侧向单位占用不允许，则检查原路径上的直行步，仍被挡时交回原有让路流程。

夜鹰在飞行中转向时，速度大小和航迹方向分开计算。低于 `Flight.HelicopterReverseAngle`（默认 150°，可调 90° 至 180°）时，沿用当前速度转向，包括左右 90° 改令、追击和中途航点。接近终点或进入射程时照常制动。`[Drive.shad]` 的 `DriftSeconds` 控制转弯时横向余速的响应，夜鹰当前为 0.18 秒，可调 0 至 5 秒。设为 0 时，普通转向的速度方向立即对准目标。静止起步和短距平移仍按各自的动力参数处理。

直升机掉头复用 [RotorReversal](../Nex.Core/RotorReversal.cs)。实际航迹与新方向的夹角达到触发角后，先按原制动减速，再停顿 0.3 秒。单位段 `Flight.HelicopterReversePauseSeconds` 允许 0 至 5 秒，0 只取消额外等待。制动和等待独立计时，机头仍可转动。重复同向指令不会重新计时。停车、着陆、外力接管会释放临时状态。

已停用的地面试验可用 `GroundKeepSpeedDegrees` 调节停车转向保速上限。允许 0 到 180 度，0 或缺省关闭。此项对原版地面运动、步兵、舰船和飞机无效。

直追运动目标时，`TrackTolerance` 以内沿车头直行，超出后原地纠偏。它决定何时转头，保速上限决定转头后是否需要重新起步。射程判断仍由武器逻辑负责。

各键的单位、范围、默认值见规则段注释。加载入口在 [DriveProfile](../Nex.Core/DriveProfile.cs)，距离积分与角速度在 [MotionKinematics](../Nex.Core/MotionKinematics.cs)，制动和姿态在 [UnitDrive](../Nex.Core/UnitDrive.cs)。`Speed` 仍表示当前速度上限。姿态沿用五档画质共用的体素变换，未增加资源或改变碰撞、地形高度和目标分类。

运行 `dotnet run --project Nex.Tests -c Beta -- --drive` 可复测运动、反向停顿、舰船出发和漂移。日志中的 Default 为正式直行表现。后半段灰熊和机器人坦克的加速与停车转向用例在测试进程临时开启，结束后重载正式规则。安装原版数据后可看到 `Frontier drive` 和海岸测试坐标。没有原版数据会提示跳过海岸场景。

### 一步如何推进

1. `GameWorld.Update` 先更新海流和风柱。`StepUnitDrivers` 按原单位顺序处理装卸、控制权、编队、索敌与风速修正。
2. `Unit.Update` 按状态进入普通航点、追击、待机、起降或死亡。空中附加位移放在驾驶之后、地形跟随与坠毁采样之前。船只按 `StepSeaGyre → TrackWater` 更新。
3. `StepVortexUnits → StepUnitMotions → StepVortexPlants` 依次推进风柱、独占路径和植被。飞行器刚被风柱捕获的那一步已经飞过，下一步才开始风柱积分。
4. 落点用 [MotionGround](../Nex.Core/MotionGround.cs) 的 `FindFooting → SettleUnit`，再补入空间索引。即使横坐标与纵坐标不变，分离锚点也会失效，后落地者能看到先占格的单位。后续碰撞、步兵小格、交通和机位流程沿用原顺序。

[MotionControl](../Nex.Core/MotionControl.cs) 集中选择驱动和控制权。[MotionKinematics](../Nex.Core/MotionKinematics.cs) 提供转向、径向与切向合成、升力、惯性和重量响应。[MotionField](../Nex.Core/MotionField.cs) 只计算位移。天气保留捕获、抛出、燃烧、翻滚和复飞判定，海军保留舵效、受困、沉没和音效时机。修改技能力场参数不会反向修改天然风柱或漩涡。

## 配置通用力场

在 `rules/rulesmd.beta.ini` 搜索下表的段名，去掉想试用的映射行前面的分号。同一代号只保留一条有效映射，改为 `none` 关闭。四个新示例默认都没有绑定。修改后重建 Beta 并重新开局。自定义面板需允许 `SkillMotion` 并放置 `BtnMotion`，参见 `rules/Skills.ini`。

| 映射节 | 映射示例 | 作用 |
|---|---|---|
| `[Motion.Skills]` | `gtnk=NexGravityWell` | 选点时在半径 5 格内最多取 24 个敌方目标。向心旋转 2.5 秒，允许空中叠加。 |
| `[Motion.Skills]` | `fv=NexLiftColumn` | 将附近目标卷升 0.9 秒，接 `NexSetDown` 下放 0.7 秒，检查合法落点。 |
| `[Motion.Impacts]` | `105mm=NexMagnet` | 牵向发射者，在目标半径附近减缓。来源失效后保留最后一次有效坐标。 |
| `[Motion.Impacts]` | `120mm=NexRepulseField` | 以弹点为中心排斥并旋转，沿用武器已命中的直击和溅射名单。 |

### 最小示例

下面的规则给灰熊坦克添加一次选点牵引。半径内敌方地面单位向指定点移动一秒，撞到障碍就停。要改成排斥，将 `Motion.Pull` 改为 `-3`。要同时旋转，另加一行 `Motion.Swirl=2`。

```ini
[Motion.Skills]
gtnk=DemoPull

[DemoPull]
Motion.Mode=Field
Motion.Range=9
Motion.TimeLimit=1
Motion.Cooldown=6
Motion.AreaRadius=4
Motion.FieldRadius=4.5
Motion.FullRadius=3
Motion.Pull=3
Motion.SyncFacing=no
```

`[Motion.Skills]` 按运行代号选择施法单位。区域只在下令时查一次，按现有单位列表顺序处理，达到成功数量上限即停止。跳过施法者、已死、装载、无敌和中立动物，默认跳过同阵营。没有任何单位接收时不消耗冷却。后进入的单位不会被吸入。施法者和受力者分别检查，水面舰艇可远程施放卷升。

`[Motion.Impacts]` 按开火武器代号匹配。`Splash=yes` 才对已有的溅射命中施力。`CenterOnImpact=yes` 以落弹点作为 Target，关闭时按原有方向和 `Distance` 求目标点。以发射者为中心选 `Origin=Source`。技能和命中都不附加第二次伤害。

### 力场参数

表中除重量表以外的键均有 `Motion.` 前缀。距离与高度用格，速度用格/秒，时间用模拟秒。`Mode=Field` 要求 `Pull`、`Swirl`、`Lift` 至少一项非零。

| 键 | 默认与范围 | 说明 |
|---|---|---|
| `Pull`、`Swirl`、`Lift` | 各 0，−256 至 256 | 正 Pull 向目标半径靠近，负值反向。正 Swirl 沿地图坐标的正切向，即从 +X 转向 +Y。Lift 正升负降。正中心无任意水平方向。 |
| `CoreRadius` | 1，0.01 至 256 | 控制轴心切向减速、目标半径附近径向减速的距离。 |
| `OrbitRadius` | 0，0 至 256 | 径向速度在此处变号。正 Pull、非零 Swirl 时形成绕转趋势。惯性和转弯会影响实际半径。 |
| `FieldRadius`、`FullRadius` | 各 0，0 至 256 | 按水平距离计算。前者为零表示不限范围，此时 FullRadius 须为零。有限范围要求 FullRadius 与 OrbitRadius 均小于 FieldRadius。强度从全力区平滑减弱到外沿的零。 |
| `ResponseSeconds` | 0.15，0 至 60 | 速度跟随目标速度的时间常数，零为立即跟随。 |
| `WeightPower` | 0.5，0 至 2 | 重量响应指数。零使不同重量的单位响应相同。 |
| `ReferenceWeight`、`WeightBias` | 1，0.01 至 256，另一个为 0.45，0 至 128 | 参考重量和偏置。响应系数为 `((ReferenceWeight + WeightBias) / (重量 + WeightBias)) ^ WeightPower`。合成目标速度乘该值，响应时间除该值。 |
| `MaxSpeed` | 32，0.01 至 256 | 合成后外力速度的上限，独立于飞机原有推进速度。 |
| `LiftShear` | 0，0 至 1 | 随水平距离削弱升力。不限范围时以 CoreRadius 为衰减距离。 |
| `HeightLimit` | 64，0 至 256 | 抬升高度上限，原本高于上限的飞行器不会被瞬移到上限。 |
| `AffectAir` | no | 对已离地的飞机、喷气步兵开放气流。整条 Next 链必须全部是显式开启的 Field 段。 |
| `Airborne`、`LandingSearch` | no，6 格，整数 0 至 24 | 让地面目标离地，并在结束时查找落点。普通水面舰艇只接受水平位移。 |
| `AreaRadius` | 0，0 至 256 | 主动技能选择半径。零沿用自身位移。区别于决定每一步力强弱的 FieldRadius。 |
| `MaxTargets` | 65536，整数 1 至 65536 | 主动技能的成功目标数上限。AreaRadius、MaxTargets 非法时停用该映射，避免误变成自身位移。 |
| `FriendlyFire`、`Splash`、`CenterOnImpact` | 均为 no | 分别允许同阵营、已有溅射目标、命中点中心。 |
| `TimeLimit`、`Range`、`Cooldown` | 默认 0，上限分别为 300 秒、256 格、3600 秒 | 技能与命中需正的 TimeLimit。主动技能还需正的 Range。 |
| `[Motion.Weights]` | 具体配置代号，0.01 至 256 | 如 `gi=0.72`。填 `default` 恢复默认。优先用此表，其次舰船排水量、车辆或飞机的 Weight，其余取 1。与货舱容量和伤害独立。 |

### 运行边界

- `Motion.Origin` 默认 Target，可选 Source、Launcher、Self。`OriginNoUpdate`、`Basis`、`TargetFLH`、`Duration`、`Fraction`、`Next` 和虚拟中心沿用[轨迹配置](MotionPaths.md)。切换段时重新计算重量响应，上一段的速度不自动带到下一段。已启动的路径保留原配方。
- 位于首段有限范围外的目标不会启动。已接管的目标越过外沿后目标速度为零，可能有短暂惯性。独占路径仍受时限约束。地面按曲线路径分步，对每段进行地形过边和最多四分之一格一次的单位探测。独占路径接管时取消旧指令，结束后可以重新下令。纯竖直升降需要 `Airborne=yes`。
- 飞机与喷气兵不会执行地面跳跃。气流在导航之后叠加，正升力可抬高飞机，不用负升力强迫降落。进近、停机、装载、风柱捕获、死亡或离场时清除气流。主动施法仍受现有地面技能资格限制。
- 需要持续生成并反复搜索新目标的天然天气或洋流，继续用 `[Weather.类型]` 与 `[SeaGyre]`。需要翻滚、受伤或沉没时使用对应已有机制。通用 Field 仅负责运动。

## 核对与回归

从工程根目录运行。`--motion-roster` 输出 Markdown 表格，按实际配置区分共享运行代号的变体。`--motion` 覆盖常规驱动、路径、力场和接管。天气、海军和五境前哨调试台有独立回归。

```powershell
dotnet build Nex.Tests/Nex.Tests.csproj -c Beta
dotnet Nex.Tests/bin/Beta/net10.0/Nex.Tests.dll --motion-roster
dotnet Nex.Tests/bin/Beta/net10.0/Nex.Tests.dll --motion
dotnet Nex.Tests/bin/Beta/net10.0/Nex.Tests.dll --weather
dotnet Nex.Tests/bin/Beta/net10.0/Nex.Tests.dll --naval
dotnet Nex.Tests/bin/Beta/net10.0/Nex.Tests.dll --frontier-studio
dotnet Nex.Tests/bin/Beta/net10.0/Nex.Tests.dll
```

进图验证使用五境前哨 100×100。修改配置后先重建，`run-frontier.cmd --build` 进入设置。视角 0 查步兵、悬浮、地面转向及悬停，5 查山地飞行，6 至 8 查岸线、潜航、舰载机及海流。运行逻辑与画质无关。
