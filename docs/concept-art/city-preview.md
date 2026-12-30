# 末日城市「折楼河湾」实机预览

[城市](city/city.png) · [废土](city/wasteland.png) · [逻辑占格](city/grid.png) · [V3 原画](map-city-v3.png)

![折楼河湾的城市河道、连片废墟与公园](city/river.png)

## 切换和复测

在[随机预览](../../tests/WastelandPreview.tscn)、建筑测试地图和满资源试摆中按 **T** 依次切换废土、末日城市和[最后的灯火](last-lights-preview.png)。默认废土。末日城市预览按 **G** 叠加占格，**0** 看河湾，**1** 看街区全景，**2～4** 依次看玻璃连廊、商铺和车站。R、P 切换种子。建筑试玩按 F1 更换投影，P 暂停，句点单步。单机随机经济局在开局设置中选择主题，联机仍用固定地图。

首次检出后用 Godot 4.8 .NET 打开项目导入贴图。以下命令在项目根目录执行。截图要求有图形窗口。

```sh
export GODOT_MCP_RUNTIME=0
dotnet build ZD.csproj
godot --path . --windowed --resolution 1600x900 res://tests/WastelandPreview.tscn -- --theme=city --seed=731 --view=0 --zoom=0.88
godot --path . --windowed --resolution 1600x900 res://tests/WastelandPreview.tscn -- --seed=731 --extra-ruins=6 --zoom=0.70 --compare=/tmp/zd-compare
godot --path . --windowed --resolution 1600x900 res://tests/CityThemeTests.tscn -- --seed=17 --extra-ruins=6 --trial-shots=/tmp/zd-trial
godot --headless --path . res://tests/CityThemeTests.tscn
godot --headless --path . res://tests/WastelandTests.tscn
```

`--compare` 在一次运行内锁定镜头、输入和时钟，只生成一次布局。依次导出三套主题，比对同一布局引用和三份 128 × 128 RGBA 遮罩。最后隐藏所有上层图形，直接用格子数据和道路端点绘制占格图。蓝色为水，绿色为林，紫色为矿或油，砖色为连续岩体，红色为独立实体，深灰褐为可走的道路，浅色为空地。G 的半透明叠图可对照楼顶投影和地基。

Apple M4 Pro，Godot 4.8 .NET，Metal Forward+，1600 × 900。种子 731 加 6 处额外废墟，输出 `ZD_THEME_MATCH seed=731 cells=16384 blocked=3281 ruins=201`。3080 格连续岩体和 201 格独立废墟合计占 20.03%，低于 4915 格上限。另启进程以相同参数和 `--theme=city --capture=/tmp/zd-repeat.png` 单独导出，文件与对照组城市 PNG 逐字节相同。

遮罩共用一个矿油标记。[主题回归](../../tests/CityThemeTests.cs)还逐格检查具体地形枚举、布局引用、非默认镜头、缩放、叠图和动画时钟，切换前后比较两种试玩的内存存档字节。图形模式加 `--trial-shots` 会分别推进水面和树冠材质，检查暂停连续帧不变、两种动画各自有变化、恢复时间后像素还原。

## 四阶段实机检查

| 阶段 | 实机图 | 检查结果 |
| --- | --- | --- |
| 1 | [地面、楼板、墙面与水岸](city/phase1.png) | 先检查接缝，深色矩形为独立废墟的预留画面。转角切窗改成按完整窗格收边。 |
| 2 | [街区与三种地标](city/phase2.png) | 依照实占而非外圈预留绘制。发现树冠偏窄，后续换成方形图集。 |
| 3 | [地表变化与绿化](city/phase3.png) | 加入磨损铺地、入口、井盖、碎砖、水波和风动。最终版补河岸芦苇和墙脚杂草。 |
| 4 | [临水拐角](city/close.png) · [另一朝向](city/east.png) · [连廊后行军](city/patrol.png) · [正俯视](city/topdown.png) · [北口](city/north.png) · [149 座建筑](city/camp.png) | 种子 732 在 `--center=61,61 --zoom=1.65` 看临水断墙，种子 18 看另一条等距轴。建筑试玩中四名士兵沿连廊后一格行进，16 步后四人均可见。正俯视沿用等距大件，四角能看见部分方形基底。 |

## 模块和边界

[CityTheme](../../src/Presentation/CityTheme.cs) 只读同一份布局，用 [TerrainLayer](../../src/Presentation/TerrainLayer.cs) 和 [map_grid](../../assets/terrain/map_grid.gdshaderinc) 取得投影和遮罩。[城市资源目录](../../assets/terrain/city/)含 12 张独立 PNG 与 3 个着色器，贴图启用 mipmap。

- **连续废墟**　相邻单元以相同顶点高度和连续坐标铺设 slabs。仅在朝向镜头的外缘取 facades 的红砖、停车库或卷帘商铺。短边用砖墙收口，后沿、第二排和内部高度基准为 15、31、43 个世界像素，叠加小幅起伏。独立随机流仅在建网格时使用。正俯视不抬高。
- **地标**　逐项读取实际 Footprints。gallery 贴合 11×3 或 3×11 临水基底，terminal、shop 分别落在 5×5 和 3×3 地块。外围一圈留给绕行。地形发生变化后，主题跟随现有布局重绘，不补写缺少的基底。
- **地面和水岸**　paving、asphalt 与 canal 按连续坐标采样。道路使用已有起止点，商铺和车站入口跟随路侧位置。水边根据相邻格收出护岸，临墙处缩短外沿。斑马线与井盖没有碰撞。
- **绿化和采集**　[CityDetails](../../src/Presentation/CityDetails.cs) 从 park 和 materials 两张图集取树木、石料、铁件、金矿和油井。litter 和 edges 仅在 IsOpenLot 允许的位置出现。变体由种子、格坐标和独立常量决定。动画使用 motion_time，不新建逐树处理节点。

随机预览没有战斗单位。行军截图使用固定建筑测试地图，尚未穷举所有随机窄口和高密度队形。
