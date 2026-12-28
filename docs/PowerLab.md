# NEX Beta 超武双版

## 直接看效果

双击工程根目录的 `run-superpowers.cmd` 即可开始。正常 Beta 入口是主菜单按 **5**，或选择 **实验室 → 超武试放**。默认左 A 右 B，镜头会从设施移向目标。进入主菜单前请确认本机工程内已有 `assets\YR\ra2.mix` 与配套资源。

| 按键 | 用途 |
| --- | --- |
| 1 / 2 / 3 / 4 | 按列表顺序选一项，从设施就绪开始循环 |
| A / B | 同一时刻切为单版视图 |
| D | 在并排和单版间切换 |
| Tab | 切换单版外观 |
| 空格 / R | 暂停或继续 / 从头重放 |
| T | 切换四项轮播和单段循环。单版轮播依次看 A、B |
| V | 在正常速度与四分之一速度间切换 |
| 方向键 / 滚轮 | 平移 / 以鼠标位置为中心缩放，两边共用镜头 |
| C / 右键 | 恢复自动取景 |
| H | 隐藏或显示控制条 |
| Esc | 从菜单进入时返回菜单，独立试玩直接关窗 |

上、下操作条也可以鼠标点选。正式对局中用 **Ctrl + Shift + F8** 切 A、B。这个切换只改变当前战局的呈现，默认样式从 INI 或命令行读取。常规对局保留原有目标选择、视野、充能、飞行、伤害、传送和防护规则。

## 对照内容

| 设施 | A 独立设计 | B 原版时序增强 |
| --- | --- | --- |
| 盟军天气控制器 | 旋卷雷云、雨丝、蓝色多分支放电 | 按云层包络和三组短闪脉冲变化的低云、多点雷击 |
| 盟军超时空传送仪 | 紫色轨道、跨岸光束和两个折射场 | 蓝白放电，两端按移出和移入节奏先后扩张收束 |
| 苏军核弹发射井 | 冲击波、白色凝结环、灰烬与翻滚烟柱 | 随爆闪、火球和上升曲线变化的炽热蘑菇云 |
| 苏军铁幕装置 | 整体金色场展开后分离为跟车蜂窝护盾 | 暗红激活脉冲、车身材质染色和命中光斑 |

两版使用当前 NEX 的设施和单位模型。B 使用前期观察得到的归一化时序、亮度和范围曲线。新光效为程序化绘制，未替换原始模型、贴图或资源包。稀疏采样经线性插值后供渲染使用。原始参考时长可在对照工程的 `motion.json` 中查阅。

试玩在独立的 `GameWorld` 中布置设施、卫星和目标，预置充能。按实际订单发射，铁幕受击来自敌车开火，核弹在命中事件后才绘制蘑菇云。传送采用真实双击指令对应的起点与落点。雷暴预警和铁幕结束前的长等待以真实模拟步快进，铁幕结束前有转场提示。快进不改原有规则表。并排模式每个游戏步只结算一次，左右两次绘制使用这一帧的同一世界。

## 可编辑项

主文件是 `rules/rulesmd.beta.ini`，沿用本地作战规则的合并顺序。用项目根目录脚本启动时，以项目根目录为工作目录，修改后重新启动。下列浮点量也支持百分比写法。布尔开关支持 yes / no。

### [SuperPowerFX]

| 键 | 默认值 | 含义与范围 |
| --- | --- | --- |
| Enabled / ReadyLight | yes / yes | 总开关 / 瞄准期间设施聚能光 |
| Style / SwitchChord | A / 887 | A 或 B。快捷键为虚拟键加 Shift 256、Ctrl 512、Alt 1024，0 关闭，0–4095 |
| IntensityA / IntensityB | 1 / 1 | 两版光效强度倍率，0.25–2 |
| ScreenFlash | 0.32 | 核爆额外屏幕增亮，0–0.65 |
| CloudScale / CloudLift | 1 / 194 | 云层大小倍率 0.4–2，基准高度 48–400 像素 |
| Branches / RainStreaks | 9 / 145 | 分叉数 1–18，雨丝上限 0–450，按画质减少 |
| TransferSeconds / CurtainSeconds | 1.85 / 1.58 | 传送光场 / 铁幕展开特效秒数，均为 0.25–5 |
| ArmorTint / HitAfterglow | 0.96 / 0.48 | 装甲染色 0–1，受击光持续 0.08–2 秒 |
| PlumeSeconds / PlumeScale | 7.6 / 0.90 | 爆烟持续 1–18 秒，大小倍率 0.45–2 |
| DischargeSeconds / Sparks | 1.6 / 92 | 设施放电 0.1–5 秒，火花上限 0–260 |
| Refraction / HistoryLimit | yes / 96 | 高档以上折射，暂存的瞬时呈现事件 16–512 条 |

