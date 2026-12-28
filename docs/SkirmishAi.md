# Beta 盟军与苏军遭遇战 AI

从工程根目录启动 `run-beta.cmd`，在遭遇战中选择阵营和难度。AI 仅控制自己的基地和单位。五境前哨的默认游玩布景、玩家迷雾、地图脚本和 Alpha 均保持原设置。没有新增尤里阵营、剧情触发器、刷钱或直接生成部队的逻辑。

## 开关与规则

每局创建电脑时读取 `rules/SkirmishAi.beta.ini`。先查当前目录，再查程序目录，同一文件中的同名节合并。键依次按 `[Skirmish]`、阵营、难度、阵营.难度、`[Style.个性]` 覆盖。改完后新开一局生效。INI 本身列出各项出厂值，空格分隔的注释行以分号开头。单位参数、前置、扣费、维修、路径、装卸和武器均由现有游戏规则与世界结算。

- 默认 `Omniscient=yes`。所有难度下，电脑可直接掌握存活敌军和建筑的动态，不派无意义的探路小队。全图情报不会更改玩家迷雾，不赋予武器反隐、对空或反潜能力。载员可计入敌情评估，不能被单独锁定。
- 设 `Omniscient=no` 可切回每方独立视野。此时侦察、单位威胁记忆、建筑记忆和过期位置复查生效。过期地点只能用于侦察。
- `UseStrategy=no` 使用旧逻辑，`Active=no` 停止新策略决策。旧逻辑也用于未加载 Beta 规则的最小世界。开关使用 yes/no。四个难度的默认采矿结算均为 100%。
- 默认个性 Balanced，可选 Rush、Fortress、Economy、Tech。默认不造墙。简单难度关闭工程师夺取、间谍渗透、运输突袭。
- 目标权重按原版建筑编号，编队名单按 NEX 运行时类型名。权重、造价和数量均为非负数。比例写成 0 至 1 或百分数。除特别注明，距离用格，时间用模拟秒且非负，次数和数量使用整数。表中四值依次是简单、中等、困难、噩梦。可通过工程根目录的 `run-rules.cmd` 打开调试台，选择「AI 指挥」直接修改。

|行为|主要参数与出厂值|范围和含义|
|---|---|---|
|决策|ThinkSeconds 2 / 1 / 0.75 / 0.4，OpeningSeconds 120 / 75 / 40 / 20|前者 0.1 至 60 秒，后者仅限制首支地面作战队|
|收入与生产|IncomePercent 100，ForceLimit 40 / 70 / 100 / 140，CashFloor 100|倍率 1 至 500，部队软上限 0 至 1000 含队列，预留资金按货币数|
|出兵|WaveMin 4 / 4 / 4 / 4，WaveMax 5 / 7 / 10 / 12，HomeGuard 1 / 1 / 2 / 2|每队 1 至 100，最大值不小于最小值。每次失利最多增加 ExtraAfterLoss=2，累计最多 4|
|节奏|WaveSeconds 60 / 40 / 25 / 15，ConcurrentTeams 1 / 2 / 4 / 6|间隔至少 1 秒，同时编队 0 至 30|
|经济危机|LowCash 500，LowCashSeconds 90，LowCashTeam 2，LowCashGuard 0|持续低于门槛时允许缩编，资金恢复后取消|
|侦察|ScoutRays 8，ScoutStride 37，ScoutRotate 17，ScoutRetry 120|每环 3 至 64 条射线，步长至少 3 格，每圈调整角度以度计，重复派遣间隔至少 1 秒|
|记忆|ThreatMemorySeconds 36，SiteMemorySeconds 155，RevisitSeconds 600|关掉全图后使用。复查时间为 0 时不保留旧地点|
|选址|DeploySearch 8，DeployFallback 24，BaseSearchRadius 16|展开搜索 1 至 64 格，外围半径不低于内圈，建筑搜索 0 至 80 格|
|重工|KeepFactoryExits yes，FactoryExitLength 6，FactoryExitMargin 2，ClearFactoryDoor yes|前方留 1 至 12 格，左右各留 0 至 4 格。宽车确认门外能容纳车体后驶出|
|造船|NavalMainWaterOnly yes，NavalMinWaterCells 192|仅考虑能连到最大水域的落点，最小连通面积按格数计算，排除池塘与滩涂|
|经济|HarvestersPerRefinery 1 / 2 / 2 / 3，AIExtraRefineries 1 / 2 / 3 / 5|每矿厂 0 至 20 辆矿车。只在有矿时规划额外矿厂|
|基地受损|AIRestrictReplaceTime 0 / 300 / 400 / 450，RepairBelow 95%，ConcurrentRepairs 1 / 2 / 3 / 5|受袭限制按原版逻辑帧计，维修并发 0 可关闭|
|响应|GuardCooldown 8，AlarmRadius 12，DefenderLeash 20，Responders 3 / 4 / 6 / 8，FocusLimit 2 / 3 / 3 / 4|每名守军单独冷却，按距离选人，优先拦截渗透人员，受人数上限和武器限制。响应数可设 0|
|集结与撤退|GatherRatio 55%，RetreatBelow 0 / 18% / 28% / 32%，ServiceBelow 55%，BreakOffFraction 0 / 30% / 40% / 45%|按到场比例、剩余生命、队伍残存比例判定|
|兵力配比|Weight.兵种，Cap.兵种，Need.兵种|候选权重乘需求系数再除以已有与在造数量加一。上限 0 至 500，权重或上限为 0 时不生产|
|特殊行动|Operations yes，UseCapture、UseInfiltration、UseRaidTransport 及各 Use能力名|仍需对应兵种、建筑、合法目标及真实充能。运输每次一队，超武遵循对局总开关|

