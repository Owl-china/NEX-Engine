# Beta 单位位移与抛落

在已加载的规则 INI 中，武器命中和主动技能可以引用同一类运动段。下例中的武器 ID 与单位 ID 请替换为游戏里实际使用的名称。距离和高度用地图格，时间用模拟秒。

区域力场、地空目标、现有单位的驱动与通行归类见 [单位运动与力场](MotionFields.md)。

## 武器推拉

```ini
[Motion.Impacts]
ExampleCannon=ExamplePush

[ExamplePush]
Motion.Mode=ReachTarget
Motion.TimeLimit=0.4
Motion.Distance=3
Motion.Airborne=no
Motion.Splash=yes
Motion.SyncFacing=no
```

直击优先按弹体进入方向推开，范围伤害按爆心到受击单位的方向推开。将 `Motion.Distance` 改为负数即可反向牵引。若要向射手靠拢，可用 `Motion.Origin=Source`，来源死亡或装载后保留上一次有效坐标。使用 `Motion.Mode=MoveTo` 并指定 `Motion.Basis=FromSource`、`Motion.MoveTo=-4,0,0` 时，沿来源指向单位的轴以每秒四格反向移动。

地面推拉保持占格。地形按寻路网格逐边检查，每段最多四分之一格检查一次单位重叠，受阻时停在最后可达位置。地面模式忽略路径的竖向高度。要越过地面障碍并显示击飞弧线，可设置 `Motion.Airborne=yes` 和 `Motion.ArcHeight=2`。

## 跳跃、悬停和落地

```ini
[Motion.Skills]
gtnk=ExampleRise

[ExampleRise]
Motion.Mode=ReachTarget
Motion.Origin=Self
Motion.TargetFLH=0,0,2
Motion.Duration=0.3
Motion.Next=ExampleHold
Motion.Airborne=yes
Motion.TimeLimit=1.5
Motion.Range=6
Motion.Cooldown=8
Motion.LandingSearch=3
Motion.SyncFacing3D=no

[ExampleHold]
Motion.Mode=Freeze
Motion.Duration=0.4
Motion.Next=ExampleLand
Motion.SyncFacing3D=no

[ExampleLand]
Motion.Mode=ReachTarget
Motion.Origin=Target
Motion.ArcHeight=0.5
Motion.Duration=0.8
```

先原地升高两格，悬停 0.4 秒，再飞到技能指定点。各段共用入口段的时间上限、离地标志与落点搜索半径。若只需要跳跃，可以直接在入口段设置 `Motion.Mode=ReachTarget`、`Motion.Origin=Target` 和 `Motion.ArcHeight=2`，去掉升高偏移与后续段。

离地期间释放地面占格，落地时先检查当前点，然后按 `Motion.LandingSearch` 指定的半径检查落点及起点周围的地格。该值为整数，默认 6，范围 0–24。若只有被占用的合法地格，则交给单位分离逻辑。地形在空中发生变化时，继续沿起点向外查找合法地格。此流程与龙卷风共用地形与占格判定，技能不会附带风柱的摔伤或爆炸。

## 边界与验证

- 独占位移会中断当前命令并暂停常规移动、攻击、部署与装载。路径结束后恢复控制，旧的移动路线不会自动继续。已被风柱卷起的单位不能再次接管。路径执行中风柱仍能造成热伤害，但不能同时卷起或推动单位。
- 步兵与地面载具可以离地，普通水面舰船只支持地面模式。已潜水、已装载或已部署的单位不能启动。飞机和喷气兵只在飞行时支持全链开启 `Motion.AffectAir=yes` 的 Field，保留原本的导航。死亡、移除或装载会释放路径，手动取消使用 `GameWorld.CancelMotion(unit)`。
- `Unit.InMotion` 包括地面推拉和离地路径。`Unit.ExternallyLifted` 包括离地路径与被风柱抬起的地面单位。`Unit.InFlightField` 表示飞行中的气流叠加。路径相对地面高度由 `Unit.MotionHeight` 提供。各档画质共用现有单位模型、投影和插值，不需要新增美术资源。
- `Nex.Tests/MotionFieldTests.cs` 和 `Nex.Tests/MotionHandoffTests.cs` 检查力场与驱动、交接、跨页落位、移除和舰船受流。
- `Nex.Tests/UnitMotionTests.cs` 检查离地与恢复占格、反向牵引、快速位移遇墙、非法落点、限时冻结、取消后重入以及死亡清理。
