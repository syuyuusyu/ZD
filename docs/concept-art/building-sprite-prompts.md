# 非防御建筑透明贴图

本批 19 张贴图使用内置 imagegen，逐张以对应概念图为输入，启用透明背景。每张使用下方通用提示词，表格中有补充时接在末尾。

> Isolate this exact original painted isometric RTS game building as a single professional transparent PNG game sprite. Input 1 is the edit target. Remove the entire salmon orange background, terrain, detached shadows, smoke and steam; retain the full building itself including its foundation and all details. True alpha transparency around the silhouette and in open gaps; solid opaque building, no background color fringe, no ground shadows or glow outside. Keep the original geometry, camera, front corner pointing down, design, shapes, materials, color, warm painted details and outlines exactly. Full object, centered with a small transparent margin on ALL sides, no cropping, no lettering or added objects. Keep the base as a complete isometric diamond, front edges slope 1 vertical to 2 horizontal.

| 输入 | Godot 贴图 | 占地 | 补充提示词 |
| --- | --- | --- | --- |
| [wooden-house.png](wooden-house.png) | [wooden-house.png](../../assets/buildings/wooden-house.png) | 2×2 | — |
| [stone-house.png](stone-house.png) | [stone-house.png](../../assets/buildings/stone-house.png) | 2×2 | — |
| [advanced-windmill.png](advanced-windmill.png) | [advanced-windmill.png](../../assets/buildings/advanced-windmill.png) | 2×2 | Preserve ALL four blades with their tips intact. Transparent gaps around the support beams. |
| [relay-tower.png](relay-tower.png) | [relay-tower.png](../../assets/buildings/relay-tower.png) | 1×1 | Preserve the cyan lit bands and the whole copper finial, no glow on the background. |
| [farm.png](farm.png) | [farm.png](../../assets/buildings/farm.png) | 2×2 | — |
| [advanced-farm.png](advanced-farm.png) | [advanced-farm.png](../../assets/buildings/advanced-farm.png) | 2×2 | — |
| [market-iso.png](market-iso.png) | [market.png](../../assets/buildings/market.png) | 3×3 | — |
| [bank-iso.png](bank-iso.png) | [bank.png](../../assets/buildings/bank.png) | 3×3 | — |
| [warehouse-iso.png](warehouse-iso.png) | [warehouse.png](../../assets/buildings/warehouse.png) | 4×4 | — |
| [wood-workshop-v2.png](wood-workshop-v2.png) | [wood-workshop.png](../../assets/buildings/wood-workshop.png) | 3×3 | Keep saw, logs and timber on a neat square wood-deck platform in isometric projection; no surrounding soil or weeds. |
| [stone-workshop-v2.png](stone-workshop-v2.png) | [stone-workshop.png](../../assets/buildings/stone-workshop.png) | 4×4 | Keep stone blocks, crane, cables and suspended boulder and a neat isometric square stone platform, remove all desert and weeds. |
| [steel-foundry.png](steel-foundry.png) | [steel-foundry.png](../../assets/buildings/steel-foundry.png) | 4×4 | Keep machinery and glowing iron on the complete stone tile platform. No surrounding sand or weeds. |
| [engineering-center.png](engineering-center.png) | [engineering-center.png](../../assets/buildings/engineering-center.png) | 3×3 | — |
| [power-plant.png](power-plant.png) | [power-plant.png](../../assets/buildings/power-plant.png) | 3×3 | — |
| [quarry-v2.png](quarry-v2.png) | [quarry.png](../../assets/buildings/quarry.png) | 2×2 | — |
| [logging-camp-v2.png](logging-camp-v2.png) | [logging-camp.png](../../assets/buildings/logging-camp.png) | 2×2 | Keep the log stack and the suspended claw. Make all spaces between the beams transparent. |
| [hunters-hut.png](hunters-hut.png) | [hunters-hut.png](../../assets/buildings/hunters-hut.png) | 1×1 | — |
| [pump-house.png](pump-house.png) | [pump-house.png](../../assets/buildings/pump-house.png) | 1×1 | — |
| [oil-well.png](oil-well.png) | [oil-well.png](../../assets/buildings/oil-well.png) | 2×2 | Keep the rods and cables and gaps; retain the entire wooden deck. |

导入时按底座宽度每格 192 像素缩放，裁去外围空白，底座前端在画布下沿居中。Godot 开启 mipmap 与透明边缘修正。运行时由 [BuildingView](../../src/Presentation/BuildingView.cs) 统一应用住宅、风车的 80% 显示比例。
