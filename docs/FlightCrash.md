# 飞行器坠毁系统 · NEX Beta

在空中被击毁的单位立即退出战斗，原有速度继续影响坠落轨迹。大部件有各自的位置、转速和落点。一次坠毁只向世界提交一次最终撞击事件。停机坪、甲板上已落地的飞机直接进入原有残骸流程。

## 十种表现

| 编号 | 名称 | 主要过程 |
| --- | --- | --- |
| A | 带火滑坠 | 保留较多升力和前进速度，末段失翼 |
| B | 单翼折断 | 一侧机翼脱落，机身沿纵轴翻滚 |
| C | 失尾螺旋 | 失去尾段，偏航、盘旋并掉高 |
| D | 空中解体 | 尾段、两翼、中段先后脱落，机头继续前冲 |
| F | 水平尾旋 | 机身近乎水平，绕竖轴打转 |
| G | 纵向翻滚 | 机头抬起，机体绕横轴翻转 |
| H | 机腹滑撞 | 贴地滑行，产生擦痕、火星和扬尘 |
| I | 双翼齐断 | 双翼同时脱离，中央机身向前下坠 |
| J | 失速尾坠 | 短暂抬升后失速，尾部朝下 |
| K | 触地弹跳 | 碰地后按剩余动能最多反弹两次，最后撞击引爆 |

编号保留演示时的字母。固定翼先按致命伤筛选池，随后按单位编号稳定选取，直升机使用 Rotor 参数。行为定义和单位绑定见 [DeathTypes](DeathTypes.md)。

## 从模型到碎片

1. 加载单位美术时读取 VXL 和 HVA 第零帧。跳过缩放为零的隐藏肢体，把可见肢体变换到同一个坐标系。根据全机包围盒归一化前后、左右位置。
2. 对每个实心体素执行一次分类，分给前段、中央段、尾段或左右两侧中的一块。小幅固定扰动使断边不完全平直。保留颜色与法线，检查分区体素数之和与输入一致。空分区不创建网格。
3. 同一个分区内的多个肢体使用共同质心。每份单位美术按断裂配置预建并缓存 CPU 表面网格。相同配置再次调用直接复用，首次遇到新配置时按需补建。显卡几何上传仍由原渲染器调度。原始 VXL/HVA 不会改写。
4. 击毁时记录姿态和速度。脱落掩码把部件从主体隐藏，分体单独积分重力、阻力、角速度、反弹和摩擦。火星、细小金属屑、烟尘是独立粒子，不占用大部件网格。
5. 以游戏格和秒模拟，默认单步不超过 1/60 秒。断口和失效时机由预设决定，不根据弹着点进行材料破坏计算。部件采样地面、屋顶与水面，主机体负责环境碰撞与杀伤，碎片本身没有二次伤害。非体素模型不会自动生成三维断面。

## 新增机型

在正常的单位注册流程中设置 Aircraft，直升机同时设置 Helicopter。提供可加载的 VXL 和可选 HVA，按原工程的美术规则登记模型。已注册飞行器在加载时自动查找对应模型。没有专属条目的机型采用 $fixed 或 $rotor。舰载型复用基础机体，其他配置可按具体单位类型单独覆盖。仅把模型文件放入目录不会自动创建可生产单位。

配置文件为 rules/FlightCrash.json。键为引擎内部单位类型，忽略大小写。以下为一个可选条目，加入 JSON 顶层后重新启动 Beta 生效。

```json
{
  "example_jet": {
    "Rear": 0.22,
    "Front": 0.68,
    "HalfWidth": 0.18,
    "RootSweep": 0.04,
    "ExhaustX": -0.74,
    "ExhaustSpacing": 0.14,
    "DragScale": 1.0
  }
}
```

- 行为池在 rules/DeathTypes.ini 的 [Bindings] 下设置，如 `example_jet=A,B,C,D,H,I`。
- Rear 和 Front 是尾段结束、前段开始的纵向比例。模型以局部正 X 为前，Rear 在 0 和 0.48 之间，Front 在 0.5 和 1 之间。
- HalfWidth 是从中线到侧部断口的距离占全宽的比例。RootSweep 随纵向位置调整断线。窄机身、后掠翼或特殊朝向需要单独校准。
- ExhaustX 和 ExhaustSpacing 是烟源的纵向偏移及左右半间距，单位为格。间距为零时采用单烟源。DragScale 为阻力倍率。
- 专属条目省略的字段使用 CrashProfile 内置默认值。缺少整个条目才回退到分类默认配置。模型切割不要求逐架手工制作碎片。

## 代码入口

| 文件 | 作用 |
| --- | --- |
| Nex.Core/FlightCrash/FlightCrashSystem.cs | 机型配置、预览、初始化和固定步长推进 |
| Nex.Core/FlightCrash/AirframeFailure.cs | 下坠、部件分离、碰撞、滑行和粒子 |
| Nex.Engine/Formats/VxlFile.cs | VxlLimb.Partition 体素分类 |
| Nex.Game/FlightCrash/AirframeRendering.cs | 预切、缓存、分体与特效绘制 |
| Nex.Tests/AircraftTests.cs | 模式、机型回退、一次撞击、落地静止和粒子回收测试 |

## 复现

在 NEX 工程根目录用 PowerShell 运行。抓帧模式每秒 30 帧，每次约 0.5 GB，重用目录会覆盖同名帧。F22 使用指定文件夹中的同名 VXL/HVA 文件。示例使用随补丁提供的模型目录。

```powershell
dotnet build Nex.Game -c Beta
dotnet run --project Nex.Tests -c Beta
$env:RA2_DIR = (Resolve-Path .\assets\YR).Path
.\Nex.Game\bin\Beta\net10.0\Nex.exe --crashshots .\FramesA A
.\Nex.Game\bin\Beta\net10.0\Nex.exe --crashshots .\FramesC C --aircraft shad
.\Nex.Game\bin\Beta\net10.0\Nex.exe --crashshots .\FramesD D --f22 .\F22
```
