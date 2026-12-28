# Beta 地表 DDS

综合试验场和世界地图共用 GroundV3 与 GroundV4。地图格、生态、高程、坡面、通行和水深继续使用地图数据。DDS 只保存美术纹理。游戏运行时无需 Python。

## 资源

- GroundV3 有 19 张 2048×1024 基础材质，GroundV4 有 210 张 1024×512 细节材质。两组使用 DX10 头的 BC7_UNORM，按原有像素颜色空间生成完整多级纹理。
- FieldArt 的独立投影位于 `GroundV3/FieldArt/Shadows`，只保留无损 PNG，批量烘焙时跳过。其余地形对象贴图和 WaterImpacts 的 15 张水花动画图集使用带透明度的单层 BC7，避免缩小层混入相邻图像。
- Beta 构建同时复制源 PNG 和 DDS。设置环境变量 `NEX_GROUND_DDS=0` 后重新启动可对比 PNG 路径。缺少 DDS、源 PNG 更新、头部或长度不符、存在保留块模式时，按文件使用 PNG。
- 保留原 PNG。编辑后在项目根目录运行 `python tools/GroundDds/bake.py --update`，然后重新构建 Beta。首次烘焙需要 Pillow 9.5 或更新版本及 ispc_texcomp 1.0.1。不带参数会重新生成所有相关 DDS。脚本先写临时文件，再替换目标。

## 运行时

水花、矿石、完整弹坑和烧痕纹理由 D3D12 直接上传 BC7。裁切、阴影和海岸遮罩仍需要 CPU 像素。地面材质在 CPU 合成，上传的最终地形块仍为 RGBA8。V3 按缩放级别延迟解码，V4 用 64 KiB 条带缓存，三个气候共享 96 MiB 解码预算。此预算不包含压缩源数据、V3、正在使用的条带和最终绘制纹理。

普通高清地图、世界地图和综合试验场临时恢复移动预取与分帧重绘。首屏后，视野内缺块时先显示已有地面，后台补齐细节。各档倍率与预算见[画质接入说明](GraphicsQuality.md)。地图格在 Beta 中按 12 字节值类型存储，分块模板登记按 8 字节保存。地表采样层按 32 个连续采样检查相同值，重复的常量段共用数据。游戏仍在进入地图时构建完整模拟网格。

## 验证

`dotnet run --project Nex.Tests -c Beta` 覆盖 DDS 头部、压缩块、颜色与透明度、地图尺寸、坡面和水域。用 `--shot output.bmp 240 12 --mode worldmap --map 1` 或 `--mode provingground --map 1` 核对首屏与进程内存。GPU 直接上传的水花显示为 `WaterImpacts BC7 GPU 15`，三套气候的基础和细节材质各显示 7/7 和 70/70。基础材质中的 grain 由三个气候共享。
