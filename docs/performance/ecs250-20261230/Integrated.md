# 正式工程合入与稳定性记录

[总报告](ECS250.md) · [活动调度入口](Mechanisms.md) · [逐对收益与回退](Tradeoffs.md) · [复合场景回放](Replay.md) · [负载复核](Quiet.md) · [复算说明](Reproduce.md)

## 版本及验证范围

| 版本 | 验证方式 | 可回答的问题 |
|---|---|---|
| A 与 S | 原始副本与 ECS 阶段对照 | 活动筛选、只读批量处理和查询复用对模拟的影响 |
| S、W、Z | 选中、编队、积水、相机和画面对照 | 分开检查选中成员查询与积水候选筛选 |
| A 与 Z | 同一基线下的 31 种配置、124 对实机 | 三阶段一起使用时的帧率、模拟步速、CPU、GPU、加载与回退 |
| 合入时的正式工程 | Beta 与 Alpha 回归、Beta 构建、资源检查、源码散列 | 功能集成与变更范围 |
| 合入后独立采样构建 | 编译与输入核对 | 验证能够构建。未产生新的正式版实机性能数值 |

本轮面向 250×250 性能地图。冻结版并未降低正式画质、缩减出场单位或改写模拟时间步。持续高密度组在隔离进程设置了额外生命值，表中已分组。其他场景沿用原生命值。各性能版本的场次和对照关系见[复算说明](Reproduce.md)。

### 正式合入

- 共 21 条变更路径。合入时逐项与 Z 的相应文件匹配。后续版本保留 838 个源码及工程条目的散列。触及原 21 条路径的后续运动集成集中在 GameWorld.cs、Unit.cs 和 Nex.Tests/Program.cs。详见压缩包中 sources18.csv、productSources24.csv、productBinaries24.csv。
- 三阶段集成后的正式工作区当时通过 Beta 25,973 项、Alpha 2,110 项，均为零失败。Beta 游戏构建零警告、零错误。五境前哨和烬冠火山启动脚本完成资源检查。资源检查不计为实机性能样本。
- 发布前只读复核发现其他部门仍在更新中立生物与界面，涉及 AlliedOperations.cs、GameWorld.cs、Unit.cs 和 Nex.Tests/Program.cs。没有用旧测试副本覆盖这些变动。本页回归数量与冻结版 FPS 各有其对应版本，后续开发版本需另行验证。
- 跨部门复核及反例见[反馈清单](feedback.md)和[原有边界问题](Selection.md)。公开乘员表在反转下车顺序后被旧引用追加，可能越界。人为提供不存在的 IFV 武器时，旧抹除状态可能残留。正式配置的 CRM60 可正常清除。保留反例供功能归属方确定处理策略。

## 追加采集中断

2026-12-30 本地时间 13:24 左右，追加 4K 复合场景过程中系统发生异常重启。Windows 系统事件 41、1001 和应用程序错误报告记录了错误码 `0x1000007E`、异常参数 `0xC0000005`，故障分类为 `AV_FLTMGR!FltpFreeFileNameInformation`。这只说明系统记录的异常位置。原因尚未确定，不能归因于游戏、ECS、显卡、某个驱动或任一具体操作。

微软将该错误描述为系统线程异常，参数对应访问冲突。FLTMGR 属于 Windows 文件系统筛选管理器。参见[停止码](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/bug-check-0x1000007e--system-thread-exception-not-handled-m)、[异常参数](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/bug-check-0x7e--system-thread-exception-not-handled)和[筛选管理器](https://learn.microsoft.com/en-us/windows-hardware/drivers/ifs/filter-manager-concepts)。

主对照与固定步回放均已在此之前完成。中断后暂停新的高负载实机任务，只做离线核验。10,188 个候选文本文件中检测到 4 个含零填充的文件，受影响部分未参与统计。追加 N 批次的筛选与缺口见[中断记录](Quiet.md)。预备的 P 组没有启动，不能据此承诺当前工作区的实机上限。证据包不含系统转储或完整 Windows 事件日志。

## 验收重点

同进度模拟总计缩短与实际显示提速需分别判断。优先关注窗口 5,000 单位及复合环境回退、天气与运动阶段、占格分离和清理。系统稳定性得到确认后，再安排受控的独立复测。