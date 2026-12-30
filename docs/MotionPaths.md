# Beta 轨迹配置

弹体和单位共用 Nex.Core 的 MotionPath。路径只给出世界坐标、方向和结束状态。地形、阻挡、伤害、拦截和单位落地由调用方处理。极低至超高画质采用相同的模拟坐标和时序。

## 从一条路径开始

在 Beta 已加载的规则 INI 中添加路径节，再把已有的弹体 ID 映射到首段。下例的 ExampleRocket 需要换成项目已有的弹体 ID。只定义路径不会替换任何武器。

```ini
[Motion.Projectiles]
ExampleRocket=DemoLift

[DemoLift]
Motion.FlightTime=2
Motion.Mode=MoveTo
Motion.Fraction=.2
Motion.MoveTo=0,0,8
Motion.Next=DemoDive

[DemoDive]
Motion.Mode=Bezier
Motion.Control1=0,0,2
Motion.Control2=-1,0,3
Motion.Origin=Target
Motion.OriginNoUpdate=no
```

导弹先垂直上升 0.4 秒，升高 3.2 格。后段自动用剩余 1.6 秒，初始方向向上，最后从目标后上方俯冲。动态追踪还需要上层提供更新后的目标位置。

## 键和单位

表中键都加 `Motion.` 前缀。距离用格，时间用秒，角度用度。FLH 是前、侧、高三个逗号分隔的数值，正侧向沿水平前向旋转正 90°，高度向上。与使用像素或 1/256 格的武器美术挂点分开填写。除单列范围外，实数与向量各分量的范围为 −10000 至 10000，使用小数点。开关接受 yes/no、true/false、1/0。

| 通用键 | 默认值 | 用法 |
| --- | --- | --- |
| Mode | 必填 | ReachTarget、Bezier、Speed、MoveTo、Circle、Freeze 或 [Field](MotionFields.md) |
| Duration | 剩余时长 | 本段固定秒数，0.0001 至 86400 |
| Fraction | 未设 | 本段占传入总时长的比例，0.0001 至 1。和 Duration 二选一，后读的键生效 |
| Next | 无 | 下段节名，同一模拟步剩余的时间继续推进下段 |
| Origin | Target，Circle 默认 Self | Target 取目标，Source 取来源，Self 取本段起点，Launcher 取整条路径的起点 |
| Origin.UseVector | 无 | 引用子路径作为目标或圆心，替代 Origin。子路径从本段起点独立运行，预算为本段时长，结束后停在最后位置 |
| OriginNoUpdate | no | yes 固定本段开始时的目标、来源和角度。虚拟圆心仍按自己的时钟运动 |
| Basis | Target | Target 取段起点到目标的水平连线，FromSource 取来源到段起点的连线。Facing、Turret 跟随调用方给出的车身、炮塔朝向。World 固定朝世界 X 正向。连线水平长度为零时采用 Facing |
| TargetFLH | 0,0,0 | 在目标或圆心坐标上增加局部偏移。MoveTo、Freeze 不用此项 |
| SyncFacing | yes | 向调用方请求沿轨迹转向。关闭时也关闭三维转向 |
| SyncFacing3D | yes | 允许朝向包含俯仰，关闭后仅请求水平转向 |
| LandingSearch | 6 | 单位从首段读取，落地搜索半径，整数 0 至 24 格 |

### 按时间、按速度和按方向运动

| 键 | 默认值 | 用法 |
| --- | --- | --- |
| MoveTo | MoveTo 模式必填 | 局部速度向量，格/秒。只沿 Basis 推进，不自动寻找终点 |
| Speed | 0 | Speed 模式初速，0 至 10000 格/秒 |
| Acceleration | 0 | 格/秒²。负加速度最多使导引点停住。初速和加速度至少一项为正 |
| MaxTurnRate | 0 | 0 表示直接指向目标。正值限制 Speed 导引方向每秒转角，最高 10000。首段从 Facing 开始，后续段从前段方向开始 |
| Control1、Control2 | 直线上 1/3、2/3 处 | 三次贝塞尔控制点。前者相对段起点，后者相对当前目标点，以 FLH 填写。ReachTarget 设置任一项即使用贝塞尔 |
| ArcHeight | 0 | ReachTarget、Bezier 和 Speed 的弧顶附加高度 |
| ArcPeakPercent | 50 | 弧顶在路径进度中的百分比，0.01 至 99.99 |
| ArcRotation | 0 | 把向上拱起的偏移绕水平前向旋转，90° 转到负侧向 |
| Spread | 0 | 同批次两端弹体在路径中点的侧向偏移，起点和终点归零。单发无偏移 |