## 四级指挥

简单仅用突击队和护矿队，保留基地防守，关闭特种行动、超级武器和战损重组。中等开放侧翼、猎矿、攻城、占领、登陆和基本支援。困难开放反装甲、防空、快速应援、伏击、评估局部战力、异地建造、间谍与运输突袭。噩梦增加诱敌、截击、留预备队、输赢记忆和战术切换。

常规平衡个性下，StrategySeconds 每 30 / 20 / 10 / 5 秒更新威胁，最小 1 秒。AdaptiveStrategy 额外启用经济、科技、快攻、总攻、防御、反击、消耗和求生切换。敌军达到 CrisisEnemies 且进入 CrisisRadius 时优先回防，威胁解除后 CounterWindow 秒内可反击。丢失主基地但已经无力重建时，不再一直禁止出击。SalvageDry 仅在矿尽、缺钱、保有生产设施且军队不足时出售多余矿厂。

CombinedArms 让可用的空海军与支援行动协作。SequenceAttacks 在有待命兵力时缩短后续出击间隔。波次不早于 OpeningSeconds，工程师行动、护矿和基地应援单独计算。LearnRoutes 按入场区域和编制成败调整选择，只在一局内有效。Outposts 在符合科技、资金、远矿和安全条件后生产额外基地车并检查路径。空投、登陆、铁幕、超时空和其他支援照常要求合法使用条件。生产优先级和战术评分并不保证每局都会出齐每种兵。

## 作战小队

在 `[Skirmish]` 中，`Squads=yes` 默认启用地面作战小队。设为 `no` 后沿用临时波次。全图情报开关独立生效。空军和海军沿用出动系统，工程师、间谍、运输突袭和侦察沿用各自任务。小队编号只在本局本方有效，可从测试日志读取。

