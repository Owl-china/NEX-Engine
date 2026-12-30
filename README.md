# NEX Engine

Beta 主菜单 → 游戏设置 → 画质等级。可选自动、极低、低、中、高、超高，下次进入战场生效。见[各档效果与新素材接入说明](docs/GraphicsQuality.md)。

- 双击 run-alpha.cmd 编译并启动当前 Alpha（.NET 10 SDK）。Alpha、Debug、Release 与 Beta 共用盟军航电按键。AlphaBC7 保留为原定型兼容副本。
- 双击 run-beta.cmd 编译并启动开发版，需 .NET 10 SDK。开发时打开 NexEngine.slnx，选择 Beta。源码在 Nex.Core、Nex.Engine、Nex.Game，测试在 Nex.Tests。
- 数值和美术配置在 rules，β 专用数值在 rulesmd.beta.ini。构建输出在 Nex.Game\bin\Beta\net10.0。
- 两版共用 assets\YR 中的地图、物件等资源和 assets\terrain\NexTiles 中的六套 NEX 原生地形。移动项目时保留整个 assets 目录。RA2_DIR 指向 YR 时，其同级 terrain\NexTiles 下必须有配套的 .nxt 和 .dds。制作工具见 [NativeGround](tools/NativeGround/README.md)。
- 开发版从程序位置优先查找 assets\YR，不再扫描桌面。独立运行且缺少内置资源时，仍可通过 RA2_DIR 指定资源目录，或把资源放在程序旁。
- assets\YR 包含基础与扩展资源（ra2.mix、ra2md.mix、expandmd01.mix）、语言和音效（language.mix、langmd.mix）、遭遇战和战役地图（multimd.mix、mapsmd03.mix）。散装 VXL/HVA 模型和动画放在同一目录，菜单按钮放在 extracted 子目录。
- Alpha 目录保留历史冻结副本，旧引擎无法直接读取新地形。直接在解决方案中编译 Alpha 会输出到 Nex.Game\bin\Alpha，不会覆盖定型副本。

## Beta 飞行器坠毁系统

[DeathTypes](docs/DeathTypes.md) 通过 rules/DeathTypes.ini 定义死亡行为。致死条件、坠毁接触面和事件动作分别见 [DeathConditions](docs/DeathConditions.md)、[CrashSurfaces](docs/CrashSurfaces.md)、[DeathEvents](docs/DeathEvents.md)。固定翼使用十种预设，旋翼机使用独立参数。VXL 分体在加载时生成并缓存。机型参数见 rules/FlightCrash.json，新增机型、分区配置及抓帧命令见 [飞行器坠毁系统](docs/FlightCrash.md)。

## Beta 地图名称与入口

**[五境前哨](docs/Frontier.md)（100×100）是所有新内容的统一测试地图。** 新功能、新素材的实机验证、截图、录制和性能对比均在这里进行。进入「实验室 → 五境前哨」或按 6，先设置资金、科技等级、部署、地形、天气和初始视角。也可跳过设置，使用 `--mode frontier --map 0`。修改源码或配置后可用 `run-frontier.cmd --build` 重新构建并打开设置页。

实验室的四个入口均先打开[分图设置](docs/Frontier.md)。各图的部署、天气与专属参数分别保存。烬冠火山的设置只影响实验室入口，普通遭遇战、调试台和开发直达命令仍使用各自的规则。

**综合试验场**是保留的 500×500 多生态地图，旧称「天气实验室」或「五境海岸」。可在「实验室」中选择，也可在主菜单按 4。不要用它测试新内容或添加测试布景。单独的「性能测试」仍用于坦克对冲压测。

启动参数使用 `--mode provingground`，旧参数 `--mode weatherlab` 继续兼容。观测点编号不变，地图名称由 `WeatherLabMap.DisplayName` 统一提供。

「世界地图」暂时隐藏，客户端不提供菜单、沙盘图钉或快捷键入口。地图数据和开发取景命令仍保留，详见 [世界地图](docs/WorldMap.md)。「世界征服」的客户端入口也暂时关闭，保留模式实现。

## Beta 性能

开发版使用原生 Direct3D 12 和 DXGI 三缓冲，要求显卡驱动支持 D3D12 且功能级别达到 11_0。启动日志显示 D3D12 和当前显卡名称。体素网格和索引常驻显存，着色器编译、常用管线创建与大型网格打包使用多核并行。按场景顺序录制和提交绘制命令，保留透明叠加、水下模板和界面层次。

对局内按 F9 切换性能面板，F10 切换 160 / 60 / 120 帧上限。测量口径、复测命令、此前的 D3D11 数据和 19 组 OpenGL 历史实验见 [性能记录](docs/performance/PERFORMANCE.md)。
