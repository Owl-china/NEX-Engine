# Beta 单位死亡行为 DeathTypes

编辑工程的 [rules/DeathTypes.json](../rules/DeathTypes.json) 并重启 Beta。启动时优先读工作目录的 rules，其次读程序目录的 rules。找不到文件时使用编译时内嵌的同一份默认表。武器规则先于死亡表加载。

## 让多个单位复用一个死亡类型

`Types` 是命名定义，`Bindings` 把引擎内部单位 ID 绑定到类型数组。只改某机型时保留原有的两个分类条目。下面展示完整的绑定段，示例会改变入侵者的死亡伤害，默认未启用。

```json
{
  "$fixed": ["A","B","C","D","F","G","H","I","J","K"],
  "$rotor": ["Rotor"],
  "orca": ["Retaliate"],
  "example_jet": ["Retaliate", "D", "D"]
}
```

再把下面的条目加入 `Types`。这里继承 D 的空中解体、部件时序和其余运动参数。仅调低滚转、改变阻力和碎块弹性，并设置两组动作。

```json
{
  "Retaliate": {
    "Base": "D",
    "Fall": { "RollRate": 0.8, "Drag": 0.42 },
    "Fragments": { "Restitution": 0.15 },
    "OnDeath": [
      { "Animation": "s_bang48", "Scale": 0.75, "Duration": 1.2 },
      { "Weapon": "OrcaMissile", "Target": "Killer" }
    ],
    "OnImpact": [
      { "Animation": "Explosion", "Scale": 1.1 },
      { "Weapon": "OrcaBomb", "Target": "DeathPosition" },
      { "Weapon": "OrcaBomb", "Target": "ImpactPosition" }
    ]
  }
}
```

- 类型名和单位 ID 忽略大小写。字段名区分大小写。精确单位 ID 优先，其次才为空中的飞机选择分类。固定翼默认使用十种类型，旋翼机使用独立的 Rotor 参数，保留原先 C 的旋翼机表现。未绑定的地面单位及已停靠飞机保持旧流程。
- 池中每项占一个抽选位置，重复可以增权。同一单位编号在相同配置下稳定复现。上例的 example_jet 仅为占位 ID。
- `Base` 可引用另一类型。Fall、Fragments 按字段覆盖，Release、OnDeath、OnImpact 整组替换，空数组清空父项。改为非 Scheduled 类型时请同时清空继承的 Release。循环继承、错误标签、空池、缺失引用会阻止错误配置生效。
- 若已有旧的 FlightCrash.json，把 Modes 字符串拆为数组放到 Bindings，并从旧文件删去 Modes。几何与机型参数仍在 [FlightCrash.json](../rules/FlightCrash.json)。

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

## 运动标签

长度用格，时间用秒，角度用弧度。Fall 作用于坠机主体，Fragments 作用于脱落大部件。单步最长 1/60 秒。参数是游戏物理近似，模型切割不参与空气动力计算。

| Fall 标签 | 效果与默认值 |
| --- | --- |
| SpeedScale、MinSpeed、Sink | 初始水平速度取生前速度乘 0.95 与 2.2 的较大值。初始向下速度为 0.68 |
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
