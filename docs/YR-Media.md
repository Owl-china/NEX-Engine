# NEX Beta 美术与音频

用 run-beta.cmd 启动。在菜单或对局按 F8 打开素材预览，再按 F8 或 Esc 返回。预览时暂停世界更新。

| 操作 | 按键 |
|---|---|
| 按文件名、包路径片段或 ID 筛选 | 直接输入英文字母、数字、下划线或点，Backspace 退格，Delete 清除 |
| 分类 | Tab，Shift+Tab |
| 换文件 | 上下键、滚轮、Page Up、Page Down |
| 播放、暂停或试听 | 空格 |
| 单步、字体翻页、切换地块 | 左右键 |
| 缩放和换色盘 | [ 和 ]，F9 |

## 资源来源

项目使用 assets\YR\MixFiles\index.csv 及其指向的本地文件。指定包路径能区分同名文件。通用素材读取优先使用资源根目录的同名覆盖，再查现有包，缺项查完整索引。未经修改的 MIX、规则、本地模型和动作图集仍然保留。@local 表示 assets\YR 根目录或 extracted 的散装素材。修改索引或替换文件后重启。

## 对局行为

- 读取原包规则中的 Image、Sequence、Cameo 与语音引用。地图额外载具按需烘焙模型，部分使用 SHP 的载具按行走和开火序列绘制。手工校准的单位仍沿用原映射。
- 通过实际阵营选择侧栏与播报。出厂、完工和缺电触发语音。支持 soundmd.ini 事件、音频包采样、独立 WAV 和 AUD。 
- 已登记弹头支持 AnimList 和显式 Anim。现有建筑没有手工动画时尝试按美术规则补充待机和工作动画。
- 预览可单独检查眼下没有对应关卡或对局事件的资源。色盘按用途推断，预览的整段帧序列可包含阴影、受损和占位帧。部件分开的炮塔、炮管与车身可分别检查。

## 检查边界

在项目根目录执行以下命令。第一条生成 Beta，第二条检查索引、读取媒体并列出规则项的候选文件，最后一条执行引擎测试。

~~~powershell
dotnet build Nex.Game -c Beta
dotnet Nex.Game\bin\Beta\net10.0\Nex.dll --media-check media-check.log
dotnet run --project Nex.Tests -c Beta
~~~

报告中的 candidates 是文件匹配数。UNRESOLVED 表示未能按规则名、Image 或剧场变体定位文件，可能包括旧占位条目。通过解码检查不能证明所有场景都会触发相应效果。probe.hva 原始文件记录了 0 个部件，使用静态模型。原始素材未改写。新增美术引用没有补写单位专属行为、完整战役脚本或新阵营。

## 视频依赖

4 段 BIK 在预览中通过 ThirdParty\Media\ffmpeg.exe 按需解码。程序以独立子进程运行，通过管道返回图像和声音。该文件来自 PyPI 的 imageio-ffmpeg 0.6.0 Windows x64 包，为 Gyan 的 FFmpeg 7.1 essentials 版。FFmpeg 许可声明见 FFmpeg-notice.txt，包装器的 LICENSE 与 METADATA 单独保留。未修改系统 PATH。

