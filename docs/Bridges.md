# Beta 桥梁

## 在五境前哨操作

运行 `run-frontier.cmd 9`，或在普通五境前哨的顶部定位栏点「桥梁」。桥在北部海湾，中心格为 (72,92)。火山专用布局维持原样。

- 选中坦克或步兵，点对岸或桥面。陆军从桥头进入。海军可从左上水道驶向右下水道，中心航线的两个可通航点是 (67,90) 和 (78,94)。不同层的单位可以同时经过同一格。
- 选中能对地开火的单位，按住 Ctrl 左击桥面空处。持续命中会打断这一跨，断开的整跨停止通行。桥下仍按真实水面、水深、船体净空、冰层和海床判定。
- 选中工程师，点损坏的桥面、断口或桥头的修桥屋。也可从工程师的占领指令点选。直接点断口时，工程师会在可到达的修桥点中找最近的一个。点指定小屋只会前往该处。到位后修复同一修桥屋服务的各跨，默认消耗一名工程师。中途停止或改令可取消维修。
- 已经停下的陆军在修好后可重新下达过桥命令。原地图中没有修桥屋的桥，可从任一端维修。没有可达工作位时保留工程师。

## 地面载具穿过桥底

在「桥梁」视角，选中北端修桥屋旁的坦克（UnderpassTank=77,87），点击桥对侧靠水的干地 (68,87)。横穿时车辆走桥底，沿桥头进桥时走桥面。直接点桥面仍以上层为目的地。在桥下停止、改令、折返或等待修桥时，车辆留在地面。水格仍需相应的水上通行能力，桥底也会检查地形、建筑、净空与坡度。

## 地图与素材

普通遭遇战和战役从 `OverlayPack`、`OverlayDataPack` 读取方向、桥面与断口，结合地图地块和 `CABHUT` 恢复跨段。只有能核实两端桥头、朝向、高度和两岸独立修桥屋时，才恢复已完全消失的高桥。缺少另一端的地图边缘残片不会被连接。桥墩可分开多个桥跨，邻近但独立的桥不共用维修点。

沿用项目的 `assets/YR` 资源库、剧场调色板和 `assets/terrain/NexTiles` 地形包，无需导出图片。六剧场的桥面和修桥屋共 408 个独立资源名。高桥使用 bridge、bridgb、railbrdg，低桥使用 lobrdg、lobrdb 及其端部图，修桥屋按剧场选择。Ovrps、Ovrpsb 桥头和桥墩继续由地形渲染。wbrdge 是静态涉水点，不参与炸断或维修。地标建筑保持装饰用途。

所有画质档位保留桥面、断口、修桥屋和状态提示。缺少剧场桥面时回退到温带，仍缺失时使用已有桥模。桥下投影沿用 SceneryShadows。通行、碰撞和维修只依赖本局桥段，不依赖画质。

## 配置

改动 `rules/rulesmd.beta.ini` 后重新构建 Beta 并开新局。开关使用 yes 或 no。以下为项目默认值。

| [NexBridges] | 默认值与范围 |
| --- | --- |
| Enabled、ReadOverlayPack | 都为 yes，控制系统和原图导入 |
| RestoreEmptySpans、OpenHeadLanes | 都为 yes，识别彻底损毁的桥，恢复误标为岩地的实际桥头车道 |
| MapWidth、HighRise | 高桥宽 3 格，范围 1～9，偶数进到下一奇数。无桥台且有连续标记时推定高差 4 级，范围 0～32。低桥固定按三车道格式读取 |
| HighUnderpass、LowUnderpass | 高桥 yes，低桥 no。允许舰船沿可通行水格通过，允许地面载具沿合格干地通过 |
| GroundUnderpass、GroundClearance | 默认 yes，车辆下穿至少需要 2 级净高（1～32 级），坡面计入坡高。只对允许下穿的桥生效，断桥保留原有地面通道 |
| HutType、HutSearchRadius | CABHUT，距最近桥头最多 5 格，范围 0～32 |
| Strength、Destroyable | 每跨 1500 点，范围 1～1000000。可摧毁 yes |
| DamageFromGroundFire、DamageFromCampaign | 都为 yes，接受强制射击和战役打击。直接射击船只不会扣除桥的耐久 |
| CollapseDamage、LandingSearch | 坍塌对桥上单位造成 1000000 点伤害，范围 0～1000000。幸存单位沿用落地搜索，优先搜索半径 5 格，范围 0～32 |
| EngineerRepair、ClickDeck、RepairAtEnds | 都为 yes，分别允许工程师修桥、点桥下令、无修桥屋时在两端维修 |
| RepairRange、ConsumeEngineer、RepairSound | 到位距离按格心算 1.25 格，范围 0.5～4。默认消耗工程师，完成音效 BridgeRepaired |

`[FrontierBridge]` 仅供常规五境前哨。Enabled=yes，Broken=no。X=71、Y=83 指向矩形左上角，沿 Y 轴跨 Cells=18 格（3～64），Level=4（1～4 级）。NorthHut、SouthHut、Engineer、Tank、Ship 都使用地图格 x,y。Units=yes 时在无电脑对手的前哨提供试用单位，坦克和舰船分别跟随前哨的坦克和舰队选项。AlliedShip=dest 和 SovietShip=hyd 使用引擎单位名。

两端各铺两格与桥面等高的桥台，接每格一级的引坡。ApproachTiles=yes 使用剧场原有的 Ovrps、Prslpe、Proad 和 p_end。RoadRunout=2 控制坡脚平路长度（1～5 格，含路端）。非三格宽或缺少匹配模板时保留原地形坡面。桥台模板适配四级高差。手动改位时，须给两岸留够坡长，并让船位处在连通水域。生成器不会为了放桥改变海岸线。

## 回归

在项目根目录运行 `dotnet run --project Nex.Tests/Nex.Tests.csproj -c Beta -- --bridges`。测试使用五境前哨默认桥位，覆盖原图格式解析、入桥、断路、维修、碰撞、绘制顺序、素材读取及 INI 覆盖。
