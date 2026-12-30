# 数据复算与证据说明

[回到总表](ECS250.md) · [交互面板](dashboard.html) · [下载原始记录和复算工具](evidence.zip)

## 复算现有数据

在独立空目录解压 evidence.zip。需要 Node.js 和 PowerShell 7。采集机器使用 Node.js 24.24.0、PowerShell 7.7 和 .NET SDK 10.0.401。统计脚本仅使用本地文件与 Node.js 标准库。离线复算不启动游戏，也不要求安装 .NET 或取得游戏资源。

在解压目录运行以下命令。新建的 report18 目录会得到统计表、主文档和交互面板。若已有同名输出，脚本会更新它们，请在单独目录进行。

```powershell
pwsh -NoProfile -File .\offline19.ps1
```

如需核对项目内的结果，在复算时加上 `-compare "项目内本报告所在目录的完整路径"`。脚本逐个文件比较 SHA-256。notes25 中的专项说明是静态文档，会原样复制。压缩包本身不递归包含在复算结果中。项目内报告可用 `node audit19.cjs "项目内本报告所在目录的完整路径"` 校验样本数、对照、统计和链接。

## 证据如何对应

- `next-runs.csv` 逐行记录独立进程的编号、开始时间、轮询数量、重叠标记、进程号和退出码。每次运行保留同名前缀的输入 INI、实际帧表、GPU 时间戳、阶段统计和可用日志。首个无有效帧的启动 LA0 只保留诊断材料。启动顺序以实际记录为准。
- L 为主压测和早期探索。编号 9 起按相同场景配对。A 与 S 是主对照，独立排布使用 P 与 U，对应同一套原版与 ECS 逻辑。更早轮次里出现的相同字母需连同轮次识别。加载第一个有效画面以后才开始实时统计。对照详见 [每场数据](runs.csv) 和 [每对数据](pairs.csv)。
- V 和 K 为两批固定步采图。V 对照 A 和 S，K 对照 S 和 W。BMP 保留在本机 `D:\Codex媒体\临时文件\2026-12-30\NEX-ECS18` 与 `NEX-ECS19`。统计包不重复存图片。逐像素结果、分辨率和各图散列分别见 [主验证](visual.csv) 与 [编队验证](visual19.csv)。离线解压可核对保存的散列，重新计算像素差仍需要原始图。
- R 是选择与编队专项。S 和 W 的计时方式相同，W 多一个有序列表的按需查询索引。开局选择和编队人数在每场帧表第一行记录。K 的采图开销和 R 的计时没有混合。
- H 是编队的独立空选复测。O 每次调用索引后再以旧算法核验命中的序号与对象，.rain20 的建桶列是两类查询共享数据，只取一次。C 每组由 S、W、Z 三个启动组成，六轮使用全部排列。F 由 A 和 Z 组成，每对输入文件完全相同。普通构建与合并后带探针的构建不混用。
- D 复核复合场景固定步。D1、D2 的最后画面编号为 1,980，共推进 1,981 步。D3、D4 的最后画面编号为 1,979，恰好 1,980 步。所有实机固定步从编号 0 的画面就执行一步。快照后缀 step60、step180 沿用工具的画面编号。无渲染回放按其自身步数计。详见 [复合环境核验](Replay.md)。
- 预备的合入后独立实机验收 P 没有运行。详见[版本说明](Integrated.md)。L 批次末尾的版本字母 P 仍表示早期独立布阵程序。
- 合入时 21 个改动路径逐项匹配冻结版。随后运动组在 Unit.cs、GameWorld.cs 和测试 Program.cs 继续集成。P 的源码快照为 formal24，隔离构建目录为 terrainPI24A。逐路径散列见 productSources24.csv，产品抽测的规则配置与程序集散列见 productBinaries24.csv。join24.ps1 复用原插桩，phase24.cjs 匹配了合入后音频入口增加的 delta 参数。正式游戏不包含这些测量脚本。
- N 属于未完成的独立复测，复用 EP 和 FZ。计划的启动顺序见 quiet-jobs.json。重试保留原始轮次并增加 R 与序号。完成且有台账的 96 场分成 51 组，22 对通过完整筛选。见[负载复核](Quiet.md)和[取舍表](screening.csv)。
- hostF21.csv 从 F 的中途开始。hostClean25.csv 为 hostN21.csv 的完整前缀，已排除尾部损坏数据。observerTimes21.csv 记录原始帧表结束时间。复算仅使用这些时间，缺失不补。observer21.cjs 和 supplement25.cjs 复核判定。
- stepReport21.cjs 解析实机 .out 中已有的 `perf frame` 和 `perf-state`，复算 [F 组](Stages.md)的同进度 13 段耗时。tradeoffs25.cjs 连接共有进度和逐对帧率，检查[不同指标的变化方向](Tradeoffs.md)。waveChecks20.cjs 把同一场景 F/G 两份 .waves20 按字节核对。这里 F/G 仅指 M3 和 M4 的两种临时采图程序。
- 引擎插桩源树 EA 与 ES 对照了 79 份同名 C# 文件。verifyEngine20.ps1 还对 EP 和 FZ 的 Nex.Engine 1,960 个、Nex.VxlGeometry 27 个带方法体的方法按元数据顺序比较方法名、签名和 IL 字节摘要，结果在 il20.csv。比较范围不含完整资源、调试路径和元数据，不代表所有二进制文件逐字节相同。
- M 在本机 `D:\Codex媒体\临时文件\2026-12-30\NEX-ECS20` 采集积水专项画面。原始平移组与同版本复拍详见 [原始像素数据](visual20.csv)。后续控制输入的采图另列 [控制条件](ImageChecks.md) 和 [像素数据](locked20.csv)。
- J 是相同 ECS 构建的运行时诊断。启动参数与进程选项另见 jit-trials.csv。Y 是绘制计时探针，按帧同时保留 .cpu19 和 .csv，不能用来替换主对照。
- `schedule18.json` 列出模拟用例、处理器可见数、对应步数与版本轮换。每个用例对应 sim10-*.ini、逐步 steps.csv 和该批次的 pair-*.log。T0 是原版，S 已做 ECS，W 额外启用编队索引。同一进程里通过各自的 AssemblyLoadContext 隔离版本静态状态。查询专项另用 roster-cases.json 和 sel19a 至 sel19c。边界风险以 pair-risk19b.log 和 replayRisk/Program.cs 为准。
- `sources18.csv` 保留各源码版本的文件散列。base 为初始版本，s 为 ECS 运行版本，ts6 补入回归，tw19、tw19b 是编队的首次及反馈修订版本。tw20 是加入积水查询后的 Z。formal18 与 formal20 为第一批和组合版合入时的正式源码快照。verifiedProduct 列只检查本轮直接改动的路径。后续运动系统改动了 GameWorld.cs、Unit.cs 和测试入口，合入后的源码另以具体散列留档。程序集、部分正式规则和补丁的散列见 assemblies19.csv。回归与启动检查另保留对应文本日志。

