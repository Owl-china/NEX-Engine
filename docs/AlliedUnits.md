# Beta 盟军单位与操作

范围由 BuildTabCatalog 的盟军步兵、载具两页决定。12 种步兵、8 种地面载具、5 种海上单位和 5 种飞机，共 30 项。另有驱逐舰的反潜机和航母自动出击编队。沿用现有生产前置、阵营列表、运动时钟和四级晋升。

| 单位 | 操作和效果 |
| --- | --- |
| 美国大兵 | 部署换用 Para。点己方可驻军的战斗碉堡进入，选中碉堡后再点一次撤出。 |
| 重装大兵 | 展开后换导弹、防空并免碾压。要塞内可以使用导弹。 |
| 工程师 | 点敌方完工建筑占领。点己方建筑优先拆除已放置的炸药，否则消耗工程师修满受损建筑。 |
| 军犬、狙击手 | 攻击步兵。军犬能识破伪装和近身扑杀。 |
| 火箭飞行兵 | 越过地形，对地对空，按空中目标接受攻击，不占机场。 |
| 间谍 | 点击步兵复制外观，点自身还原。普通渗透消耗间谍。电厂停电，矿厂转移半数资金，兵营或车厂给新兵或新车初始军衔，雷达清除玩家探索记录，实验室提前解锁相应特殊兵种，超级武器重置充能。Ctrl 点敌方建筑仍能单独窃款并保留间谍。金额不超过对方账户余额。 |
| 海豹、谭雅 | 两栖通行，步枪或手枪打步兵，贴近舰船、建筑安放定时炸药。谭雅还能炸载具、恢复生命，免疫心控。 |
| 超时空军团兵 | 移动后按距离恢复。持续照射使目标暂停行动，多人可协作，失去全部照射后进度清零。 |
| 超时空突击队、心灵突击队 | 均能炸楼。前者会传送，后者能识破伪装、控制非免疫目标。替换目标、控制者死亡或进入运输工具时释放受控单位。 |
| 灰熊、幻影、光棱 | 灰熊保留移动开火和精英双发。幻影保留复制外观，隐蔽状态影响锁定。光棱命中后按距离折射，精英使用加强武器。 |
| 多功能步兵车 | 空车双弹，乘员决定武器和炮塔。工程师在车内保留周围自动维修，点击受伤友车可接近定点修理。 |
| 机器人坦克、战斗要塞 | 前者需要完工且有电的控制中心。后者可碾压非抗碾压载具，5 名乘员各自索敌和装填。 |
| 超时空矿车、基地车 | 保留矿车采集、传送卸矿和基地展开、收起。矿车免疫心控，基地车抗要塞碾压。 |
| 登陆艇、潜艇 | 登陆艇保留 12 点容量，单件上限 6。共用潜艇限海上目标，保留手动浮潜。 |
| 驱逐舰、神盾 | 驱逐舰保留舰炮和鱼鹰自动、手动反潜。神盾保留多目标防空。 |
| 航母 | 攻击命令派出 3 架内置攻击机，回收后装填，被击落后补充。自造舰载机仍用原甲板机位。 |
| 入侵者、黑鹰及两种舰载改型 | 对载具使用 Maverick 系列，步兵、建筑和地面保留炸弹，空空导弹独立计数。 |
| 夜鹰 | 悬停、指定落地、机炮和 5 人运输。 |

## 规则与差异

以本机 YR 的 expandmd01/rulesmd.ini 为功能参照。游戏按媒体、共用规则、rules/rulesmd.beta.ini 的顺序加载。以下均为 Beta 配置。未提供的原版资产不需要另行下载。

- 单位段的 NexType 指向内部类型。Targets 可组合 Infantry、Vehicle、Ship、Sub、Air、Building，Surface 包含步兵、地面载具、水面船和建筑。DeployTargets 控制展开后目标。Primary、Secondary、ElitePrimary、EliteSecondary 关联武器段。Damage 为生命点，ROF 为 15 帧每秒的逻辑帧，Range 按格，Burst 最少 1 发。Armor 1–7 对应无甲、布甲、板甲、轻、中、重、建筑。Verses 按列取百分比。
- 单位段中的 Crusher、Crushable、DeployedCrushable、OmniCrushResistant、DetectDisguise、ImmuneToPsionics、Swim、LethalBite、OpenTopped 和 Erase 均为 yes/no。JetHeight 是格高，Regeneration 为生命点/秒。IFVMode 从 0 起，索引对应 Weapon1–17 和 EliteWeapon1–17，炮塔由各 TurretWeapon、TurretIndex 配对。ShrapnelCount 限定首轮折射数，ShrapnelWeapon 指定分支武器。
- NexAbilities 的 Enabled 默认 yes，控制能力绑定，普通单位和武器数值仍按各自段加载。布尔值写 yes/no，距离、帧数、时间、倍率均非负。EliteRank 默认 2，RevealRange 默认 9 格。SpyPowerBlackout 默认 1000 帧，SpyMoneyStealPercent 为 0–1，默认 0.5。SpyFallbackCredits 默认 1000，ConsumeSpy 和 AllowCashRaid 默认 yes。建筑类型列表使用游戏内部名。ControlLimit 默认 1，ControlCooldown 默认 5 秒。
- ChronoMinimumDelay 默认 16 帧，ChronoDistanceFactor 默认每帧 48 个距离单位，每格 256。EraseRate 默认每秒 15 倍武器伤害，累计至最大耐久完成。C4Delay 默认 0.03 分钟，C4Cooldown 默认 3 秒。CaptureRange、GarrisonRange 默认 1 格，InfiltrationRange、DemolitionRange 默认 1.5 格。RepairRadius 默认 3 格，RepairFraction 默认每秒 0.015 倍最大生命。GarrisonSites 默认 nabnkr，MaxNumberOccupants 默认 5。
- CARRIER 的 StrikeCount 支持 0–32，默认 3。StrikeRange 默认 25 格，StrikeHP 默认 75，RecoveryFrames、ReplacementFrames 默认 150 和 600 帧。StrikeCraft 复用 orca_cv 的机体和飞行系统，StrikePayload 使用 HornetBomb。编队按需从机库起飞，未另外制作黄蜂模型。
- 当前城市展区的装饰楼没有可驻军的世界实体，驻军只对实际配置的建筑生效。超时空抹除、心控与炸药复用现有状态和死亡事件。建筑护甲合并为一档，保留现有科技树、经济及舰载改型。以上实现没有逐帧对照原游戏可执行文件。
- 所有画质档使用同一套逻辑，复用已存在的角色、机体和效果。验证命令为 dotnet run --project Nex.Tests -c Beta。设置 RA2_DIR 指向本机 assets/YR 可同时验证素材加载路径。

