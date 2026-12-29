# Beta 坠毁环境响应

编辑 [CrashSurfaces.ini](../rules/CrashSurfaces.ini) 并重启 Beta。该表独立于机体的死亡模式。机体先决定是否尝试弹跳和滑行，碰撞面再限制这次接触。引擎先读取编译时内嵌的同名表，再加载外部 INI 按节和键覆盖。未指定的公共参数继承 Ground。

## 接触面

- 地形格高每级对应 0.5 格飞行高度。游戏客户端复用地图原本的连续坡面。已放置的[山脉和火山](Frontier.md#山脉与火山高度)按素材高度图、山脚和实际比例提供额外高度。碰撞表面使用地面加山体高度，法线取邻域高差。飞机的避障净空不参与接触判定。无头世界可用 SetCrashTerrain 提供相同的坡面与生态区，缺省使用 TileLevels 和普通陆地。
- 可清理的独立树木有简化树冠。撞上树梢会清理该格的装饰障碍、按配置生成短暂火球，然后继续下坠。图像中烘焙的树木无法单独碰撞。没有持续林火模拟。
- 建筑采用占地与可配置的近似屋顶高度。甲板覆盖范围随舰体方向、机位坐标和美术比例变化。接触这两类表面可对被撞目标造成一次按能量计算的结构损伤。滑行跨入不同表面或不同目标会重新采样。
- 水面默认禁止滑行和回弹。机体撞水时由现有水花系统产生一次水柱，碎片先随水面起伏，再下沉淡出。此处为表现模拟，多块残骸共用主体入水时序。
- 普通地面、沙地、雪地、山体及甲板分别控制摩擦与弹性。附加扬尘、雪雾、砂砾与火花按画质粒子比例绘制，主体与碰撞结果各档相同。

## 可调字段

[CrashSurfaces] 的 Enabled 默认 yes。SlopeProbe 为坡度采样半径，默认 0.25 格，至少 0.001。SlopeThreshold 为识别倾斜岩面的坡度，默认 0.16。DeckScanRadius 是舰船空间索引查询半径，默认 5 格。DeckMargin 与 DeckHalfWidth 分别沿机位前后和左右增加覆盖范围，默认 0.70 和 0.58 格，随模型等比缩放。

FloatSeconds 默认 1.25 秒，SinkSeconds 默认 1.80 秒且至少 0.001，沉没总时长受现有残骸寿命限制。SinkDepth 默认 0.45 格。BobAmplitude 默认 0.04 格，BobFrequency 默认 5.5 弧度每秒。WaterSplash 默认 Bomb，可选 Bullet、Autocannon、Shell、Heavy、Bomb。以上数值均非负。

| 表面参数 | 作用 |
| --- | --- |
| Height | 树冠或建筑的相对高度，非负，单位为格。BuildingHeights 节可按建筑内部 ID 逐个覆盖 |
| Restitution、Friction | 法向恢复倍率 0 到 1、非负摩擦倍率，地面默认均为 1 |
| AllowSlide、Stop | yes 或 no。Stop=yes 时不再弹跳或滑行 |
| DamagePerEnergy、DamageCap | 撞击目标的每单位能量伤害和单次伤害上限。非负，任意一项为 0 就不造成碰撞伤害 |
| ClearDecoration、Ignite | 树梢碰撞是否清障及生成火球。前者关闭时跳过树梢碰撞 |
| Tint、Particles、Duration | RGB 各通道 0 到 1，附加粒子 0 到 512 个，表现时长至少 0.001 秒 |

例如只改雪地和发电厂可写以下覆盖。其余表面继续使用同名内嵌默认配置。

```ini
[Snow]
Friction=0.30
Restitution=0.45

[BuildingHeights]
power=2.20
```
