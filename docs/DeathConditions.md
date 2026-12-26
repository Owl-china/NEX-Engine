# 致死条件与首断翼

Beta 在载入死亡类型之后读取 [rules/DeathConditions.ini](../rules/DeathConditions.ini)。改动后重新启动。没有该文件时沿用类型绑定。各画质档位共用完全相同的判定，不消耗对局随机序列。

## 判定顺序

1. 只在致命一击记录来源、命中方向、护甲修正后的伤害和超出剩余血量的部分。普通擦伤不改变后续判定。
2. 抓帧指定的预览模式优先。默认跳过拥有专门绑定的单位 ID，保留它们自定义的死亡表现。
3. 依次检查 `[DeathConditions]` 的 `Order`，第一个满足全部条件的段决定抽取池。没有匹配时使用原有机型和类别绑定。缺失来源的直接扣血不会假设命中方向。
4. 对单位编号生成的稳定抽签值按权重取余并选出一个 DeathType。不同单位可选出不同结果，相同编号、条件和配置稳定复现。命中翼侧只影响使用 FirstWing / OtherWing 的断裂计划，明确指定 Port 或 Starboard 的条目不受影响。

本次默认表给固定翼设置核爆、超量伤害、低空、激光类弹头、失电类弹头、燃烧类弹头、防空炮、导弹和侧面命中条件。激光、失电和燃烧按实际弹头名称匹配。没有对应武器的对局中不会凭空触发。需要让机型专有池也受某一条条件影响时，只在该段写 `OverrideBinding=yes`。

## 示例

把下面一段加入 INI，并在 `[DeathConditions]` 的 `Order` 内放入 `OrcaLow`。放在越前面优先级越高。此例只影响在离地 0.9 格以内被导弹直接命中的入侵者，机腹滑撞与触地弹跳的抽选权重为 3 比 1。

```ini
[OrcaLow]
Type=Fixed
Unit=orca
Cause=Shell
Projectile=Missile
MaxAltitude=0.9
Modes=H:3,K:1
HitWing=Near
OverrideBinding=yes
```

## 参数

各列表以英文逗号分隔，单键下任一项命中即满足，多个条件键需要同时满足。字段名、枚举和 ID 均忽略大小写。可选筛选键省略时不限制。

| 键 | 取值与默认 |
| --- | --- |
| Enabled | 全局段及各条件段均可设置，默认 yes。接受 yes/no、true/false、1/0 |
| Order | 全局段必填，按顺序列出条件段名，不得重复 |
| Type | 条件段必填。Fixed、Rotor、Parked、Vehicle、Infantry 分别指空中固定翼、空中旋翼机、地面飞机、其他载具、其他步兵单位 |
| Unit、Source | 目标单位和致命伤来源的内部类型 ID。防御建筑用其建筑 ID，例如 naflak |
| Weapon、Warhead | 攻击武器及弹头 ID。建筑直接扣血没有武器段时可用 Source 识别 |
| Projectile | Bullet、Shell、Arcing、Missile 或 Bomb，按已解析的抛射体类型筛选 |
| Cause | Direct 普通扣血、Shell 弹道直击、Splash 溅射、Defense 建筑直接攻击、DeathExplosion 阵亡自爆、Crush 碾压、Flip 掀翻、Nuclear 核爆、Lightning 闪电、AcidRain 酸雨、Hail 冰雹、TransportLoss 运输工具或母舰损失 |
| Direction | Front、Rear、Port、Starboard、Unknown。按机头朝向判断，主分量相等时算前后方向。直击取发射点，溅射取爆心，没有方向坐标时可取来源中心。重合或无来源时为 Unknown |
| MinAltitude、MaxAltitude | 离地高度，格，非负，含边界 |
| MinDamage、MaxDamage | 致死伤害，耐久点，非负，含边界 |
| MinDamageRatio、MaxDamageRatio | 致死伤害除以满耐久，非负，可超过 1 |
| MinOverkill、MaxOverkill | 超出剩余耐久部分除以满耐久，非负，可超过 1。掀翻采用造成冲击的原始伤害值，强制死亡不计额外过量部分 |
| Modes | 必填，现有死亡类型 ID，可写 ID:权重。默认权重 1，权重为正的 32 位有符号整数，总和不能超过 4294967295 |
| HitWing | Default 沿用预设，Near 先断受击一侧，Far 先断对侧，Port / Starboard 固定左翼 / 右翼。前后或未知方向的 Near 和 Far 沿用预设 |
| OverrideBinding | 默认 no。yes 允许该段覆盖专有单位绑定 |

数值区间默认最小为 0、最大不限制。区间反向、未知标签、引用不存在的死亡类型、空权重池等配置错误会阻止替换原规则。禁用某一段时可保留尚未登记的模式名称。
