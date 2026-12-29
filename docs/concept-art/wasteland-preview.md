# 盐海搁浅港 · 随机地形实机预览

[运行场景](../../tests/WastelandPreview.tscn) · [随机布局](../../src/Simulation/RandomMapGenerator.cs) · [共用图层](../../src/Presentation/TerrainLayer.cs) · [废土主题](../../src/Presentation/WastelandTheme.cs) · [拼接着色器](../../assets/terrain/wasteland/terrain.gdshader) · [概念设定](map-wasteland-modules-v1.md)

![种子 731 的搁浅货轮、工业遗迹和共享阻挡预算](wasteland-obstacles.png)

[同一镜头的实体占格](wasteland-obstacles-grid.png) · [营地地面的车辙与盐斑](wasteland-ground.png) · [末日城市实机对照](city-preview.md)

## 在主游戏中查看

[水面与树冠动画实录](wasteland-motion.mp4)前 6 秒是满资源试摆的营地水塘，后 5 秒是种子 731 的随机河谷。水面高光缓慢移动，到岸边逐渐消失。林冠随风摆动，树根和投影保持固定。建筑试玩按 P 暂停或继续，英文句点单步推进。独立预览中 P 仍用于返回上一张地图。

运行主场景，选「建筑测试地图」从 [100 金、20 木的营地](wasteland-trial-camp.png)开始，或选「满资源试摆」按 F7 查看[建成后的全景](wasteland-trial-built.png)。F6 切换规划线，Tab 切换等距和正俯视。沿北侧通道走到两片水域之间，向地图西侧平移即可看到[货轮、公路、废弃加油站、厂房与输电线](wasteland-trial-port.png)。在等距画面里，这片遗迹位于总部的右上方、北口的左上方。

两个入口保留营地、资源和北口。新开局时，加油站、厂房和搁浅货轮合计阻挡 67 格，沿用岩石的通行、建造和射线判定。公路、塔架、废车和货柜不占格。旧档按已保存的地形恢复，缺少阻挡格时不绘制大型港区遗迹，以免与已有单位、建筑冲突。山体和随机水系仍在下面的独立场景中查看。

## 在 Godot 中查看随机地形

打开 WastelandPreview.tscn 按 F6，或在项目根目录执行以下命令。新检出的工程先在 Godot 4.8 .NET 中完成贴图导入。

```sh
dotnet build ZD.csproj
GODOT_MCP_RUNTIME=0 godot --path . --windowed --resolution 1600x900 res://tests/WastelandPreview.tscn
```

默认镜头覆盖港区。1 返回港区全景，2 看货轮，3 看加油站，4 看厂房，0 回到地图中央的河谷。R 递增种子，P 返回上一个，换图时重新定位到所选镜头。G 淡化树冠与装饰，叠加地面占格。鲜红色表示废墟实体，橙红色表示岩石，蓝色表示水，浅黄表示沙地，绿色表示森林，紫色表示石、铁、金矿或油田。H 隐藏或恢复说明。滚轮或触控板缩放，中键拖动或方向键平移。

左上角显示岩石格数、废墟格数和合计上限。给上述命令追加 `-- --seed=731 --extra-ruins=0` 或 `-- --seed=731 --extra-ruins=6` 可对照同一张图。参数控制主港区以外尝试放置的大型遗迹数量，范围 0～8，省略时由种子决定。增加 6 处时，种子 731 的废墟从 67 格增至 201 格，岩石从 3214 格减至 3080 格，两次合计均为 3281 格。

下表截图来自 Apple M4 Pro 上的 Godot 4.8 .NET、Metal Forward+。将最后一列追加到上面的 Godot 命令即可定位。追加 `--capture=/tmp/wasteland.png` 可隐藏面板、保存视口并退出。截图需要图形窗口。

| 实机图 | 检查位置 | 参数 |
| --- | --- | --- |
| [港区全景](wasteland-port.png) | 公路、风沙断口与输电线 | `-- --seed=731` |
| [搁浅货轮](wasteland-freighter.png) | 船底盐壳和吊臂 | `-- --seed=731 --view=2` |
| [废弃油站](wasteland-station.png) | 站棚和旧出入口 | `-- --seed=731 --view=3` |
| [厂房旧址](wasteland-factory.png) | 残墙、桁架和烟囱 | `-- --seed=731 --view=4` |
| [河湾港区](wasteland-port-river.png) | 公路另一轴向、船头朝左 | `-- --seed=18` |
| [沿岸港区](wasteland-port-bank.png) | 沿岸船身、路边断塔 | `-- --seed=947` |

