# Doom Town · 失钟镇

一座从铁路修造厂发展起来的小镇。镇上的灯全灭了，只有穿过钟面的菌丝还在发光。沿着街上的红色细根往回看，就能找到镇公所。

![失钟镇街区](doom-town-v1.png)

## 建筑造型

单体图用于比较轮廓。感染后的窗户、灯光和菌丝配色以街区图为准。游戏已使用[透明图集](../../assets/buildings/doom-town.png)，见[随机经济局实机画面](../ui/doom-town.png)和[占地及出尸规则](../TECHNICAL_DESIGN.md#失钟镇)。

![六栋建筑单体对照](doom-town-buildings-v1.png)

| 图中位置 | 建筑 | 远看轮廓 | 近看感染痕迹 |
| --- | --- | --- | --- |
| 左上 | 铁路工人木屋 | 蓝瓦尖顶、单烟囱、塌门廊 | 地窖盖被顶开，露出红色菌囊 |
| 中上 | 街角杂货铺 | 圆角双层店面、黄白条纹雨篷 | 菌丝从橱窗下沿钻出，爬过空果箱 |
| 右上 | 高架水塔 | 铁锈红罐身、白色横带、透空钢架 | 一条粗根沿塔腿盘上水罐 |
| 左下 | 机车修造厂 | 锯齿形天窗、高砖烟囱 | 半开的卷闸下，菌丝沿铁轨爬出 |
| 中下 | 钟楼镇公所 | 青铜尖顶、巨型钟面、双侧台阶 | 主根劈开钟面，沿正门台阶分叉到广场 |
| 右下 | 隔离医院 | 低矮白楼、十字女儿墙、弧形玻璃病房 | 菌囊顶穿病房屋顶，压碎玻璃 |

## 生成记录

使用内置 imagegen。两张图均为 1536 × 1024 PNG。

<details>
<summary>游戏透明图集 · 以单体图为编辑目标、街区图为光色参考</summary>

```text
Use case: precise-object-edit
Make ONE TRANSPARENT game sprite atlas PNG of these six Doom Town infected structures, exactly three columns by two rows, landscape 3:2, on a fully transparent alpha background. First image is the edit target. Reproduce the same six isolated structures in exactly that order with their diamond foundations and isometric viewpoint. The second image is reference ONLY for their unlit abandoned mood, cool desaturated slate colors, black broken windows, glowing ruby-red infected roots. All yellow lights OFF. No other scenery, shadows, vegetation, people, roads or effects. Every sprite must be fully isolated and intact within its own square cell with generous 8% TRANSPARENT margins each side, above and below; leave very clear transparent horizontal and vertical gutters for cropping. NO touching. Make all objects slightly smaller to fit the margins, town hall included. Center each in its own tile. No text, layout lines, background or labels. Row one is blue gable cottage, striped awning grocer, red water tower on open legs. Row two is brick sawtooth locomotive shed, ornate pale town hall with tall green clock tower and broken clock, white hospital with red medical cross. Rich graphic painted textures, crisp silhouette, saturated red highlights on infected growth, clean dark outlines. Fully opaque structures, true alpha around and through gaps.
```

</details>

<details>
<summary>单体图提示词 · 参考现有建筑近景 building-preview-close.png</summary>

```text
Use case: stylized-concept
Asset type: original enemy settlement architecture lineup for the isometric survival RTS ZD, Doom Town.
Input 1: reference image for the game's precise painted sprite rendering, camera, weight of edges and chunky proportions ONLY. Design entirely new civilian buildings belonging to a ruined railway mill town overrun by a strange red blight.
Create a beautiful professional art sheet, wide landscape 3:2. EXACTLY SIX separate complete isometric building designs centered in an invisible 3 column x 2 row grid on a single uninterrupted flat light warm bone-grey field. Absolutely NO titles, letters, numbers, labels, frames or dividing lines, no map. Make the six silhouettes large, generously separated and balanced. Each stands on its own thin, neatly bounded chipped pavement diamond with just a few local props; soft tight contact shadows. Identical orthographic camera for every asset: true 2:1 isometric front corner down, parallel ground lines, 30 degree elevation, two visible facades. Clear silhouette and sharp line work. A coherent little world of original interwar civic and industrial architecture, with fine hand painted gouache material highlights, chunky carefully designed details and rich saturated color accents. Directional light from upper left. Maintain clarity at thumbnail scale.
TOP LEFT: a SMALL squat off-white timber railway worker's cottage with a single steep broken petrol-blue shingle gable, brick chimney, collapsed front porch and a dark pried-open cellar hatch. A little burgundy blight at the hatch.
TOP MIDDLE: a distinctive two-storey corner GROCER with a rounded corner entrance, faded butter-cream plaster over brick, a large torn ochre and ivory striped wraparound canvas awning, flat roof, overturned produce crates and a broken front display.
TOP RIGHT: a tall cylindrical rust-red riveted WATER TANK with a pale flaking horizontal band and a torn-open lid high on four splayed steel lattice legs, diagonal braces, hanging ladder and a crimson creeper spiralling down one leg. Open negative space through legs.
BOTTOM LEFT: a low, long red-brick ENGINE SHED with three bold sawtooth northlight roof ridges, a single tall smoking-free brick chimney, one big half-raised blue steel shutter and two rails emerging from its dark mouth, old flywheel outside.
BOTTOM MIDDLE: the HERO landmark ornate pale limestone TOWN HALL with broad split steps and a single tall square clocktower above the center facade, large cracked ivory clock faces with hands and tick marks only, asymmetrical broken verdigris mansard spire, exposed bronze bell. A strong single branching streak of deep carmine blight tears down its front from the clock to its wide open main entrance. Most prominent and grandest structure.
BOTTOM RIGHT: an emergency isolation ward, a broad low mint-white art deco INFIRMARY with a curved glass sunroom wing, oversized faded red medical cross on the parapet, bent stretcher and ruptured roof revealing a mass of red growths.
The buildings must all look clearly different in massing and roof silhouette. Unifying cue: localized wine-red fleshy cord-like fungal roots with sparse glowing vermilion nodules pushing out through an inky black opening on each, a few broken beams, elegant controlled decay. Architecture always dominant, avoid overgrown clutter, no flames, no fog, no people, no flags, no vehicles, no HUD. Keep all six bases and tops fully in frame.
```

</details>

<details>
<summary>街区图提示词 · 参考六栋单体图 doom-town-buildings-v1.png</summary>

```text
Use case: stylized-concept
Asset type: fully illustrated isometric RTS environment key art, a playable enemy settlement called Doom Town. Wide cinematic landscape 3:2. No text, no typography, no UI.
Input 1 is the reference for all six architectural designs and the sharp, richly painted isometric game art. Stage these same designs together in a SINGLE continuous landscape, no lineup, no separate bases or floating platforms. Keep the six recognizable roof shapes, colors and construction details in the reference. IMPORTANT change the mood and state: all ordinary lights are OFF. Black broken or boarded windows. No yellow lamps, no warm interiors. Empty, utterly lost to infection. Cool diffuse overcast light in the last hour of daylight with soft pale blue highlights from upper left picking out the architecture. Clearly readable buildings in desaturated slate blue, old teal, soot, aged ivory, deep muted brick and rich burgundy-red. Only the infected growth glows ember red. Quiet, haunted and beautiful. Crisp hand-painted high-end game illustration with disciplined value grouping and fine outlines like the reference.
Orthographic 2:1 isometric bird's eye real time strategy game view. NO sky or horizon. Fill the entire image edge to edge with terrain. A believable compact abandoned railway town surrounded by dry grasses, bare trees, broken fences and a few small clusters of dark pines at the outer margins. In the very center the grand CLOCK TOWER TOWN HALL is much larger and taller than the others and faces an open cracked cobblestone plaza. A single massive organism is emerging through its belfry, splitting the clock, deep crimson roots spilling down its steps then branching into the seams of the paving toward the different buildings, like arteries, a few tiny bright scarlet nodes. Leave broad open navigable lanes. At rear left the brick sawtooth engine shed with chimney straddles a rusty rail line running diagonally out to left, with a single old derailed freight car; at rear right a rusted elevated cylindrical water tank above a broken pipe. At middle left the ochre striped corner grocer, with mostly empty rotted crates. At middle right the white cross infirmary with ruptured glass bay and large red spore sacs. In near foreground three SMALL broken blue roof workers cottages in staggered pairs and singles either side of the broad entrance street that leads the eye into the square. Vary the damage. Town hall unobstructed, including its steps. Dim red infection visible locally on every structure, but allow the blue-grey streets to breathe. A handful of tiny scattered zombie silhouettes wandering aimlessly around the square for scale. Make them very small. No active fighting, no fire, no gore, no fog obscuring details. Beautiful, cohesive and usable as a visual guide for a strategy game level.
```

</details>
