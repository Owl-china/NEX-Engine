# 灰熊坦克 GTNK / 08

[图文记录](../Journal/index.html#t/e3f0aaebb58d551b)　·　[检视台](review.md)　·　[工作流](README.md)　·　[灰熊 V6 构型记录](grizzly.md)

灰熊 V8 的两个版本共用后段开口、轮系和炮塔。车号仍为 06–114。打开 Vehicle_Review.html，在「部件范围」点选左右后悬挂。双击画面恢复全景。关闭精细配件仅用于检查主体轮廓，会同时隐藏支架和小零件。

## 从轮心检查连接

1. 根据履带轨迹确定轮心。后部裙甲在主动轮上方留出检修口，从车尾斜看能辨认出主动轮、负重轮和上方履带。
2. 靠里的负重轮通过轮轴、摆臂和扭杆支座接到车体，斜置减振器从摆臂接到上支架。相邻五个负重轮各有轮臂。主动轮使用带加强筋的固定终传动座。这里表现静态装配，不模拟行程、弹簧力或履带动力学。
3. 使用 [running_mounts.py](../../tools/VxlWorkshop/grizzly/running_mounts.py) 组装两侧。[mountcheck.py](../../tools/VxlWorkshop/grizzly/mountcheck.py) 对倒角后的实际表面做 26 项接触检查和 10 项履带销、履带板避让检查。两个构型各通过 36 项。检查覆盖列明的接触对，不作承载或运动安全证明。
4. 炮塔水平回转与炮管抬高 5° 后的回转分别按 1° 采样整周，均无车体干涉。俯仰局部检查在 −4° 到 16° 间只检出预期耳轴接触。检视页提供 0° 到 5° 范围。

## 后舱与标志

- `mounted` 使用四个横置油桶。相比 V7 初版，桶径约增 46%，桶长约增 13%，槽口沿车长方向约增 35%。桶、鞍座、压带、注油口、接头和凹槽一起调整，桶顶避开水平炮管。
- `air` 保留每侧两组双联风扇。两版有独立 UV 和贴图。请勿混用。
- 银色浮雕依据本机 RA2 盟军结算面板 `neutral/ascramd.shp` 和盟军界面 `sidec01/bkgdlg.shp` 的鹰徽重绘。两侧按外表面建立局部坐标，正对徽章时鹰头方向一致。详见 [insignia.py](../../tools/VxlWorkshop/common/insignia.py)。主体色区来自 unittem 的车体 23、25 和炮塔 23，身管与银色徽章保持固定。

## 复建与打开

以下命令在工程根目录执行。准备 Python 3.12、NumPy、Pillow、PowerShell 7、Blender 5.1 和本机游戏素材。各构型使用新目录。原有无参数的灰熊命令仍对应 V6，有后悬挂的版本须明确传入 `--edition`。

~~~powershell
$stamp = Get-Date -Format yyyy-MM-dd
$job = 'GTNK_' + (Get-Date -Format HHmmss)
foreach ($edition in 'mounted','air') {
  $base = "D:/Codex编译测试/$stamp/$job/$edition"
  python tools/VxlWorkshop/forge.py grizzly --edition $edition --build "$base/work" --output "$base/model" --images "D:/Codex媒体/图片/$stamp/$job/$edition" --temp "D:/Codex媒体/临时文件/$stamp/$job/$edition" --report
}
~~~

打开 Grizzly_V8.blend 或 Grizzly_V8_Fans.blend。以 Hull 为车体根级。Turret 绕局部 Z 轴旋转，Barrel 绕局部负 Y 轴抬升。在材质预览中分别调节 Hull 和 Turret 的 Allied_Blue，0 为炭黑，1 为盟军蓝。GLB 带材质变体，两档输出共用相同几何。4K、1K 表示贴图边长。

| 构型 | 网格 | 三角面 | 侧视 | 正视 | 俯视 | 全方向平均 |
|---|---:|---:|---:|---:|---:|---:|
| 加大油桶 | 119 | 500,644 | 86.70% | 89.97% | 91.14% | 93.48% |
| 双联风扇 | 101 | 478,524 | 86.74% | 89.58% | 91.14% | 93.44% |

表中为含配件整车，以 32,221 个正交方向计算轮廓交并比。两版差异最大的位置都是水平侧视，主要在轮下缘、车首斜甲、车顶设备和尾部支架。保留轮间空隙与真实截面。车体、炮塔、炮管在分层图与检视页中分别对照。当前仍为离线资产，游戏运行资源未改动。
