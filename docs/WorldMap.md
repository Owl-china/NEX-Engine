# 世界地图

Beta 客户端暂时隐藏世界地图，原快捷键 5 已停用。开发取景保留 `--mode worldmap`，追加 `--map 1` 至 `--map 6` 可直达基地、撒哈拉、青藏、雨林、湿地和冰原。

世界地图采用等经纬投影，北方朝上。引擎尺寸为 1536×1536，等距格按照 3071 列交错排成 1536 行，共 4,717,056 格。经度两端是地图边缘。海拔映射到 0 至 4 级，水边留出潮间带。总览按连续高程着色。水域统计是投影后的格数占比，高纬度面积会放大。细小岛屿和河道受采样分辨率限制。

## 数据与生成

- [Natural Earth 1:10m Physical Vectors](https://www.naturalearthdata.com/downloads/10m-physical-vectors/) 提供陆地、湖泊、河流、冰川、南极冰架与自然地理分区。植被和干湿分区参考 [Natural Earth II](https://www.naturalearthdata.com/downloads/50m-raster-data/50m-natural-earth-2/)。这些数据由 Natural Earth [按公有领域发布](https://www.naturalearthdata.com/about/terms-of-use/)。
- 海拔和海底地形来自 [GMT Earth Relief](https://www.generic-mapping-tools.org/remote-datasets/earth-relief.html) 的 6 角分像元中心网格，源自 SRTM15+ v2.7，[Tozer 等，2019](https://doi.org/10.1029/2019EA000658)。
- 自然区、纬度、海拔和植被色共同决定游戏生态。小河、泛滥平原、沙丘和冰纹经过游戏化简化。湿地内的浅水纹理属于地表材质，河道和湖泊使用水格。

游戏离线读取内嵌的 `Nex.Game/Assets/WorldGrid.gz`。解压后依次是 ASCII 标记 NEX1、32 位小端边长 3072、逐行排列的单字节生态类型和单字节高程绝对值（每单位 25 米）。生态类型见 `EarthMap.Biome`。

重建数据时，在独立工作目录使用 Python 3、NumPy、SciPy、pyshp、Pillow 和 h5py。将 Natural Earth 的 ne_10m_land、lakes、rivers_lake_centerlines、glaciated_areas、antarctic_ice_shelves_polys、geography_regions_polys 各压缩包解压到去掉 ne_10m_ 前缀的对应文件夹。把 NE2_50M_SR 解压到 NE 子目录，将 GMT 的 earth_relief_06m_p.grd 保存为 elev.grd。在该目录运行 `build_world_grid.py`，将生成的 WorldGrid.gz 放入上述资源目录。正常编译和启动无需 Python 或联网。
