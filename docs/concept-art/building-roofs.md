# 建筑正俯视图集

内置 imagegen 生成三张独立 PNG。玩家建筑的图格顺序见 [LoadTopSprites](../../src/Presentation/BuildingView.cs)，失钟镇按 [DoomKind](../../src/Simulation/DoomTown.cs) 枚举顺序排列。正俯视在地基内绘制两道边线。更换素材时保留四边暗色留白，避免缩小后的图格互相串色。两张 4×4 图集均为 1254×1254，按宽高四等分后每边内收 3 像素。失钟镇每格 512×512，每边内收 4 像素。

[营地全景](building-roofs-overview.png) · [相邻住宅](building-roofs-housing.png) · [失钟镇](building-roofs-doom.png)

## 生成提示词

前两张图集的完整提示词由以下公共段落和各自的四行描述、末句依次拼接。

```text
Create a SINGLE SQUARE 4x4 game texture atlas, 16 different square building roofs for a post-apocalyptic industrial settlement RTS, exactly FOUR COLUMNS by FOUR ROWS. ORTHOGRAPHIC MAP VIEW, camera strictly overhead straight down at 90 degrees like satellite photography, showing ONLY ROOF PLANS, absolutely no visible side walls, no perspective and no isometric diamonds. Every roof aligned horizontally and vertically with image edges. Equal SQUARE tiles, equal spacing, absolutely regular 4 by 4 grid. No space around outer grid. Each tile shows one distinct building filling 93% of its square on a dark charcoal paved square slab with narrow plain dark charcoal margins, all the way to its four edges. No text, numbers, labels, interface or frames. Hand-painted realistic high quality detailed game art, weathered warm materials, beautiful rust, directional light from upper left. Strong contrast, broad bold simple color shapes to read at small size. No people. The 16 different roofs must follow this order:
```

### [住宅、采集和商业](../../assets/buildings/settlement-top.png)

```text
Row 1 left to right: A tan canvas A-frame tent stretched with ropes and center seam; a terracotta red ridged tiled cottage roof with small chimney; a blue slate hip roof of a stone house with chimney; a grand fortified headquarters with olive green metal roof around a raised central copper octagonal command cupola with brass trim.
Row 2: a hunter's log cabin dark brown shingle roof with an antler rack; a blue corrugated pump house with blue circular water tanks and connecting pipes; a farm with red barn roof, hay bales and silo; an advanced farm greenhouse of green glass with golden grain and silver crossbars.
Row 3: a sawmill, stacked yellow logs and circular metal saw; grey quarry with big light rocks, wooden crane and cart; an advanced quarry with yellow crane and industrial steel conveyor filled with black rocks; oil well with black and orange pumpjack flanked by two black oil tanks.
Row 4: a large warehouse with long parallel dull turquoise metal roof ridges and packing crates; market plaza of bright red and ivory striped canvas awnings; lavish bank with cream stone roof, golden central dome and colonnades; military barracks with two parallel army-green corrugated long roofs, red banners and central parade yard.
Strictly rectangular orthogonal shapes, no tilt, 16 equally sized square tiles, full bleed.
```

### [工业、奇观与防御](../../assets/buildings/industry-top.png)

```text
Row 1 left to right: wood workshop with warm timber planks, carpentry bench and tools, large brass gear; stone workshop with pale grey stone blocks, thick chisel and iron hammer; steel foundry with big round glowing orange crucible of liquid hot steel, pipes and steel ingots; advanced engineering center with teal industrial roof, bright turquoise glass skylights and massive steel gears.
Row 2: coal power station roof with two red white circular smoke stacks and hot brass pipes; a small electrical relay with copper coils, neon cyan insulators and radial cables; round bronze telescope on an open timber lookout deck with handrails; white radar dish antenna on a dark octagonal military platform with small green lights.
Row 3: a gorgeous Victorian glass crystal palace made of ornate turquoise glasshouse domes and gold ribs; monumental military academy of dark red tiled roofs, golden laurel wreath and crossed swords; grand victory memorial of pale stone steps and central golden five-pointed star with bronze wings; one ornate horizontally oriented brass zeppelin seen straight from above, blue solar panels along its long back, moored over dark landing platform.
Row 4: futuristic Atlas matter converter with giant circular blue glowing energy vortex and concentric brass pipes; a blue solar panel array on timber deck; an advanced dark navy solar array on shiny steel deck; giant wooden crossbow ballista on round fortified wooden platform.
Strictly rectangular orthogonal shapes, no tilt, 16 equally sized square tiles, full bleed.
```

### [失钟镇](../../assets/buildings/doom-town-top.png)

```text
Create a SINGLE LANDSCAPE 3:2 game texture atlas, 6 different square building roofs for a zombie-infested abandoned town in a post-apocalyptic survival RTS. Exactly THREE COLUMNS by TWO ROWS. ORTHOGRAPHIC MAP VIEW, camera strictly overhead straight down at 90 degrees like satellite photography, showing ONLY ROOF PLANS, absolutely no visible side walls, no perspective and no isometric diamonds. Every roof aligned horizontally and vertically with image edges. Six equal SQUARE tiles, absolutely regular 3 by 2 grid. No space around outer grid. Each tile shows one distinct building filling 93% of its square on a dark charcoal paved square slab with narrow plain dark charcoal margins, all the way to its four edges. No text, numbers, labels, interface or frames. Hand-painted realistic high quality detailed game art, weathered, beautiful rust, directional light from upper left. Desaturated grey-green and violet-black palette with distinctive violet vines, purple bioluminescent fungal growths in the cracks to mark infected faction. Strong contrast, broad bold simple color shapes to read at small size. No people. The 6 different roofs must follow this order:
Top row, left to right: 1) ruined dark brown shingle house roof with large hole, chimney and broken beams; 2) abandoned shop seen overhead with badly torn faded red and ivory striped awning and crates; 3) rusty round corroded steel water tank on square wooden platform.
Bottom row, left to right: 1) derelict industrial factory with broken skylights and rusted smoke stacks; 2) grand abandoned town hall with tarnished green copper dome on square grey stone roof and shattered stairway; 3) ruined quarantine infirmary, dirty ivory concrete roof with a huge dark teal medical plus sign at center and vents.
Strictly rectangular orthogonal shapes, no tilt, six equally sized square tiles, full bleed.
```
