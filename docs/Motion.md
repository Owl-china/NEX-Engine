# NEX Beta 通用运动系统

单位运动统一入口见 [单位运动与力场](MotionFields.md)。可按类型查找驱动、通行、占格、飞行与外力交接。

## 开箱验证

修改配置后在项目根目录运行 `run-frontier.cmd --build`，使用五境前哨验证。V3 先垂直离架，随后沿贝塞尔曲线俯冲。无畏级的两枚导弹左右展开后收束到同一目标。爱国者和使用 AAHeatSeeker 系列弹体的武器沿弧线追踪。三组轨迹使用原武器的飞行时间，沿用原装填、伤害、弹头和射程。Alpha 定型版不加载这套运动系统。

规则按原有顺序合并。工程本地先读 `rules/rulesmd.ini`，再加载 `OriginalUnits.beta.ini` 与 `rules/rulesmd.beta.ini` 的合并结果。修改 Beta 配置后重启对局程序。轨迹选用和数值放在 `rules/rulesmd.beta.ini`，面板授权和图标放在 `rules/Skills.ini`。所有映射都按名称忽略大小写查找。设为 `none` 可逐项关闭。每个映射只有一个入口段，入口段可通过 `Motion.Next` 串联多段。

## 修改现有示例

在 `rules/rulesmd.beta.ini` 里搜索下表中的节名。前三个实战预设已经启用。其他示例已写好配套段，去掉对应映射行开头的分号即可试用。

| 映射节 | 映射行 | 效果 |
| --- | --- | --- |
| Motion.Projectiles | V3Rocket=NexV3Lift | 22% 时间垂直上升，其余时间转向俯冲 |
| Motion.Projectiles | DreadMissileProj=NexDreadArc | 左右各展开 0.85 格，在 42% 进度到达弧顶 |
| Motion.Projectiles | AAHeatSeeker=NexAirDefense、AAHeatSeeker2=NexAirDefense | 抬升后追踪飞行目标 |
| Motion.Projectiles | MedusaProjectile=NexHelix | 叠加螺旋并检测沿途单位 |
| Motion.Skills | htnk=NexJump | 选中犀牛坦克，点“战术位移”后指定 5 格内可通行地面，冷却 8 秒 |
| Motion.Impacts | 120mm=NexShock | 直击或溅射后将幸存敌方单位推开，地面遇阻停止 |
| Motion.Impacts | 105mm=NexPull | 直击后反向牵引 1.75 格 |
| Motion.Impacts | 120mmx=NexThrow | 命中后抛起，在附近合法地格落下 |
| Motion.Skills | gtnk=NexGravityWell | 选点牵引并旋转，允许已离地目标叠加气流 |
| Motion.Skills | fv=NexLiftColumn | 选点卷升后接 NexSetDown 下放 |
| Motion.Impacts | 105mm=NexMagnet | 向发射者靠拢 |
| Motion.Impacts | 120mm=NexRepulseField | 从爆心向外旋转排斥 |
| Motion.Interceptors | fv=NexShield | 多功能步兵车进入自动拦截状态，半径 3.5 格，冷却 2.5 秒 |

例如将 `DreadMissileProj=NexDreadArc` 改为 `DreadMissileProj=NexHelix` 可对比螺旋弹道。改为 `DreadMissileProj=none` 可恢复原飞行算法。对已有单位类型单独定义了 Skills 的，请同时把 SkillMotion 加入授权清单，并在该单位面板放入 BtnMotion。默认单位面板已添加，未绑定路径时不显示按钮。

## 配置参考

- [轨迹类型、速度、坐标系、贝塞尔与虚拟圆心](MotionPaths.md)
- [击退、牵引、跳跃、定点抛落与控制权](UnitMotion.md)

下列附加键都使用 `Motion.` 前缀，写在映射指向的入口段。拦截器段只需要 Range 和 Cooldown。距离用格，时间用模拟秒，角度用度。单位和弹体在同一个轨迹算法中运行，渲染的画质和帧率不会改变伤害。

| 键 | 默认值及范围 | 用途 |
| --- | --- | --- |
| FlightTime | 0，0–300 秒 | 0 沿用原弹体飞行时间，正数覆盖整条轨迹时限 |
| LaunchHeight | 省略取发射源高度或既有发射高度，0–256 格 | 指定逻辑发射高度，画面仍从武器挂点出发 |
| SampleTime | 0，0–1 秒 | 0 每逻辑步采一次，正数让曲线和扫掠分步计算，每步最多 64 段 |
| CollisionRadius | 省略关闭，0–16 格 | 弹体扫掠半径，与敌方单位体积半径相加。高速直线也能检测中间目标 |
| HitRadius | 省略按抵达状态和瞄准点判定，0–16 格 | 填写后用末端到当前目标中心的三维距离判断直接命中，锁点弹可以被躲开 |
| Interceptable | no | 允许敌方拦截单位在拦截半径内消除弹体，无直击、溅射与命中位移 |
| TimeLimit | 0 关闭，正数至 300 秒 | 技能和命中效果必填的总时限 |
| Airborne | no | yes 允许越过地面阻挡，结束时查找合法落点 |
| Distance | 0，-256–256 格 | 命中效果相对受击点的距离，负数拉回 |
| Range | 0 关闭，正数至 256 格 | 主动技能施放半径或被动拦截半径 |
| Cooldown | 0，0–3600 秒 | 按单位计时，主动位移与拦截独立冷却 |
| Splash、FriendlyFire | 均为 no | 是否对已有溅射命中、同阵营受击者也施加位移，不修改原武器伤害 |

## 运行边界

- 轨迹使用三维格坐标和相对高度。弹体映射只接管真实 Shell。即时射线、核弹专用流程、飞机自主盘旋和坠毁逻辑沿用原系统。旧弹种不需要新增任何键。
- 命中映射按实际开火武器 ID 读取。只影响存活且能接受位移的单位。独占位移会中断原命令，落地后重新接受指令。显式开放的空中力场保留原导航。跳跃不会自动增加摔伤。
- 默认不检查沿途碰撞。开启后按本逻辑步的单位位置做分段线段与球体检测，取最早接触点。检查敌方单位，排除已死、装载、停靠与潜航对象。建筑和地形没有纳入这项弹体扫掠。拦截由单位范围触发，不会再发射一枚反导弹。开启此功能后查询工作量随单位数与采样段数增长。
- 轨迹错配、引用缺失和引用环不会让未受影响的武器失效。未绑定或路径无效的弹体仍走旧算法。默认不允许一个单位被多个位移或龙卷风同时接管。
- 弹体姿态、尾焰和烟迹历史均来自同一条三维轨迹。全档保留主体和命中提示。缺少 VXL 时继续尝试帧素材，缺图使用原来的曳光回退。无需新增素材。

## 回归测试

在 NEX Engine 根目录执行以下命令。依次检查运动专项、输出单位运动表和运行整个 Beta 套件。

```powershell
dotnet run --project Nex.Tests -c Beta -- --motion
dotnet run --project Nex.Tests -c Beta -- --motion-roster
dotnet run --project Nex.Tests -c Beta
```