以下保留工业遗迹加入前的对照图。用相同种子和河谷镜头可对照资源占格，细节装饰会有变化。

| 资源预览 | 检查位置 | 参数 |
| --- | --- | --- |
| [河谷](wasteland-resources.png) | 两片林地、四类矿油与废弃货场 | `-- --seed=731 --view=0` |
| [占格对照](wasteland-resources-grid.png) | 对照树冠下方的林地边缘和矿脉范围 | `-- --seed=731 --view=0 --grid` |
| [另一处河湾](wasteland-river-bend.png) | 山脚铁矿、金矿与敞门集装箱 | `-- --seed=18 --view=0 --zoom=0.84` |

以下保留加入资源前的[河谷](wasteland-preview.png)与[网格](wasteland-grid.png)及局部对照。用相同参数可看到山水原貌上新增的林地、矿油和遗迹。

| 早期实机图 | 检查位置 | 参数 |
| --- | --- | --- |
| [支流汇合](wasteland-fork.png) | 支流与主河共享水面 | `-- --seed=18 --center=50,24 --zoom=1.14` |
| [入湖口](wasteland-lake.png) | 窄河变宽，山、水、沙岸相接 | `-- --seed=947 --center=95,43 --zoom=0.76` |
| [崖壁近景](wasteland-cliff.png) | 2.5 倍下检查转角、沉积带和临水阴影 | `-- --seed=732 --center=61,61 --zoom=2.5` |

## 同一布局如何适配末日城市

随机预览和两种建筑试玩共用 [MapLayout](../../src/Simulation/MapLayout.cs)。按 **T** 切换主题，保留阻挡边界、射线遮挡、建造格、资源种类与数量、出生口和通路宽度。可对照[废土](city/wasteland.png)、[折楼河湾](city/city.png)与[逻辑占格](city/grid.png)。

| 共享条件 | 盐海搁浅港 | 折楼河湾 |
| --- | --- | --- |
| 连片的硬障碍，有转角和窄口 | 砂岩陡壁、碎裂台地 | 连排车库、塌楼与断墙。转角用坍塌楼板收边，在通道一侧降低墙高 |
| 临水的 11×3 长条障碍 | 搁浅船体 | 侧倒的玻璃连廊或一截折断高架，护栏止于可走岸线 |
| 5×5 和 3×3 的独立障碍 | 厂房、加油站 | 坍塌车站、街角商铺。结合道路朝向选入口和残墙 |
| 水域、森林和可采资源 | 盐岸、旱林和露天矿脉 | 护岸、失养公园和同色可识别的堆料场，保持采集类型及落点 |
| 纯地表细节 | 盐斑、浅车辙、风沙 | 碎地砖、井盖、褪色路标。斑马线只沿接得上的街口出现 |

同一片阻挡可由多件美术拼成，空白地面也可以保留。某个主题缺少合适的大件时，先用该主题的通用断墙或碎石覆盖相同轮廓，避免把另一主题的货轮或红岩带进街区。装饰用单独的随机序列，不能影响地图生成。验收时对照两种风格的占格图，检查单位能否沿相同路线穿过北口、桥头和楼后窄道。

如果设计需要改变路网结构，例如用多条横平竖直的街道取代河谷，就应当作为新的地图布局生成。玩家选择保留同一张地图时，不移动地形或出生点。

### 接入新主题

