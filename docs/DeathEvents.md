# Beta 死亡事件

编辑 `rules/DeathEvents.ini` 并重新启动 Beta。文件先从工作目录读取，再找程序目录。文件缺失时不追加动作。事件作用于已选定 DeathType 的单位，给地面单位加事件之前，要先在死亡类型表中绑定或通过致死条件选中它。

现有 DeathType 的 OnDeath、OnImpact 动作原样保留，扩展动作按 INI 节顺序追加。同一触发点可以有多个不同名字的节，分别设置概率、条件与时序。死亡时绑定规则，修改表不会改变已经开始的死亡过程。

## 配置示例

```ini
[DeathEvents]
SuppressWaterImpactAnimations=yes

[Breakup.Tail]
Types=D
Trigger=OnPartDetach
Part=Tail
MinHeight=0.15
Animation=s_bang48
Scale=0.42
Duration=0.42

[Skip.Second]
Types=K
Trigger=OnBounce
Bounce=2
Particles=WingShard
ParticleCount=4
ParticleSpeed=1.2
ParticleLift=1.4
ParticleSpin=4
Duration=0.54
```

全局 `SuppressWaterImpactAnimations` 仅在最终落入水中时略过旧类型的内置 Explosion 和 Impact，组合动作中的武器仍会发射。默认表开启，缺省关闭。要在水面明确播放动画，可在 OnWaterEntry 或 OnImpact 事件节内指定。

## 触发时机

| Trigger | 触发规则 |
| --- | --- |
| OnDeath | 生命值归零，使用生前位置与高度 |
| OnFallStart | 进入坠落状态，初始化速度和姿态之后。FollowFall=yes 让延迟与重复动作取当时机体坐标，滑行或落地后停止，与 FollowSlide 互斥 |
| OnPartDetach | 每个实际脱离的部件一次，取该部件的世界坐标。Part 可筛选 Cabin、Port、Starboard、Tail、Center |
| OnAltitude | 必填 Altitude，单位为格。下降跨越指定高度时触发，每节每架次最多一次，反弹不重复 |
| OnFirstContact | 机体首次接触地形或障碍面，仅一次 |
| OnBounce | 每次反弹，Bounce 可指定从 1 开始的反弹序号 |
| OnSlide | 开始滑行时一次。FollowSlide=yes 让后续重复动作跟随滑行位置，滑行结束即停止 |
| OnWaterEntry | 机体接触水面 |
| OnImpact | 结束所有滑行和反弹后的最终位置。未坠落的绑定单位原地触发 |
| OnWreck | 实际留下原有载具残骸时触发 |
| OnWreckExpire | 原有载具残骸到期移除时触发，可继续使用保留的位置执行延迟动作 |

## 筛选与时序

- Trigger 必填。Enabled 默认 yes。Types、Units、Conditions 默认 *，也可以填写逗号分隔的列表，分别筛选最终死亡类型 ID、单位 ID 和 DeathConditions.ini 中实际命中的规则名，多个条件同时生效。继承的类型请填写子类型自己的 ID。未命中致死规则的对象不会匹配限定了 Conditions 的动作。
- MinHeight、MaxHeight 为事件位置离地高度范围，单位为格。MinEnergy、MaxEnergy 取最近一次接触时的三维撞击能量，接触前为零。两组均为非负闭区间，缺省不限。KillerAlive 默认不限，可选 yes 或 no。
- Chance 为 0 到 1 的概率，默认 1。每次触发只抽一次，同样的单位编号、配置和事件序列可复现。不会消耗物理碎片的随机序列。
- Delay 为首次等待秒数，Interval 为后续间隔秒数，均为非负数，默认 0。Count 包括首次在内，范围 1 至 1024，默认 1。多个动作写在同一节时共用这组设置。延迟动作保留触发点坐标和撞击能量，击杀者是否仍可作为攻击目标在发射时确认。
- 动作在本帧弹道更新完成后提交。先按到期时间排序，再按入队顺序执行，重复间隔从前一次计划时间起算。无效枚举、未知字段、错误范围会拒绝整表更新。

## 动作字段

| 键 | 用途 |
| --- | --- |
| Animation、Sound | 内置 Explosion、Impact 或资源库 SHP 名。Sound 填已有音效事件名，支持单独播放 |
| Duration、Size、Scale、SpeedScale | 持续秒数和尺寸默认为 2.4、1，均需为正。可选正缩放倍率。非负 SpeedScale 按撞击能量换算等效速度放大，默认 0 |
| Weapon、Target | 使用已登记且有 Damage 的武器，目标限 DeathPosition、Killer、ImpactPosition。最后一种仅允许用于 OnImpact、OnWreck、OnWreckExpire。无需武器时两个字段都省略 |
| Detach | 填一个实际部件名。只对仍在坠落且允许解体的机体生效，不会重复分离 |
| Particles | WingShard 或 Casing。ParticleCount 为 1 至 1024，默认 1。ParticleSpeed、ParticleLift 为非负水平与上抛速度，单位格每秒。ParticleSpin 使用弧度每秒。三者均默认 1 |
| SurfaceEffect | Dust 为扬尘，Splash 为水花，ClearDecoration 清除触发格上的可压倒装饰。SplashTier 水花档位可选 Bullet、Autocannon、Shell、Heavy、Bomb，默认 Shell |
| SpawnUnit | 已登记的单位 ID，沿用源单位阵营，在事件落点附近生成。SpawnRadius 为空格搜索半径，默认 3，范围 0 至 64 格，无合适位置时跳过 |
| ReleasePassengers | yes 时按既有卸载规则释放能找到落脚点的乘员。受运输工具销毁顺序约束，仅限 OnDeath 即时一次。找不到合法位置的乘员仍走原损失流程 |
| LeaveWreck | yes 或 no，控制是否留下原有载具残骸。仅允许 OnDeath 或 OnImpact 即时一次，不改变碾压清理规则。省略时保留原判定 |

默认 D、K、H 追加断裂火花、弹地翼片和滑行扬尘。Laser 条件追加短促火花，Fire 条件在坠落期间间歇起火并延迟小爆炸，Nuclear 条件立即分离双翼并播放爆炸。均未配置新武器。动作复用原有特效和音效通道，关键事件从极低档保留，未添加独立的素材档位。