ReachTarget 和 Bezier 需要有限时长，按段进度抵达目标。Speed 按直线导引点的速度推进，在此基础上叠加弧线等偏移，因此弧线上实际移动的距离可能更长。Freeze 保持段起点。Field 通过径向、切向与升力分量更新速度，配置和示例见 [单位运动与力场](MotionFields.md)。

### 圆周与螺旋

| 键 | 默认值 | 用法 |
| --- | --- | --- |
| CircleRadius | 0 | 初始半径，0 至 10000 格 |
| RadiusGrow | 0 | 每秒半径变化，收缩至零后保持非负 |
| CircleAngle | 0 | 每秒旋转度数，可为负 |
| Phase | 0 | 初相角。同一批次按发射序号均分周向角度 |
| NormalVector | Circle 为 0,0,1，其余为 1,0,0 | 局部圆面法线，不能为零向量 |
| Envelope | Circle 为 no，其余为 yes | 用 4t(1−t) 缩放半径，在中点达到完整半径，首尾归零。需有进度的路径 |

Circle 以目标或虚拟圆心为圆心。关闭 Envelope 时会直接进入指定圆周，起点与圆周不一致时第一步会跳位。ReachTarget、Bezier、Speed 也能用同组参数给主路径叠加旋转偏移，建议保持 Envelope=yes，保证接近终点时连续收束。

## 可独立引用的样例

```ini
; 双发导弹按发射序号左右展开，再汇聚。需要调用方传入同批序号和总数
[DemoPair]
Motion.Mode=ReachTarget
Motion.Spread=.9
Motion.ArcHeight=.6

; 绕前进轴飞行，落点仍为目标
[DemoHelix]
Motion.Mode=ReachTarget
Motion.CircleRadius=.55
Motion.CircleAngle=900
Motion.NormalVector=1,0,0
Motion.Envelope=yes

; 先围绕直行的虚拟中心盘旋，再独立追踪
[DemoOrbit]
Motion.Mode=Circle
Motion.Origin.UseVector=DemoGuide
Motion.Fraction=.6
Motion.CircleRadius=.5
Motion.CircleAngle=720
Motion.Envelope=yes
Motion.Next=DemoHoming

[DemoGuide]
Motion.Mode=MoveTo
Motion.MoveTo=6,0,0

[DemoHoming]
Motion.Mode=Speed
Motion.Speed=18
Motion.Acceleration=8
Motion.MaxTurnRate=360

; 地面击退。改为负速度可沿同一轴反向拖动
[DemoPush]
Motion.Mode=MoveTo
Motion.Basis=FromSource
Motion.MoveTo=8,0,0
Motion.Duration=.3
Motion.TimeLimit=.3
Motion.SyncFacing=no

; 朝来源移动，到达前拱起
[DemoPull]
Motion.Mode=ReachTarget
Motion.Origin=Source
Motion.ArcHeight=1
Motion.TimeLimit=.5
Motion.Airborne=yes
```

## 结束与排错

- 系统按原有 INI 层级合并同名节的键，节名、键名和枚举值忽略大小写。Next 或 Origin.UseVector 写 none 可取消旧引用。新定义只影响之后创建的实例。
- 缺少 Mode、非法数值、引用缺失、Next 与子路径组成循环、展开总段数超过 32 都会使相关路径不可用。其他合法路径仍能使用。后续配置层可补齐引用或修正参数。
- 上层单独控制总时限。弹体的 FlightTime 默认取原飞行时长。单位绑定需提供正 TimeLimit。中间段请指定 Duration 或 Fraction，给后段留出时间。子路径和主路径各自计时。
- 最后一段定时到达或 Speed 追上目标时 ReachedTarget 才为真。Circle、MoveTo、Freeze、Field 自然结束及 Speed 超时仅表示运动停止。实际命中还取决于外层碰撞或距离规则。
- 对应回归用例在 `Nex.Tests/MotionPathTests.cs`，覆盖跨段、提前追上、锁定和移动目标、双发收束、圆心停留以及坏引用隔离。