|小队|默认规模上限|编制与任务|
|---|---:|---|
|Assault 突击|5 / 7 / 10 / 12|盟军用灰熊、幻影或步兵，苏军用犀牛、天启或步兵。正面集结后合击重点建筑|
|Flank 侧翼|6|以装甲车辆为主，从侧向集结点绕进，重点打供电、生产和雷达设施|
|Raid 猎矿|5|优先机动装甲，盟军可带多功能步兵车，苏军可带恐怖机器人。优先打矿车和矿厂|
|Siege 攻城|6|光棱坦克或 V3 担任火力核心，其他队员在附近护卫。遇防御工事且已有核心和护卫时优先成队|
|AntiAir 防空|4|发现空中威胁后优先对空或掩护主力|
|Hunter 反装甲|6|敌车较多时以针对车辆的队员带队|
|Decoy 诱敌|3|接近防御位置后回撤，缩短后续协同间隔|
|Cutoff 截击|5|针对移动车辆，选择目标后方的侧向位置|
|Guard 护矿|3|野外矿车遇到可对其造成威胁的敌人时，就近抽调能还击的地面单位。威胁消失后短暂跟随，随后释放|

小队实际人数取决于可用兵力、留守门槛和难度。遭遇战只用己方现有单位补缺，缺少核心时提高正常生产优先级。阵亡、易主、登车、维修、自动撤退时释放原席位。损失队长后从队内按核心类型顺序、生命比例接替。重组沿用原编号和总超时，未达门槛的部队不会永久等待。

|设置|默认与范围|
|---|---|
|SquadPlans 和 Plan.队名|各难度列表和权重见调试台。权重为 0 时不选。RepeatPlanFactor=0.4 在同类队已出动时生效，范围 0 至 1|
|SquadCore.队名、SquadSupport.队名|在阵营节里用逗号列出优先类型。CoreSlots 均为 2，范围 1 至 100。SupportSlots 依次为 2、1、1、2，范围 0 至 100。剩余席位按可用兵力补齐|
|SquadSize.队名、SiegeMinimum|规模受 WaveMin 至 WaveMax 限制，最多 100。优先攻城时最低 3 人，可填 2 至 100。保留 HomeGuard 和低资金缩编|
|PrioritizeGuns、GunReserve、GunProductionBias|默认开启，看到 SiegeTargets 中的建筑时，低于 1 门远程火力优先生产，范围 0 至 10。在正常预算、科技检查后乘 5，倍率至少 1|
|目标选择|SiegePlanFactor=2，SiegeTargetBonus=105，FlankTargetBonus=55，MinerBonus=75。RaidNeedsEconomy=yes 需要已发现的矿车或矿厂。SharedTargetCost=45 减少重复出击，AirAssistBonus=48 鼓励空中协同。分值与倍率均非负|
|SquadReinforce、SquadProductionBias|默认开启，缺编兵种生产权重乘 1.8，最小 1。每 5 秒检索 27 格内空闲队员，累计最多 5 名。SquadFillSeconds 至少 0.5 秒，SquadJoinRadius 至少 1 格，SquadFillLimit 为 0 至 100|
|SquadReformLimit、SquadReformSeconds|残存比例低于 BreakOffFraction 时，最多重组 1 次，范围 0 至 8。时限 40 秒，最短 1 秒。SquadHomeRadius=12 格，至少 1 格。SquadReformRatio=65%，范围 0 至 100%。WaitForLeader=yes 要求现任队长也回到集结圈|
|SquadFollowLimit|默认最多连续转攻 1 次，范围 0 至 20。每支小队仍受 TeamTimeout 总时限约束|
|SquadAirCover、ProtectGuns、AvoidMinimumRange|默认开启。AirCoverMargin=1 格，GunStandOff=2 格，均非负。EscortRadius=5 格，EscortLeash=10 格，均至少 1 格|
|GuardMiners、GuardSquads、GuardSize、GuardMinimum|默认开启，独立于地面出击上限。最多 1 支，范围 0 至 10。至少 2 人、最多 3 人，范围 1 至 16|
|GuardCheckSeconds、MinerAlarmRadius、GuardDispatchRadius、GuardQuietSeconds|默认每 1.5 秒检查，最短 0.2 秒。矿车周围 11 格预警，24 格内调兵，解除威胁后等待 6 秒。调兵半径至少 1 格，其他值非负|

## 五境前哨验证

从工程根目录在 PowerShell 运行。测试使用与游戏相同的规则、地形、世界更新和胜负判定。试验机独立启动，不会改变游戏主菜单里的前哨。P1 是 `--enemy` 指定的电脑，P0 是另一方。输出的 Victory 和 Defeat 以 P0 为准，Ongoing 表示在规定时间内尚未分胜负。