### [SuperPowerLab]

| 键 | 默认值与含义 |
| --- | --- |
| Enabled / Tour / Pair / ShowPanel | 默认均为 yes。分别控制独立试玩、自动轮播、并排和控制条 |
| Start / Sequence | 1–4，默认 1。列表默认 Storm,Chrono,Nuke,Iron，必须恰好包含这四项各一次 |
| ReadyCharge / TargetSpeed | 充能比例 0–1，默认 1。单位速度参数 0.1–10，默认 2.1 |
| LaunchX / LaunchY | 设施左上格，默认 22、38，限制在 1 至地图尺寸减 5 |
| CampusPower / CampusAllied / CampusSoviet | 电力及卫星、盟军和苏军配套设施。各条为 类型,相对X,相对Y，用竖线分隔 |
| CanalDiagonal / CanalHalfWidth | 河道横纵坐标差，默认 10，范围为正负地图宽度。半宽 0–5 格，默认 2，0 关闭 |
| CanalStart / CanalEnd | 河道起止行，默认 6–24，均限制在图内 |
| SiteZoom / SiteLift / PanSpeed | 设施缩放 0.5–5，默认 3.35。偏高 0–200 像素，默认 47。手动平移 50–2400 像素/秒，默认 640 |
| SkipIdle | 默认 yes。关掉快进后应相应加长 Length 才能看到结束 |

### [SuperPowerLab.Storm] 等四个分段

| 默认分段 | Fire | PanStart / PanEnd | Length | Zoom / FocusLift / PairScale |
| --- | ---: | --- | ---: | --- |
| Storm | 1.66 | 2.32 / 3.54 | 19 | 1.76 / 123 / 0.85 |
| Chrono | 4.44 | 1.38 / 2.78 | 8.5 | 2.05 / 28 / 0.55 |
| Nuke | 1.98 | 2.64 / 3.37 | 12 | 1.68 / 69 / 0.95 |
| Iron | 3.65 | 1.39 / 2.79 | 12 | 2.78 / 28 / 0.88 |

- 时间为本段开始后的秒数。Length 取 2–120，Fire 取 0.1–119 且至少留出 0.25 秒尾段。PanStart、PanEnd、PullAt、PullEnd、Move、Attack、ShowRelease 取 0–120。Lock 在 0 到发射时刻之间，默认传送锁定为 2.93。Lead 是快进后保留的预警量，0.1–60，默认 2.4。铁幕 SkipFade 为转场半宽，默认 0.35 秒，可设 0–1。
- Zoom 和 EndZoom 取 0.5–5。FocusLift 和 EndLift 取 −160 到 320 像素。PairScale 是并排模式倍率，0.25–1.5。核爆从第 3.90 秒到 6.10 秒拉远至 EndZoom 1.20、EndLift 253。
- Building 指向设施代码。X / Y 标记目标中心格或传送起点，ToX / ToY 为传送目的格，坐标限制在图内。Sites、Vehicles、Attackers 与 Campus 使用同一条目格式，相对坐标改为参照目标中心格。MoveX / MoveY 取 −40 到 40 格。默认布景和精确落位可直接编辑各节。
- 正常对局不读取试玩时间轴。若调整 Sequence、Length 或发射时刻，请同步修改独立合片脚本中的顺序、帧数和声音剪辑点。

## 构建和录制

```bat
run-superpowers.cmd --build
run-superpowers.cmd 2 B
run-superpowers.cmd --menu
dotnet build Nex.Tests\Nex.Tests.csproj -c Beta
dotnet Nex.Tests\bin\Beta\net10.0\Nex.Tests.dll --power-fx
```

直接启动参数为 `--mode superpowers --weapon 1 --variant AB`。可传 A、B 或 AB。使用 `--power-movie` 时从项目根目录运行，后接新的 MP4 完整路径。录制必须能启动项目的 `ThirdParty\Media\ffmpeg.exe`。录制输出为 60 帧、1920×1080 的无声 H.264，失败或中止保留 .part.mp4，不覆盖成片。合片脚本在游戏外另混原创音效。原生游戏音效沿用 NEX 的音频系统。

代码入口在 `Nex.Game/PowerFX`，游戏事件在 `Nex.Core/PowerSignals.cs`，体积着色器在 `Nex.Engine/Native/DxPowerFields.cs`。画质见 [GraphicsQuality.md](GraphicsQuality.md)。可选的 `tools/PowerLab.props` 用于开发者将中间文件与输出目录转到独立磁盘，正常入口无需额外设置。