## 复现实机时的限制

本次使用用户指定的 250×250 独立性能场景。没有向正式地图添加测试布景。每个试验字母表示哪个版本取决于运行前缀。原始游戏资源、完整工程、编译输出和运行时缓存未放入统计包。重新采集需要与散列匹配的工程、资源、编译环境和隔离输出。归档中的源文件、项目差异和启动脚本用于追溯，部分包含本机路径。不要在当前正式工作区重复应用补丁或直接运行构建脚本。

1. 在隔离副本按 `ecs18.patch`、`selection19.patch`、`rain20.patch` 还原三次相邻变更。原始版本文件匹配时，三份差异都使用两级路径前缀。主样本只对照 A 与 S，编队样本只对照 S 与 W。积水轮换用 S、W、Z，组合版最终验收从 A 直接比较 Z。
2. 实机使用 go18.ps1、Probe250.cs 和 Benchmark250.cs 等插桩。独立位置排布叠加 Layout17。编队专项使用 RosterBench19，RS 对照 RT。RT 通过 overlay19.cjs 把成员变更叠加到带计时的核心文件，保留原来的计时和冰面接口。整套替换核心文件的早期构建没有用于结论。RZ 在 RT 之上加入积水查询，RO 是逐次比对工具。EP 与 FZ 使用相同的 Layout17 布阵方法。采集参数以每个编号的 INI 为准。
3. 每场启用独立进程，先校验地图尺寸、实际单位数和画质。另有游戏运行时停止批次，留存发生干扰的样本并补测整对。先后顺序交替。固定进度应核对 .state、.step60、.step180、.traj，实时场不要求结束世界相同。
4. 模拟用例每步轮换版本计时次序，比较结束后再写记录。装载与武器反例是独立的故障注入，不能从中推断日常玩家的发生率。程序设置、缓存、背景负载、驱动和战斗减员都会影响另一轮的实际性能。

## 本地原图复核

原图目录和压测状态文件均在时，可在解压目录运行以下命令。只在当前 PowerShell 进程设置两个路径变量，输出写到新的 CSV。

```powershell
$env:NEX250_VERIFY_BMP = 'D:\Codex媒体\临时文件\2026-12-30\NEX-ECS18'
$env:VISUAL_TABLE = 'review18.csv'
node visual18.cjs V1A/V1S V2A/V1A V3A/V3S V4A/V3A
$env:NEX250_VERIFY_BMP = 'D:\Codex媒体\临时文件\2026-12-30\NEX-ECS19'
$env:VISUAL_TABLE = 'review19.csv'
node visual18.cjs K1S/K1W
```
