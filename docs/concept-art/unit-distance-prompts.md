# 战斗单位按距离迈步

[常规五波防守](five-distance.mp4) · [半速对照](five-distance-compare.mp4) · [八向行军与交战](unit-distance.mp4) · [跨步图集](../../assets/units/combat-stride.png) · [动作索引](../../src/Presentation/UnitArt.cs)

## 跨步姿势

使用内置 ImageGen。沿用[补帧时的 23 张参考图](unit-motion-prompts.md)，每张展示一套外观的五个视角。按基础图集行号两套一组，最后一组是巨人。每套绘制两张跨步，前脚向前探，后脚蹬地。图集每行一套外观，右、下、上、右下、右上各占两列，左侧三向共用镜像。230 格均为 128 × 128，打包时按透明留白拆分，参照原图校准明暗、胸部位置和脚底基线。

正常行进、冲锋用 22、22、2、12、3、13、23、23、4、14、5、15，游荡用 2、12、3、13、4、14、5、15。每项占相同的地面距离。22 与 23 是新画的最大跨步，各占整轮的 1/6，原来的 2 与 4 保留在落脚时。每轮左右各迈一步，[游荡](zombie-ground-compare.mp4)每轮为 0.64 格乘以体型缩放，其他移动按下表设定，换装不影响步长。

| 单位 | 每轮距离（格） |
| --- | ---: |
| 行尸 | 0.85 |
| 跑尸、高管、酸液感染者 | 1.4 |
| 士兵、狙击手、喷火兵、火箭兵 | 1.5 |
| 胖子 | 1.6 |
| 游侠、重型机甲 | 2.0 |
| 跃尸 | 2.4 |
| 巨人 | 2.5 |
| 变种人、巨兽 | 2.8 |

## 实际提示词

### 第 0、1 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: yellow scarf ranger jogging, bow carried upright from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: blue helmet soldier running with rifle at low ready from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.0
```

### 第 2、3 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: hooded sniper carrying the scoped rifle low from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: heavy orange fuel-tank flamer marching from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.1
```

### 第 4、5 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: female rocket trooper holding launcher from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: yellow twin cannon mech taking a heavy articulated piston step from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.2
```

### 第 6、7 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: grey ragged elderly infected shuffling with a long dragging footstep from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: grey apron infected florist lurching in a long shuffling step from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.3
```

### 第 8、9 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: tan coat and bag infected commuter taking long shambling step from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: red jersey infected runner sprinting in a powerful long leap from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 10、11 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: white athletic vest infected man sprinting in a powerful long leap from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: red-haired mechanic infected woman in dark overalls sprinting in a powerful long leap from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 12、13 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: purple suit silver haired executive sprinting from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: white suit executive sprinting from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 14、15 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: dark green suit bald executive taking long running steps from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: very bulky bald infected man with tan apron from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 16、17 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: burly sailor in blue dungarees and red cap from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: massive blonde plaid shirt infected with exposed belly from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 18、19 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: dark-haired hunched leaper running low with long arms from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: green sac acid spitter taking long strides from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 20、21 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 4 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: white-haired mutant running with massive metal fists from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. Column 3: hulking dark behemoth in an ape-like bounding stride, front limbs supporting body from reference 2 with LEFT leg far forward. Column 4: same second character in same direction with RIGHT leg far forward, reverse the visible leading leg and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 22 行

```text
Use case: identity-preserve. Draw a new transparent game sprite sheet of MAXIMUM extended stride key poses for a small isometric RTS. Match the exact character, gear, colors, body proportions and miniature painterly rendering of each reference. Use its five view directions in precisely the same row order. Keep the torso height, head and held gear consistent. No attacks. Every pose depicts the legs FAR APART in the travel direction: front heel reaching forward, rear leg stretched behind pushing off toe, daylight between legs, opposing shoulder swing, natural slight forward lean. Avoid short steps, crossed knees or standing.
Exactly FIVE rows and 2 equal columns with empty transparent gutters around EVERY figure. No overlap or cropped figures. Same scale per row. Column 1: giant with massive pale armored right arm lumbering in a long purposeful stride from reference 1 with LEFT leg far forward. Column 2: same character in same direction but RIGHT leg far forward, reverse leading foot and arm swing. 
Row 1 faces directly RIGHT, profile with long wide stride. Row 2 runs directly TOWARDS the viewer with one foot forward and opposite heel kicked back. Row 3 directly AWAY, backs visible, show trailing sole. Row 4 runs diagonally DOWN-RIGHT towards viewer, front three-quarter. Row 5 runs diagonally UP-RIGHT away, back three-quarter. Maintain those directions consistently within each row. True transparent RGBA cutouts, portrait sheet. No gridlines, background, lettering, ground, effects, shadows or additional objects.
```

### 第 18、19 行透明背景修正

```text
Background extraction. Return the exact same transparent sprite sheet unchanged, removing ALL background only. Preserve each figure's silhouette, all poses, row and column spacing, camera and crisp edges exactly as in the provided sheet. Make the background completely clear zero alpha, true RGBA, no cast shadows, no background color, no other edits.
```