```powershell
$env:RA2_DIR = (Resolve-Path '.\assets\YR').Path
dotnet build Nex.Tests/Nex.Tests.csproj -c Beta
$test = '.\Nex.Tests\bin\Beta\net10.0\Nex.Tests.dll'
dotnet $test --frontier-ai --case command --seconds 220 --difficulty nightmare --enemy allied
dotnet $test --frontier-ai --case outpost --ai sandbox --credits 100000 --seconds 920 --difficulty nightmare --enemy soviet
dotnet $test --frontier-ai --case intel --enemy allied --expect full
dotnet $test --frontier-ai --case squads --enemy allied --hz 60
dotnet $test --frontier-ai --case regroup --enemy soviet --hz 60
dotnet $test --frontier-ai --case escort --enemy allied --hz 60
dotnet $test --frontier-ai --case cover --enemy allied --hz 60
dotnet $test --frontier-ai --case standoff --enemy soviet --hz 60
dotnet $test --frontier-ai --ai both --enemy soviet --seconds 720 --expect full,economy,wave,squad,combat
dotnet $test --frontier-ai --ai enemy --enemy allied --seconds 480 --expect full,sight,production,takeover,resolved
dotnet $test --frontier-ai --ai sandbox --enemy soviet --seconds 900 --expect full,economy,production,tech
dotnet $test --frontier-ai --ai both --enemy soviet --difficulty hard --seconds 720 --expect full,economy,production,sight,wave,attack,combat
dotnet $test --frontier-ai --case yard --enemy soviet
dotnet $test --frontier-ai --case miners --enemy allied
dotnet $test --frontier-ai --ai sandbox --case raid --enemy soviet --seconds 340 --expect defense,defend
dotnet $test --frontier-ai --ai sandbox --case blackout --enemy allied --seconds 340 --expect power
dotnet $test --frontier-ai --case special --enemy allied --hz 60 --seconds 115 --expect support,capture,spy,transport,takeoff,airhit,shiphit,shorehit
dotnet $test --frontier-ai --case coast --enemy soviet --hz 60
dotnet $test --frontier-ai --case shield --enemy allied --hz 60
```

改为 `Omniscient=no` 后，情报用例使用 `--expect fog`，互打用例可用 `--expect fog,scout,sight`。互换阵营可将 allied 与 soviet 对调。苏军特殊用例去掉 spy 和 takeoff。仅 standoff 要求苏军。难度可选 easy、normal（也接受 medium）、hard、nightmare。

小队专项用例预置兵力和敌情。squads 模拟队长阵亡，regroup 保留队长并重创其余队员，escort 安排野外矿车遭伏击，cover 让敌机接近正在攻击地面目标的小队，standoff 在 V3 的最小射程内放置目标。两项武器用例都会核查重新锁定和实际命中扣血。

普通开局在五境前哨补齐两处起点和矿区，每方默认 10000 资金、1 辆基地车。both 两个电脑互打，enemy 对方只有静态基地，sandbox 不放对手且不判胜负。突袭、断电、矿车全损与主基地被拆发生于测试程序内。special、coast、shield 使用预置兵力、视野或充能以检验实战结果。它们不能证明自动开局必然生产这些单位或完成充能。一般用例每秒 15 步，观察高速弹体建议每秒 60 步。

日志会区分 AI 命令和世界中实际发生的易主、命中、护盾、卸载、卸矿、重建等事件。没有满足预期的检查会让进程返回非零退出码。

`SquadForm` 记录编制，`SquadLeader` 记录队长更替，`SquadFill` 记录补员，`SquadBack` 和 `SquadReform` 记录回撤与再出发，`SquadFire` 表示已锁定，`SQUAD_HIT` 表示测试中观察到的弹体命中和扣血。普通对局可用 `--expect squad,reinforce,recoverteam` 要求发生相应事件。关掉编组后改用 `--expect legacy` 验证仍有普通波次且无小队。
