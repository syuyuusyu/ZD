# ZD 建筑美术与防御玩法交接

**2026-12-31 正俯视更新**　F1 切换后使用[独立屋顶和废墟图集](building-roofs.md)。可对照[营地全景](building-roofs-overview.png)与[连排住宅](building-roofs-housing.png)核对实际占地。下方为早期等距贴图和试摆记录。

2026-12-28 · 对应代码基线 `73cbf9d`。新会话先看[游戏整图](building-map-filled.png)、[防御页实拍](building-map-defense-menu.png)和[开发计划的交接记录](../../DEVELOPMENT_PLAN.md#新会话交接)。要改通行、攻击或存档时，再读[施工和占地规则](../TECHNICAL_DESIGN.md#建造与资源)。

## 目前画面里有什么

经济模式共 **31 种建筑**。24 种非防御建筑和 7 种防御建筑都使用等距贴图。另有 4 张农田纹理。[防御建筑](../../src/Presentation/BuildingView.Defense.cs)在绘制时按部件读取原画，墙顶、墙面、门扇、哨塔主体和弩塔底座使用独立纹理坐标，旗帜、探灯和弩机由代码绘制。

| 目录或入口 | 用途 |
| --- | --- |
| 本目录 | 概念图、组合试摆、游戏截图和[第二批 19 张贴图的制作记录](building-sprite-prompts.md)。`.gdignore` 让 Godot 跳过这里的设计稿。 |
| [assets/buildings](../../assets/buildings/) | 游戏读取的 PNG，包括两张按轮廓取样的太阳能设计原图。文件名和 `BuildingKind` 的对应关系见 [BuildingView.cs](../../src/Presentation/BuildingView.cs) 的 `_sprites`。 |
| [assets/terrain](../../assets/terrain/) | 普通青麦、高级金麦各有等距和正俯视两份。两种视角都按实际产粮格裁切。 |
| [building-motion.json](../../config/building-motion.json) | 24 种经济建筑的周期和部件位置。修改后重新编译，普通经济局、联机和试摆共用。 |
| [BuildingTestMap.cs](../../src/Simulation/BuildingTestMap.cs) | 地形、建筑规划和北侧防御区。规划线由 [BuildingMapGuide.cs](../../src/Presentation/BuildingMapGuide.cs) 绘制。 |
| [BuildingArtPreview.tscn](../../tests/BuildingArtPreview.tscn) | 早期六种贴图的小场景，适合比较单栋比例。整图、城门和战斗请从游戏开局进入建筑测试地图。 |

首批六种建筑可对照[指挥中心](headquarters.png)、[兵营](barracks-iso.png)、[高级采石场](advanced-quarry.png)、[风车](windmill.png)、[帐篷](tent-v2.png)和[木墙](wooden-wall-1x1.png)。查看[首批试装近景](building-preview-close.png)时，以当前游戏中的缩放和占地为准。

## 复现当前版本

在项目根目录使用 Godot 4.8 .NET 和 .NET 10。已有导入缓存时可直接运行以下命令。

```sh
dotnet build ZD.csproj
GODOT_MCP_RUNTIME=0 godot --path . --windowed
```

1. 选择 **满资源试摆**。默认自由建造、瞬时生产、全科技、库存补满，总部半径 200 格。**F6** 切换规划线，**F7** 补建合法空位，**F1** 切换投影。新局一键完成后含总部 149 座、26 种，石墙、木石哨塔和木石门留给手动摆放。要在同一张图上测试实际成本、科技与供电，选择 **建筑测试地图**。
2. 在北侧 **x=65～74、y=25～34** 的 10×10 泥地区测试防御。左右是水，正北入口宽 10 格，南侧接 4 格营地通道。**B → PageUp** 进入防御页，按 **2 / 3** 放木 / 石哨塔，**4 / 5** 放木 / 石门，**R** 旋转，**1 / 7** 补木 / 石墙，**6** 放弩塔。双击同类木制防御建筑可批量升石制。输电塔用 **B → E**。
3. 要看施工，在 **Shift + F1** 面板关闭瞬时生产。让一名守军原地坚守，在脚下放塔或门，再让另一队穿过。**P** 暂停游戏，英文句点推进一步。鼠标指向工地按空格暂停或恢复施工。**Enter** 启动首波，观察敌军在门端受阻及破门后的路线。
4. **F5 / F9** 使用独立槽 `user://building-trial.zds`，读档后暂停。旧档保留原地形。要看最新布局，直接新开测试地图。

| 核对内容 | 游戏实拍 |
| --- | --- |
| 营地与密集住宅 | [等距规划](building-map-plan.png) · [正俯视](building-map-overhead.png) · [96 顶双排帐篷](building-map-tents.png) |
| 采集与加工 | [矿区](building-map-resource.png) · [工业区](building-map-industrial.png) · [农田](building-map-agriculture.png) · [临水缺格](building-map-shore.png) |
| 防御 | [入口及水带](building-map-defense-top.png) · [首波](building-map-defense-wave.png) · [四向门等距](building-map-gates.png) · [四向门正俯视](building-map-gates-top.png) |

## 延续现有美术

- 沿用废土工业风、暖色木材、旧金属和清晰轮廓。优先用[铸造厂](steel-foundry.png)、[木工坊](wood-workshop-v2.png)、[石工坊](stone-workshop-v2.png)对照材质。加工建筑要能看出原料、加工设备与成品。采集建筑突出取料设备，森林、矿脉、水面和油田由地图提供。
- [等距投影](../../src/Presentation/MapProjection.cs)每格宽 64、高 32。底座边缘按 2:1 对齐，建筑正门随立面走向，避免额外偏转。大型建筑参考[兵营](barracks-iso.png)、[仓库](warehouse-iso.png)、[市场](market-iso.png)、[银行](bank-iso.png)。看比例时同时比较相邻建筑、墙和单位。
- 方形底座按每格宽 192 素材像素制作，透明 PNG 下沿中点对齐底座前角。运行时按三分之一绘制，阴影单独画，导入开启 mipmap 和透明边缘修正。帐篷、木屋、石屋及两级太阳能站已在代码中居中缩至 80%，不要在素材里再缩一次。升级前后保持占地与锚点一致。
- 水泵房沿用 `Fisher` 与临水供食规则，建在岸上草地。两级农舍均占 2×2，周围 6×6 内最多 32 格作物。只画正常运行农场的未占用草地，工地和可穿行的门也会遮挡。门只扣实际三格。判定见 [ResourceCollection.cs](../../src/Simulation/ResourceCollection.cs) 和 `BuildingView.CropCells`。
- [动画配置](../../config/building-motion.json)以原图左上角为原点，单位是像素。`Period` 是每个循环的逻辑步数，每秒 20 步。`Lights` 和 `Smoke` 是坐标对列表。`Flag` 依次为旗尾 x、旗杆 x、分区下界 y。`Wheel` 为中心 x、y 及两个投影半径。`Stroke` 为冲头矩形 x、y、宽、高和行程。调旗帜前先确认分区内没有屋顶或烟囱。
- 换图时同时核对[机械部件](../../src/Presentation/BuildingView.Machinery.cs)中的轮毂、底架、吊爪、抽油机支点及裁切轮廓。全景保留机械动作、旗帜、灯光、烟雾和作物摆动，0.45 倍以下减少旗面分段和烟雾采样。正俯视沿用简化图形。断电时停机并压暗贴图。[输电塔断电稿](relay-tower-off.png)和[发电厂停机稿](power-plant-off.png)可作状态参考。

### 太阳能站

[查看 9.6 秒的游戏实录动图](solar-buildings.webp)。上排依次是普通太阳能站、高级太阳能站和抽油机，下排是伐木场、高级采石场和发电厂。六个镜头来自同一张满资源试摆地图，每两步采样一次。

[木架蓝板](../../assets/buildings/solar-power-station.png)与[金属架深色板](../../assets/buildings/advanced-solar-power-station.png)直接使用 1254×1254 原图。与其他透明素材不同，两张图的背景和地面阴影由[部件轮廓](../../src/Presentation/BuildingView.Solar.cs)排除。支架和板面分开取样。若换图，先核对底座前角 (626,1144)、横轴、四个玻璃内角与发光点，再检查两种投影下俯仰的两个极限姿态。配置中的 `Mill` 和 `AdvancedMill` 分别对应普通站和高级站。

## 防御建筑的约定

**已确定的通行规则**　从建造指令成功占地起，自己和队友可以穿过或停在输电塔、哨塔、弩塔和门上。无需让位，保留原命令。完工后有守军站在门格或正交相邻格时门扇收拢，离开后合上。暂停施工、完工和门扇动画都不影响通行。敌军受阻，敌军已占格时拒建。木石墙和普通建筑仍挡住双方。射击视线另行判定，站上哨塔不会自动获得驻军能力。

**门的方向**　以点击格为中心，沿轴线两侧各延伸一格，不另占门柱。端点和中心共用一个实体及生命值。制作四向贴图时按下表对照屏幕方向，切换投影不改变逻辑方向。

| R 键次序 | 逻辑轴 | 正俯视 | 等距 |
| --- | --- | --- | --- |
| 初选 `AlongX` | (1, 0) | 横 | 左上至右下 |
| 一次 `DiagonalDown` | (1, 1) | 左上至右下 | 竖 |
| 两次 `AlongY` | (0, 1) | 竖 | 右上至左下 |
| 三次 `DiagonalUp` | (1, −1) | 左下至右上 | 横 |

渲染、预览、占地和收回地块用 [BuildingDefinition.CellAt](../../src/Simulation/Building.cs) 和 `CellCount`。门的 `Size` 为 1，单读它会漏掉端点。斜门不占满 3×3，敌军不能切角穿过。门端可受击，整扇门被毁时三格一同释放。方向已进入指令、快存和联机快照，见[协议记录](../M7_LAN.md#经济模式实测)。

**暂定数值**　木石墙、门、哨塔目前均免接电网、无感染防线。以下取自 [EconomyRules.cs](../../src/Simulation/EconomyRules.cs)，正式平衡待定。

| 建筑 | 占地 | 费用 | 工期 | 生命 |
| --- | --- | --- | --- | --- |
| 木墙 | 1×1 | 10 金、3 木 | 10 秒 | 400 |
| 石墙 | 1×1 | 20 金、3 石 | 15 秒 | 800 |
| 木哨塔 | 1×1 | 50 金、10 木 | 15 秒 | 600 |
| 石哨塔 | 1×1 | 100 金、10 石 | 20 秒 | 1200 |
| 木门 | 1×3 | 30 金、9 木 | 15 秒 | 600 |
| 石门 | 1×3 | 60 金、9 石 | 20 秒 | 1200 |

## 后续设计可直接使用的参考

| 主题 | 优先参考 | 待处理事项 |
| --- | --- | --- |
| 墙与门 | [木墙](wooden-wall-1x1.png)、[石墙](stone-wall-1x1.png)、[木门](wooden-gate-1x3.png)、[石门](stone-gate-1x3.png)、[木墙拼接](wooden-gate-wall-assembly.png)、[石墙拼接](stone-gate-wall-assembly.png) | 木石墙均按 1×1 拼接，等距总高 64。门扇沿轴线滑动，纹理随开口裁切。 |
| 哨塔与弩塔 | [木哨塔](watchtower.png)、[石哨塔](stone-watchtower.png)、[防御塔](defense-tower-v2.png)、[高级防御塔](advanced-defense-tower-v2.png) | 哨塔待战斗单位定稿后校准顶部护栏和驻军比例，避免抬高整座塔。防御塔底部不加门，现有弩塔能自动攻击，高级版仍是概念。 |
| 陷阱 | [木质](wooden-trap-v3.png)、[铁质](iron-trap-v3.png) | 等距和按钮取自[指令图集](../../assets/hud/command-deck.png)，正俯视使用[木桩与铁丝网](../../assets/buildings/traps-top.svg)。两种均可贴邻，友军可安全通过。 |
| 侦察与能源 | [单望远镜瞭望塔](lookout-tower-v2.png)、[雷达塔](radar-tower.png)、[太阳能](solar-power-station.png)、[高级太阳能](advanced-solar-power-station.png) | 瞭望塔和雷达塔尚未实装，与驻军哨塔分开。两级太阳能站已实装，分别使用木架蓝板和金属架深色板。 |

**建议下一步**　对照[防御区实拍](building-map-fortifications.png)检查密集守军经过门扇和哨塔时的遮挡。驻军、正式平衡与其他候选建筑均未定排期。

仅更换静态素材时，先运行 [BuildingMapTests](../../tests/BuildingMapTests.cs)，再用游戏窗口检查两种投影和缩放。改变占地、通行或存档时，按[专项复测清单](../../DEVELOPMENT_PLAN.md#四向门与友军通行)验证。此前的无窗口测试不能代替正式贴图和动画的实机检查。
