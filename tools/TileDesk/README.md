# NEX 地形编辑器

在 NEX Engine 根目录双击 `run-terrain-editor.cmd` 或运行编译好的 `tools/TileDesk/bin/Release/net10.0-windows/Nex.TileDesk.exe`。默认打开 SK003 零点阵地。旧的 `run-map-editor.cmd` 继续用于战役触发查看。

## 绘制

- 右侧选择地形块。搜索支持中文分类、模板文件名前缀或精确编号，如 `#89`。点导航图移动，滚轮缩放，中键或空格拖动。F 适应全图，G 在 35% 及以上缩放时显示格线。
- 左键绘制，右键或 I 取样，B 回到画笔。数字 1、3、5 切换单格、3×3、5×5 笔刷。E 将经过的格子恢复为本次打开时的状态。Ctrl+Z、Ctrl+Y 按笔撤销、重做。
- 海岸、悬崖等多格模板默认整块单击放置。预览外框显示占地。整块保留相对高差，越界或超高时拒绝放置。只想用其中一格，可左右键单击右侧选中模板的缩略图循环子块，或直接右键从地图取样。单格笔刷沿用落点高度。地形过渡由用户选块，未自动修坡或生成海岸。
- 原版贴图使用本机原版 YR 备份中的 TMP，可用环境变量 NEX_EDITOR_YR 指向含 ra2.mix 的原版目录。缺图退回 NEX 的基础贴图，紫色表示缺失的地形编号。开关只影响预览。这里显示地形层，未模拟 Beta 实时海面、天气、植被、单位和建筑。

## 保存与 HDM 交换

- Ctrl+O 或拖入打开完整 .map、.yrm、.mpr。Ctrl+S 对 SK003 原图弹出另存为，默认与原图同目录。其他地图保存时保留上次的 .bak，磁盘数据被外部修改时需另存。Ctrl+Shift+S 随时另存。
- 「导出到 HDM」将当前状态另存成带时间的 .map 文件到本机 Handama 源码目录下的 Supplementary/Maps。可用 NEX_HDM_MAPS 指向另一个已存在的目录。HDM 中用“打开地图”选择该文件。导出不改变 NEX 正在编辑的文件和未保存标记。
- 仅替换 IsoMapPack5 地形内容。保留其他节、出生点、触发器、建筑和叠加物。旧 PreviewPack 和 Digest 也保留，外部工具的缩略图可能仍是原图。保存后重开时按实际格子重绘。发布前需在目标编辑器重新生成预览，检查通行、对象位置和高差。此工具不写回 MIX，不注册客户端地图。
- 目前主要验收 SK003。上限为 65535 条完整坐标记录，画布单边不超过 16384 像素，面积不超过 6800 万像素，文件最多 24 MiB。不支持稀疏或残缺地形段。

## 开发

基于 .NET 10 WPF，使用本地现有 Beta 输出中的 Nex.Engine.dll 和 assets 目录。先确保 Nex.Game/bin/Beta/net10.0 中已有当前 Beta 构建。根目录运行 `run-terrain-editor.cmd --build` 重新编译启动，运行 `run-terrain-editor.cmd --check` 进行非交互回读测试。未包含 Handama 的 C++ 实现，双方用标准地图文件交换。

缺少原图时，Extract 小工具按客户端 MapCatalog 的 SkirmishMaps[2] 找到原图，从 MIX 取出逐格匹配的原始条目。当前数据为 multimd.mix 0x82E07653，90×100，TEMPERATE，17900 格，原图 SHA-256 为 E3323EDF56C644002DC1A2199CCC8C58513A2229CD072B1916EE6F057BF2B383。
