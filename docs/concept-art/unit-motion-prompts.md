# 战斗单位移动和攻击补帧

[实机录像](unit-motion.mp4) · [半速对照](unit-motion-compare.mp4) · [基础帧](../../assets/units/combat-eight.png) · [过渡帧](../../assets/units/combat-motion.png) · [动作索引](../../src/Presentation/UnitArt.cs)

## 资源与时序

使用内置 ImageGen。按基础图集行号分成 23 张参考图，每张按右、下、上、右下、右上排列五行。每行依次为停步、四帧步态、瞄准或蓄力、命中。每套外观单独补绘七列，前三个左向视图沿用对应右向镜像。火箭兵出拳另用原有五个方向的出拳帧作参考。

打包时按透明间隔拆分，脚底对齐到格内 (64, 116)，将同一方向的明暗与原帧匹配。对每四张行走补帧，按缩小后的轮廓和亮度差选取与前后关键帧最接近的排列，优先比较腿部。限制躯干横向偏移，保留抬腿、踏地和攻击中的重心变化。

- 补帧图集每格 128 × 128，共 36 列、23 行，820 格有效。每组从第 0、7、14、21、28 列开始，前四格为步态补间，后三格为起手、跟随和收势。第 35 列第 0 至 14 行是火箭兵的近战过渡，每组占三行。列号和行号从零计。
- 步态按动作编号 2、12、3、13、4、14、5、15 循环。原有八方向移动、攻击与倒地见[第一版制作记录](unit-eight-prompts.md)。
- 常规攻击为 16、6、7、17、18，火箭兵出拳为 19、11、20、21。瞬发攻击从出击开始，连续攻击根据剩余冷却起手。每个逻辑步最多显示一个姿势，高攻速时缩短准备和收招。

## 实际提示词

相同提示词的多套外观分别使用各自参考图。

### 游侠 · 第 0 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: agile ranger jogging with bow, yellow scarf flowing; raise bow, follow through release with string hand by cheek, relax bow.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 士兵 · 第 1 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: soldier jogging with rifle held close; shoulder rifle, short kick to shoulder, ease rifle down.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 狙击手 · 第 2 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: hooded sniper moving with scoped rifle; sink into firing stance, absorb recoil, start rising with rifle.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 喷火兵 · 第 3 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: heavy flamer trudging with fuel cylinders; lift nozzle, brace under pressure, lower nozzle.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 火箭兵 · 第 4 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: rocket trooper jogging with launcher; hoist onto shoulder, absorb strong recoil, lower slightly.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 机甲 · 第 5 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: yellow twin-cannon mech marching with articulating piston knees; swivel cannons up, kick back in suspension, settle.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 行尸 · 第 6、7、8 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: slow shambling walker; curl claws back, follow through after raking forward, retract arm to hunched rest.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 跑尸 · 第 9、10、11 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: infected runner in fast sprint; curl claws back, follow through after raking forward, retract arm to hunched rest.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 高管 · 第 12、13、14 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: suited infected executive with stiff hurried stride; curl claws back, follow through after raking forward, retract arm to hunched rest.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 胖子 · 第 15、16、17 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: corpulent infected with heavy waddling stride; curl claws back, follow through after raking forward, retract arm to hunched rest.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 跃尸 · 第 18 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: vaulting infected sprinting; coil to spring, arms reach forward after claw strike, draw arms back in landing.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 喷酸者 · 第 19 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: acid spitter loping; draw neck back to gather, snap neck forward after spit, pull head back.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 变种人 · 第 20 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: mutant bruiser running; roll shoulder back, drive fist across body in follow-through, return to guard.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 巨兽 · 第 21 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: armored behemoth lumbering; twist for a sweep, follow through low, begin to recover.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 巨人 · 第 22 行

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 strict RIGHT PROFILE, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: giant with one massive armored arm striding; wind up heavy arm, follow through downward, start lifting back up.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. Every sprite completely visible with no overlaps. Output landscape.
```

### 机甲视角修订，采用此版

```text
Use case: identity-preserve. New animation inbetweens for an original RTS character. Keep EXACT layout of the supplied sheet: seven columns by five rows, 35 separate full body sprites. Same character, painterly detail, lighting, outfit, gear, head size, colors, perspective. Draw new poses, never include old frames, labels, ground, grids, halos, lines or shadows. True transparent RGBA background, clean empty gutters all around, equal column spacing, generous gap between rows. Keep same scale, same baseline per row. Each row faces just ONE direction: row 1 slightly turned toward the viewer facing RIGHT with yellow front canopy and twin stubby forearms both visible, the EXACT high angle of the reference row 1, row 2 FRONT moving toward us, row 3 BACK moving away, row 4 three-quarter front toward lower RIGHT, row 5 three-quarter rear toward upper RIGHT.
Subject and motions: yellow twin-cannon mech marching with articulating piston knees; slightly lift forearms with knees flexed, then compress lower under recoil, then return to neutral guard, NEVER point cannons at sky.
Columns 1-4 are four NEW distinct gait inbetweens: left foot loading with knees bent, right knee passing forward and heel rising, right foot taking weight with knees bent, left knee passing forward. Alternate the supporting foot, swing opposite arm. Columns 5-7 show ONLY the three successive stationary attack transition poses described after the semicolon (anticipation, follow through, recovery). Plant feet in a stable wide stance. No flashes, projectiles, smoke, blood or FX. For all rows always keep the same high camera angle as reference and same shortening of cylindrical arms. Keep the armor compact. Arms always down while walking. Every sprite completely visible with no overlaps. Output landscape.
```

### 火箭兵近战

```text
Use case: identity-preserve. Transparent RGBA game sprite sheet with EXACTLY 3 columns and 5 rows, portrait aspect. Match the original dark skinned female rocket trooper in the reference, with the launcher slung on her back, red headband, white shoulder plates, armored boots. Same painterly miniature high angle view. Make supplemental hand-to-hand animation frames ONLY. No firing, no text, no FX, no shadow or background. Every one of the 15 full-body figures separated by wide clear gutters, aligned feet in each row. Row one faces right profile; row two front facing us; row three back facing away; row four front three-quarter facing lower right; row five rear three-quarter facing upper right. Maintain same angle through all three columns. Left column draws the fist back beside cheek for a punch, weight on back foot. Middle column punching follow-through, weight forward, fist about halfway retracted with bent elbow. Right column relaxes into stable fighting guard, knees bent, both fists beside chest. Preserve her identity and scale.
```

### 火箭兵近战清理底色

```text
Background extraction. Return the exact same transparent sprite sheet unchanged, removing ALL background only. Preserve each figure's silhouette, all poses, row and column spacing, camera and crisp edges exactly as in the provided sheet. Make the background completely clear zero alpha, true RGBA, no cast shadows, no background color, no other edits.
```