1. 参照 [WastelandTheme](../../src/Presentation/WastelandTheme.cs) 实现 [MapTheme](../../src/Presentation/MapTheme.cs) 的标题、镜头提示和 `Build(layout, projection)`。在主题自己的目录准备贴图与材质。按 `layout.Sites.Footprints` 的实际范围和方向组合大件，用 `layout.IsOpenLot(x, y)` 筛选空地装饰。装饰随机数由主题根据 `layout.Seed` 单独创建。
2. 用 [TerrainLayer.Create](../../src/Presentation/TerrainLayer.cs) 建立地表，在 `Details` 绘制附属物。地表着色器引入 [map_grid.gdshaderinc](../../assets/terrain/map_grid.gdshaderinc)，用 `logical(world)` 得到格坐标，在输出前调用 `map_grid(color, world)`，沿用同一份占格信息。需要动画时读取 `motion_time`。
3. 在 [随机预览](../../tests/WastelandPreview.cs) 调用 `ApplyTheme` 对比同一个布局，保留镜头、网格开关和动画时间。两种试玩与预览的默认主题在 `MapTheme.Default` 指定。预览可追加 `--theme=city` 或使用 [同图导出命令](city-preview.md#切换和复测)。

## 拼接方式

[道路与地块选址](../../src/Simulation/MapSites.cs)在山水和资源生成完成后查找空地。每张测试图放置一段 23 格直路，含路肩共预留 5 格宽。加油站、厂房和货轮分别预留 5×5、7×7、13×5，外围一格供绕行，实际阻挡 3×3、5×5、11×3。立塔与断塔只预留装饰空间。随机图按最终实占格数等量收缩岩脊边缘，岩石加废墟最多占 128² 的 30%，即 4915 格。水域和树林另算。对照 261 个种子、每个种子额外放置 0 和 8 处废墟，岩石与废墟合计为 2947～3524 格，水、林、矿、油位置不变。

独立预览按种子生成 128 × 128 的岩石、水和沙地，再在沙地上按四邻接生长资源簇。林带优先选河岸，矿脉优先选山脚，原油偏向远离河流的平地。中心半径 14 格内优先放置两片林地、石铁金矿和油田各一处，便于直接对照。贴图按落脚点从后向前绘制。废车和货柜仅在空地试摆，不修改格子类型。随机布局仅用于等距视觉测试。

渲染器将自然岩石、水、林地写入 RGB 遮罩，A 通道区分废墟基底、草地和矿油。着色器按连续世界坐标取样，在材质边缘镜像延伸，并用两个方向和尺度混合岩顶。水陆交界根据邻格过渡到浅水和盐边，遇到岩石改用湿暗崖脚。沿屏幕竖直方向查找最近的岩体边界，决定显示岩顶、崖面或地面。车辙和盐斑按地图逻辑坐标铺设，不改变占格。PNG 依赖配套着色器完成接边，不能直接作为整套菱形图块导入 TileSet。

G 显示地面的原始格子。岩顶有高度，可能在投影中盖住后方格子，岸线也有小幅自然起伏。接入对局前仍需测试崖后单位遮挡、窄口的实际通行和不同显卡的开销。

## 贴图与生成提示词

十三张原始 PNG 由内置 imagegen 生成，Godot 启用 mipmap。下列链接指向游戏读取的文件。

### [asphalt.png](../../assets/terrain/wasteland/asphalt.png)

Square edge-to-edge image, a hand-painted tiling game texture of worn post-apocalyptic sun-bleached asphalt pavement viewed perfectly vertically overhead. Dark desaturated cool graphite blue gray asphalt with a subtle warm dusty undertone. Large spontaneous irregular meandering fissures and branching narrow cracks housing some pale ochre sand, broken-off chunks, with a few scattered small patches of sandy gravel, soft broad painted weathering. Around 10 major broken pavements across the width, irregular unplanned angular forms, large quiet unbroken areas of asphalt. Clear crisp brush strokes on edges, beautiful semi-realistic hand-painted digital strategy game art. This is a seamless square surface MATERIAL texture, only road surface covers every pixel to all four edges. Uniform illumination, no horizon, no perspective, NO lane markings, NO paint, no road edges, curbs, rectangular tiles, concrete blocks, manholes, text, grass or objects.

### 工业遗迹共用提示词

以下四张 PNG 为透明背景。各自的描述接在共用提示词之后。

A single finished production sprite for Salt Harbor, an original postapocalyptic 2D hand-painted strategy game set in a sunbaked salt wasteland. A truly transparent PNG with empty alpha around the object, fully isolated, centered, complete, modest clear padding on all sides, no cropped extremities. 2:1 isometric parallel projection, camera elevation 30 degrees, visible roofs, ground axes slope plus/minus 26.565 degrees from horizontal, perfectly vertical uprights, no perspective convergence. Luminous warm desert sun from upper left, dark occlusion and short soft contact shadows under the object. Beautifully crafted detailed semi-realistic digital gouache game art with crisp edges, strong graphic readability, worn tactile materials, delicate dark ink edges and painterly highlights. Absolutely NO words or letters or numbers or logos, no characters, no adjacent roads, no vehicles, no landscape, no horizon, no floating base tile and no frame.

### [freighter.png](../../assets/terrain/wasteland/freighter.png)

Wide landscape canvas. The subject is one massive derelict ocean-going general cargo ship, stranded on dry land, long and slender, its long axis from upper left rear toward lower right bow, bow points toward bottom right. We see both the deck from above and the entire broad port side. Vivid weathered faded petrol turquoise blue upper hull, rust orange lower hull, rich umber rusty streaks, huge damaged anchor on bow with a short broken chain trailing down onto ground, half-collapsed cream white bridge structure, orange and black funnel at stern, two giant empty dark open rectangular cargo holds, broken leaning loading derricks and rigging. Vary the silhouette. A few small pale sand drifts and crusts of white salt just at foot of keel. Hull grounded on its belly, slight list, showing time and decay. NO water, NO sea, no surrounding sand area, no dock. The ship is the entire subject.

### [station.png](../../assets/terrain/wasteland/station.png)

Square canvas. One small abandoned roadside gasoline service station in ruins, its forecourt faces the viewer. Distinct silhouette of a large flat cantilevered square canopy in faded vermilion red and creamy ivory with a wide turquoise stripe, one roof corner collapsed, torn sheet metal, two vintage rusty red fuel pumps with tangled black hoses underneath, weathered little turquoise storefront with broken glass, high old pole with a blank circular rust-red sun-faded sign, patched roof, a discarded tire and tufts of yellow grass at the foundation. The whole station sits on a tight irregular footprint of broken concrete with sand blowing over it, fading out at the object edges. Nostalgic and instantly identifiable. Show all equipment. No writing, no cars.

### [factory.png](../../assets/terrain/wasteland/factory.png)

Square canvas. One abandoned ruined industrial machine works, dramatic tall red brick smokestack with two chipped cream painted bands, partially collapsed dark red-brown brick factory hall with a huge hole in its sawtooth corrugated faded blue-gray roof and exposed rusted triangular iron roof trusses. Light shining down onto scattered rust-orange machinery, broken high grids of windows with dark interiors, and one large open factory gate facing the viewer with scattered bricks. A few tan weeds, broken pipes and rubble on a tight irregular base of cracked concrete that ends at the edge of the ruins. Keep a strong recognizable silhouette of a half-destroyed factory. No smoke, no flames, no writing.

### [pylons.png](../../assets/terrain/wasteland/pylons.png)

An atlas sprite pair of two SEPARATE assets in a wide 2:1 landscape canvas divided into two equally sized SQUARE halves with a large empty transparent gutter between. Each asset centered and fully contained in its own half with generous space on all sides. Left half: a single full height upright derelict rust brown steel lattice high voltage pylon on four old concrete feet, with broad tiered horizontal arms, triangular peak, dangling dark ceramic insulators and a few short severed wires, subtle faded red and cream hazard stripes on legs, strong graphic silhouette, dark legible steel trusses. Right half: a matching but destroyed transmission tower whose upper half has fallen over, bent broken lattice steel sprawled along ground, mangled crossbars, fractured concrete, coils of black wire and a few amber tufts of dried grass. NO connecting wires between the two illustrations, no power lines extending away from either, no ground tile. Two distinct sprites entirely surrounded by transparency.

### [cliff.png](../../assets/terrain/wasteland/cliff.png)

A game texture for the vertical walls of the red sandstone cliffs in Salt Harbor, a 2D hand-painted isometric post-apocalyptic RTS. Make a pure full-bleed seamless horizontal REPEATING rock wall material, a LONG WIDE 3:1 panorama rectangle, entire frame filled by the vertical cliff face, perfectly straight-on orthographic front elevation of a single continuous sheer face. No ground, sky, top surface, silhouette, base, ledges with foliage, frames or margins. This is a TEXTURE. Many (about 28 across the sheet) thick irregular subtly faceted vertical sandstone columns divided by dark organic cracks and vertical clefts. The top quarter is warm sunset terracotta, ONE distinct pale golden cream band of contrasting sedimentary rock running continuously from left edge to right at 32% down from top, subtly undulating around this height and about 9% of the total height in thickness. Under it, rich rust-red and burnt sienna, deepening to muted dark brown-violet near the foot. Broken angular rock forms, highlights on beveled edges, painted contact occlusion between columns, deep warm shadows, fine weathered cracks. Dry desert badlands geology. Beautiful polished stylized semi-realistic hand-painted strategy game art, readable graphic shapes, confident brushwork, detailed yet uncluttered, fine dark ink edges and buttery warm light from upper left. Natural variation across width. Tileable left-to-right. No man-made masonry, no bricks, no props or text.

### [mesa.png](../../assets/terrain/wasteland/mesa.png)

Seamlessly repeating TOP SURFACE material texture for red sandstone mesa caps in a hand-painted 2D isometric RTS game, square, full bleed, orthographic directly overhead, no perspective, no side faces, just flat material edge to edge. Tightly packed naturally fractured sandstone rock pavement in hot warm reddish ochre and burnt orange, like the sunlit top of an Arizona sandstone butte. Strongly irregular medium to large flat slabs locked together with very fine dark broken hairline fissures. Around ten slabs across the width with varying sizes, a few little chips, angular facets, occasional clusters of smaller cracks. Soft sunlit golden-orange highlights on the top-left beveled rim of each rock. Large restful areas of broad painterly color between cracks. Gorgeous high-end semi-realistic hand-painted game art with clean readable shapes, warm painterly details, subtly inked edges. Rich but not noisy. No round cobbles, no pattern grid, no grass, no sand, no deep shadows, no mountains, no sky or clouds, no typography, no border, no light gradient. Fills entire square canvas, seamless tileable albedo.

### [brine.png](../../assets/terrain/wasteland/brine.png)

One square full bleed seamlessly repeating pool water texture for the surface of a turquoise salt lake in a hand-painted strategy game. Entire image is deep muted teal blue-green water, a flat expanse, seen from high above, with gently rippling wind streaks and fine, short, broken pale mint highlights, sparsely distributed evenly across the entire canvas. The reflected marks are predominantly thin nearly horizontal strokes, irregularly clustered, subtle, a tiny number are tiny ivory sun glints. Mid to dark tranquil petrol teal base color (#196865). Soft broad submerged dreamy brushstroke patches in subtly different shades of malachite and deep blue green give varied depth. A polished, designed digitally hand-painted 2D game material with lovely painterly accents like an illustrated semi-realistic RTS. Very calm, restrained contrast, water on all four edges, tile seamlessly, uniform illumination, no horizon, no depth perspective, no sky, no banks, no shores, no terrestrial objects, no caustic lattice pattern, no big waves, no typography or frame.

### [salt.png](../../assets/terrain/wasteland/salt.png)

A square seamless game terrain texture, top down orthographic, 100 percent covered by pale sunbaked sandy clay of a dry ancient salt lake bed in a desert wasteland. Hand painted semi-realistic isometric RTS ground material for a large quiet buildable area. Warm biscuit, tawny buff and pale honey sand hues, golden apricot dust in broad soft painterly patches. Flat surface, subtle low contrast, clear and calm. Mostly empty sandy dirt with a few scattered delicate islands of PARched angular mud cracks, sparse tiny clusters of small ochre stones and grit with thin soft contact shadows. About 20 cracked earth polygons across a full tile; cracks very thin, subtle, intermittent, dusted over by windblown sand, only some areas. Polished art-directed illustrated game texture, crisp tasteful painterly brushwork, natural color variation, seamless tiling albedo, even brightness across entire square; no vegetation, no big rocks, no water, no road, no objects, no horizon, no perspective, no text, no borders, no vignette.

### [tufts.png](../../assets/terrain/wasteland/tufts.png)

One game sprite sheet with transparent background. Square canvas with exactly FOUR separate isolated small decorative terrain sprites laid out as a precise 2 by 2 grid, one cluster centered in each quadrant, generous completely transparent spacing between quadrants, no objects touching other quadrants. Professionally illustrated semi-realistic isometric desert strategy game, elevated 30 degree view, painterly details with delicate ink contours, sunlight from upper left. Rich warm color, short soft contact shadows. Upper left: a clump of golden straw dry riverside reeds with a few warm brown cattail spikes and dry grass blades in a fan shape, distinct amber silhouettes. Upper right: a smaller tuft of desert grass, sun bleached wheat-yellow and olive blades, a few tiny pebbles. Lower left: a small pile of 4 angular broken rust-red sandstone rocks and orange pebbles, bright top planes, brown shadow faces. Lower right: a different low scattered pile of light tan sand and ochre boulders with some thin leafy dried grass. Each group fits comfortably inside its own quadrant with margins on all sides. Base of each object touches its own invisible ground. No circular terrain base, no pads, no backdrop, no soil patches, no scenery, no titles, no lines or words. Transparent PNG.

### 林木、资源与遗迹图集的共用提示词

Create a square game sprite texture atlas PNG with FULLY TRANSPARENT BACKGROUND. Exact mathematical 2 x 2 sheet of FOUR independent isolated sprites. Four equal square quadrants, one complete illustration centered inside each quadrant, with wide empty transparent gutters between. Boundaries at exact halfway points. No sprite may approach within 6 percent of canvas width from the central axes. NO grid lines, dividers, background, ground tile, typography or frames. All in identical elevated 2:1 isometric orthographic view from above, for an original hand painted post-apocalyptic desert strategy game called ZD. Very readable bold graphic silhouettes at small scale. Sunlit upper left, short soft contact shadows to lower right, warm highlights, cool dark recesses, fine ink edges, detailed yet bold semi-realistic painterly illustration. No text, symbols, letters, humans, bases or platforms.

以下三张透明图集均为 1254 × 1254，各按左上、右上、左下、右下顺序取四个象限。将对应的描述接在共用提示词之后。

### [grove.png](../../assets/terrain/wasteland/grove.png)

FOUR individual characterful windswept drought-resistant trees in a dry river valley, one rooted mature tree per quadrant. Olive sage and desaturated forest green leaves, patches of warm dusty golden highlights, twisted charcoal brown trunks, roots touching ground. Give each tree a CLEARLY different silhouette. Upper left: tall dark bottle green columnar cypress with a strong trunk and layered irregular crown. Upper right: wide old spreading acacia, asymmetrical umbrella-shaped crown with feathery clumps of dusty light olive foliage and visibly branching gnarled trunk. Lower left: dense darker sage eucalyptus with rounded clumps of leaves and leaning split pale trunk. Lower right: truly dead weathered twisted deciduous tree with thick angular bare boughs and a few rusty brown leaves. Keep each of these 4 trees fully isolated with clear gaps between. No other objects, no scenic soil.

### [deposits.png](../../assets/terrain/wasteland/deposits.png)

FOUR small LOW FLAT natural resource outcrops as ground decals seen from a high angle. These are low and broad, like ground-hugging exposed ore beds in arid sandy soil, each with a rough elliptical footprint about 2 times wider than tall. Absolutely NO raised bulky mountains, no symbols and no floating crystals or loot. Scattered gravel at edges. Four deposits must be instantly distinguishable by color. Upper left: a cluster of fractured chalk white limestone boulders and light grey stone slabs, beige fissures. Upper right: a jagged bed of dark cool gunmetal slate iron ore with bold angular silvery steel glints, a few rusty ochre veins. Lower left: dark brown bedrock rich with really vivid bright yellow-gold native mineral seams in bold thick zigzag bands and clusters of nuggets embedded in the rock, no coins. Lower right: irregular flat inky black petroleum seep puddle with fine oily purple and blue iridescent sheen, a few shiny round tar bubbles at surface, black mud at edges and a small offshoot puddle. No machinery, barrels, tools or greenery.

### [wrecks.png](../../assets/terrain/wasteland/wrecks.png)

FOUR rusting abandoned transport props for the dried-up industrial harbor of Salt Sea. Very clear consistent high-angle isometric projection, show roofs and sides. No terrain base, no signs, no readable writing, no logos. Top left: one abandoned faded turquoise 1970s sedan, front end pointing down left, shattered windshield, flat tires, rusted out roof, door ajar. Top right: one crooked burned out and rust orange pickup truck with one broken headlight, peeling ivory paint on hood, empty flatbed, nose pointing down right. Lower left: ONE long weatherbeaten rusty faded red corrugated steel shipping container with closed metal double doors, long axis from upper right to lower left, doors facing lower left, strong ridges and obvious weathering. Lower right: ONE abandoned faded teal-blue corrugated shipping container, long axis from upper left to lower right, doors half open facing lower right with dark empty cargo space and a little sand. All stand by themselves and have a few tiny stones and barely visible dry grass just around their feet. No people.
