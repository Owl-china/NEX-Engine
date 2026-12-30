# 盟军航电指挥台

在 Beta 主菜单打开「游戏设置 → 盟军侧栏」。航电在原默认位置，经典与增强仍可单独选择。其他阵营、观战和地形预览不启用本套交互。侧栏取用游戏已加载的原版图标。评审样机的预置战况、评审按钮、备注和导出功能留在评审页。

## 局内操作

| 区域 | 操作 |
| --- | --- |
| 右侧 | Q 建筑，W 防御，E 步兵，R 载具。再次按 R 切换军种。点击图标后在地图选址，成功落地才扣款并开工。Shift 连续放置或批量下单，中键点产品定位生产者。 |
| 调度 | Shift+X 或点击右下生产总览，筛选施工与生产。点击订单暂停或继续，拖动调整同厂顺序。订单退实付，工地按配置退费。生产总览按在产生产线和工地显示最多三行。 |
| 生产设施 | 选中后可启停单条生产线、设置集结点、维修或停止维修、确认出售。战车工厂升到二级可满足战斗要塞的等级条件，原有科技前置仍生效。供电不足暂停升级。 |
| 单位 | 点击混编中的兵种筛选，点击耐久条筛伤员。Ctrl 加数字建队，单击选队，再次选择定位。点编队页码切换前五队和后五队。取消选择后按 Ctrl+Shift+数字可清空编队。右箭头切换更多命令。 |
| 乘员与飞机 | 点击「登载」再选己方乘员。舱内保留乘员排序与逐个卸载。空军可选择弹种、挂载、返航。精确打击需可见且能攻击的目标，按真实武器流程发射和消耗弹药。 |
| 战报 | 点击左上战报按类型查看，单击定位，双击定位并关闭。核弹发射井计时受实际视野限制，导弹在途显示预警，未知发射源时定位落点。 |
| 标记与通讯 | Shift+G 选择进攻、防守或集结，然后点地图放置。右击标记移除。Enter 打开本地消息，支持文字和快捷消息。消息仅在本机本局显示。 |
| 态势 | 按住 Alt 临时显示，V 固定。点击屏幕边缘的遇袭提示可定位。按住电力条看电网，双击定位大负载，短按切换停电演练。演练会实际影响本方供电。 |
| 雷达 | Ctrl+Alt+M 展开，单击或拖动定位。Shift 局部放大，Shift+I 切换图像干扰与校准。中键拖动战场平移。 |
| 天气 | 点击天气卡切换晴、雨、雾霾、雷雨或恢复排程。显示游戏实际风力百分比、风向、天气强度及视野影响。默认在雷达上方左侧点「天气」或按 Ctrl+F7 折叠和恢复气象读数。点击资金下方的气象读数可打开观测面板，右侧「标记」或 Shift+G 打开战术标记。设置 [AlliedAvionics] RailShortcuts=no 可恢复浮动入口。 |
| 超武 | Shift+U 打开详情，Shift+Z 指定闪电风暴中心，Shift+C 使用已选地面部队或先点选部队，再选传送落点。右键或 Esc 取消。 |
| 设置 | Shift+F1 调整本局侧栏倍率和动效，Shift+P 暂停或继续，Shift+H 隐藏界面以便截图，Shift+H 或 Esc 恢复。 |

## 局内配置

`rules/rulesmd.beta.ini` 的 `[AlliedAvionics]` 沿用 Beta 规则合并顺序。进入新对局读取。原共用侧栏的批量、Shift 连续建造、队列拖动、军种分栏、雷达放大和动效时序仍由 `[AlliedConsole]` 管理。两节 Enabled 均开启才接入航电版。

| 开关 | 默认 | 用途 |
| --- | --- | --- |
| Enabled | yes | 总开关，关闭时航电档回落至原增强侧栏 |
| ConfirmSale、AllowWithdraw | yes | 回收确认、撤单与工地退款按钮 |
| FactoryPause、Upgrade | yes | 独立生产线开关、工厂二级科技 |
| UnitAbilities、AllowBoarding | yes | 单位技能与登载入口 |
| VisibilityCheck、EnemyWarning | yes | 实际视野限制、核弹预警 |
| CheckLanding、RequireGroundSelection | yes | 检查传送落点、禁止无选择时自动使用传送器周边单位 |
| AllowWeatherControl、AllowJam、AllowDrill | yes | 手动天气、干扰演练、停电演练 |
| TacticalKeys | yes | 启用航电快捷键，与普通指令统一查重。关闭后仍可点选航电按钮 |

| 参数 | 默认 | 范围与单位 |
| --- | --- | --- |
| OnlineMs | 2000 | 0–30000 毫秒，付费新工地施工完成至实际上线的间隔 |
| UpgradeCost、UpgradeMs | 600、7000 | 0–50000 资金，100–300000 毫秒 |
| UpgradeUnit | bfort | 需要二级战车工厂的产品 ID |
| CancelRefund | 100 | 工地实付金额的 0–100% |
| RepairCooldown、ScanCooldown、StrikeCooldown、UnloadCooldown | 22、18、26、14 | 0–600 秒，按单位独立计时 |
| RepairPercent | 8 | 应急抢修恢复最大耐久的 1–100% |
| ScanSeconds、ScanRadius | 4、14 | 1–60 秒，2–40 格 |
| UnloadMs | 120 | 快速卸载间隔 20–350 毫秒 |
| MarkerLimit、MarkerMs | 12、60000 | 1–64 个，1000–600000 毫秒 |
| NoticeMs | 5500 | 500–60000 毫秒 |
| MessageLimit、MessageRows、LogCapacity | 80、24、80 | 8–160 个 UTF-16 单元，3–100 条消息，8–300 条事件 |
| UnlockMs、EdgeMs | 3800、8000 | 300–30000、1000–60000 毫秒 |

这里的基础键使用 Windows 虚拟键码 0–255，0 代表默认未绑定。与已有指令重复时，先按 [快捷键速查](Keyboard.md) 中的 AvFallbackModifiers 选择可用组合，再应用个人改键。实际按键见游戏设置中的「盟军航电」。

```ini
KeyMenu=112
KeyRadar=77
KeyJam=73
KeyHide=72
KeyPause=80
KeyOverlay=86
KeyMark=71
KeyComms=13
KeyQueue=88
KeyWeather=118
KeyWeapon=85
KeyStorm=90
KeyChrono=67
KeyHold=18
```
