# NEX 原生地形工具

运行时按当前资源根目录的同级目录 terrain/NexTiles 定位剧场。每种剧场有一对同名文件，必须同步发布。DX10 DDS 的格式是 BC7_UNORM，布局为连续 4×4 压缩块，不能当成一张地图浏览。NXT3 保存目录、剧场定义、深度、形状、材质分类与校验值。颜色按需解码，透明轮廓与深度独立保留。旧地图编号和剧场扩展名继续作为查询键，运行时没有 YR 地形图回退。

## 离线构建

使用 .NET 10、Python 3.11 或更新版本，及 ispc_texcomp 1.0.1。下列示意变量采用 PowerShell 语法。在独立工作副本操作，不要对正在使用的资源运行导入。所有输出目录必须与存档分开。工具不负责移除或替换正式文件。

- $snapshot 为原始工作副本的 YR 目录，包含 MixFiles 及原索引。$archive 为离线备份根，包含另一份相同的 YR 和美术源 terrain/GroundV4。$staging 为新的试装根，其中 assets/YR 和 assets/terrain/NexTiles 平行。
- $game 为独立工程副本的 Nex.Game 目录，保留 PNG 母版。制作补充色彩材质时，目标 DDS 必须尚不存在。透明对象、深度、法线、遮罩、控制图和剖面数据不参与补充色彩压缩。
- 从 tools/NativeGround 执行，使用已能正常构建 Beta 的工程副本。每步检查退出码，任一步失败都停止。已有带 tiles.json 和 verified.json 的存档时不需要重复生成清单。只需重建地形时，可直接使用已清理好的试装 YR 和现有存档跳过最前两条导入命令。

    dotnet build NativeGround.csproj -c Beta
    $cli = ".\bin\Beta\net10.0\Nex.NativeGround.dll"
    $yr = "$staging\assets\YR"
    $out = "$staging\assets\terrain\NexTiles"
    $raw = "$staging\work"
    $panels = "$staging\panels"
    $env:NEX_QUALITY = "Ultra"
    python inventory.py $snapshot "$archive\YR" $yr
    dotnet $cli repack $snapshot $yr "$archive\tiles.json"
    dotnet $cli panels $game $panels
    python panels.py $game $panels
    dotnet $cli verify-panels $game $panels
    dotnet build NativeGround.csproj -c Beta
    foreach ($zone in "tem","sno","des","urb","ubn","lun") {
        dotnet $cli bake $archive $raw $zone
        if ($LASTEXITCODE) { throw "bake $zone" }
        python compress.py $raw $out $zone
        if ($LASTEXITCODE) { throw "compress $zone" }
        dotnet $cli seal $raw $out $zone
        if ($LASTEXITCODE) { throw "seal $zone" }
    }
    $env:RA2_DIR = $yr
    dotnet $cli verify $archive $raw $yr

场景材质从构建输出中取得，重烘焙前先确认工程输出含有增强材质。成对发布之前核对 quality.json、maps.json 与 panels-verified.json，再用引擎的 --media-check 和 Nex.Tests 验证。索引按文件结构与清单哈希区分地形和使用同后缀的剧场物件。不要按后缀批量清理。

## Alpha 兼容入口

run-alpha.cmd 启动 AlphaBC7/bin/Alpha/net10.0。保留 Alpha 冻结目录。兼容副本以该冻结目录为基础，沿用原 Nex.exe、Nex.dll、Nex.Core.dll、规则和模式。仅替换为对应 Alpha 配置生成的 Nex.Engine.dll、解码依赖及 Nex.deps.json。直接启动冻结目录中的旧程序不支持新地形包。

