# 战斗单位图集与生成记录

[补帧实机视频](unit-motion.mp4) · [半速对照](unit-motion-compare.mp4) · [过渡帧图集](../../assets/units/combat-motion.png) · [补帧提示词和播放顺序](unit-motion-prompts.md)

[初版八方向实机视频](unit-eight.mp4) · [移动](unit-eight-move.png) · [齐射](unit-eight-volley.png) · [倒地](unit-eight-fallen.png) · [基础图集](../../assets/units/combat-eight.png) · [动作映射](../../src/Presentation/UnitArt.cs) · [八方向补绘提示词](unit-eight-prompts.md)

使用内置 ImageGen，以各组所列的原画顺序为参考，先生成八帧动作，再以上一步的动作图为参考补受击和倒地帧。各组均请求透明背景。以下为实际提示词，服装细节以图集为准。

早期四向版留档可查看[图集](../../assets/units/combat.png)、[往返录像](unit-battle.mp4)、[向上](unit-art-up.png)、[向下](unit-art-down.png)、[等距实机](unit-art-isometric.png)和[正俯视实机](unit-art-topdown.png)。

## 图集约定

- 过渡帧图集为 4608 × 2944，36 列 × 23 行，沿用原脚底锚点。每个朝向取四格补间插在原有四个步姿之间。第 35 列专供火箭兵出拳。下文的列号均指基础图集。
- 6656 × 2944 RGBA，52 列 × 23 行，每格 128 × 128，脚底锚点 (64, 116)。按透明间隔分格，紧邻轮廓按透明度分割，去除多余边缘，统一站姿高度约 98 像素，倒地帧按宽度缩放。导入时生成 mipmap。
- 行列从零计数。侧面第 0–1 列待机，2–5 列移动，6–7 列蓄势与出击，8–10 列受击、跌倒与倒地。第 11 列供火箭兵贴身出拳使用，行 0–4 依次为下、上、右下、右上、右。
- 向下、向上、右下、右上四组从第 12、17、22、27 列开始，每组含停步和四帧移动。对应的战斗动作从第 32、37、42、47 列开始，每组含蓄势、出击、受击、跌倒和落地。左、左上、左下镜像相应的右向动作。
- 等距与正俯视共用贴图。行尸、跑尸、高管和胖子以实体 ID 对 3 取余选行，不影响数值或随机序列。

## 上下移动与停步

内置 ImageGen 以同组八帧原图为参照，透明背景。下列模板按顺序拼接。最后一组把第一段的 `portrait`、`6 evenly`、`30 individual` 换为 `landscape`、`4 evenly`、`20 individual`。逐个角色在中间插入一对行描述，行号 n 从 1 开始，m 为下一行号。每组用表中相应的步态替换末段的 `{gait}`。

```text
Draw the missing vertical walk cycles for this original hand-painted RTS sprite sheet. Use the supplied sheet ONLY for character identity, colors, silhouette, proportions and art style. Completely new poses looking straight at the camera or directly away. No side views. Transparent RGBA sprite sheet, portrait, exactly FIVE columns and 6 evenly spaced horizontal rows (30 individual full figures). Slightly elevated RPG perspective from above, including tops of heads. No horizon. A strict uniform contact sheet of full-body miniatures, one per invisible cell, padding on all sides, large empty transparent gaps between rows, never crop or touch. No floor, no shadows, no guides, lines, text, effects or extra objects.
Row {n}: {character} FRONT VIEW, face visible walking straight toward viewer, DOWN screen.
Row {m}: same {character} BACK VIEW, rear of head visible, walking directly AWAY from viewer UP screen, no face.
In each row repeat this same character exactly five times at identical angle and size. {gait} Column 1 standing ready, feet level apart. Column 2 left boot steps far forward, opposite arm swings. Column 3 passing, right knee lifts bent and torso rises. Column 4 right boot steps far forward, arms reverse. Column 5 passing, left knee lifts bent. Make left and right steps clearly distinct. Give shoulders and arms believable counter-rotation. Maintain same hands on weapons and keep each figure centered. Alternating rows of 5 front views, 5 back views.
```

| 图集行 | character（按序） | gait |
| --- | --- | --- |
| 0–2 | female ranger with yellow scarf, ponytail and recurve bow<br>female soldier cobalt helmet and short rifle<br>hooded female sniper long scoped rifle | Brisk purposeful march with weapons in hand. |
| 3–5 | male flamethrower trooper orange tanks on back<br>female rocketeer white shoulder launcher red bandanna<br>yellow two-legged battle mech with twin side cannons, no pilot | Heavy forceful marching steps. |
| 6–8 | hunched old man in worn worker shirt<br>stooped florist woman with grey apron and headscarf<br>slouching commuter man in tan long coat | Slow limp, loose swinging arms. |
| 9–11 | red jacket female runner with white stripe<br>athletic male sprinter in white singlet red sash<br>red ponytail woman mechanic dark blue jumpsuit | Aggressive full sprint, long powerful stride. |
| 12–14 | old silver-haired executive purple suit yellow tie<br>woman banker ivory suit dark hair bun<br>balding hotel manager green tails gold vest | Fast running with reaching claws. |
| 15–17 | obese bald cook ochre apron<br>obese docker orange cap blue overalls<br>obese blonde woman trucker in red plaid | Heavy lumbering stagger with swinging fists. |
| 18–20 | crouched dark-haired leaping zombie long black claws<br>gaunt zombie spitter with bright yellow-green acid glands<br>massive white mohawk mutant man, gauntlets | Athletic forward loping gait. |
| 21–22 | red-eared behemoth stalks on knuckles with long arms<br>armoured pale stone shoulder giant with huge asymmetric fist | Heavy sweeping stride. |

每个角色先正面后背面，各保留一个停步姿势和四个步帧。打包时对第 6、7、15–20 行和第 21 行正面重复同侧跨步的后半周期做水平翻转。巨人的石臂、通勤族的挎包和守军武器均保留原方向。

## 前八帧的通用提示词

每组在通用段之后附加下方对应段落。最后一组将开头的 `5:2`、`3 horizontal rows`、`24 separate` 分别替换为 `3:1`、`2 horizontal rows`、`16 separate`。

```text
Create a real 2D RTS sprite animation atlas on a fully transparent background, wide landscape 5:2. Exact grid of 3 horizontal rows by EIGHT columns, 24 separate whole-body illustrated game sprites. Each row corresponds to the matching reference image in order; use the character ONLY, redraw them in the game's elevated 3/4 perspective like the small action figure in the lower right of each reference. All facing RIGHT and slightly toward viewer, see tops of heads. Beautiful highly readable hand-painted semi-realistic miniature game art. Strong outlined silhouette, rich contrast, slightly oversized heads, limbs and equipment for clarity. Preserve design, costume and colors. No portraits, text, labels, numbers, grid lines, backgrounds, floor, shadows or props.
Every row has the same eight sequential distinct poses left to right, evenly spaced in eight equal square slots:
1 resting ready, feet apart
2 idle shifted weight
3 walking with near leg stretched FORWARD
4 passing pose, back heel lifted and knee up
5 opposite stride near leg far BACK, other leg forward
6 opposite passing pose
7 attack anticipation
8 fully extended attack in action to right.
Each sprite full length and identical scale, pivot centered over feet. Include transparent padding on every side of each sprite; never touch or overlap. Keep wide blank horizontal gutters separating rows. Absolutely no cropping. Repeat each character EIGHT times.
```

### 第 0–2 行　兵营

[ranger](ranger-v1.png) · [soldier](soldier-v1.png) · [sniper](sniper-v1.png)

```text
top row: female archer, black ponytail, bright yellow scarf, tall recurve bow. Attack = draw bowstring, release arrow.
Middle row: female rifle soldier, copper bob, cobalt helmet white stripe, short rifle. Attack = shoulder rifle then fire with a tiny flash.
Bottom row: female sniper with sage green hood, long scoped rifle. Attack = crouch then aim her rifle and fire.
```

### 第 3–5 行　工程中心远程单位

[flamethrower](flamethrower-v1.png) · [rocketeer](rocketeer-v1.png) · [heavy-mech](heavy-mech-v1.png)

```text
top: red firefighter male flamer twin orange canisters, hose nozzle. Attack = level nozzle then fire with a short pilot flame.
Middle: black female rocketeer, red hair band, ivory white launcher with brick red rim. Attack = shoulder launcher then fire.
Bottom: compact yellow and blue bipedal industrial walker mech with two side cannons, closed cockpit, NO pilot visible. Attack = brace then both cannons firing.
```

### 第 6–8 行　行尸

[zombie-walker](zombie-walker-v1.png) · [zombie-walker-florist](zombie-walker-florist-v1.png) · [zombie-walker-commuter](zombie-walker-commuter-v1.png)

```text
Three different slow shuffling gaunt walker zombies, hunched with sloped shoulders, pale blank eyes and black veins. Attack = raise both hands then lunge and grab.
Top: old man dusty blue worker shirt and brown pants. Middle: old florist woman muted green headscarf plum floral dress, gray apron. Bottom: black haired man long tan trench coat and little brown satchel.
```

### 第 9–11 行　跑尸

[zombie-runner](zombie-runner-v1.png) · [zombie-runner-sprinter](zombie-runner-sprinter-v1.png) · [zombie-runner-mechanic](zombie-runner-mechanic-v1.png)

```text
Three different sprinting runner zombies, aggressive, low forward lean, pale lifeless white eyes and black veins. Exaggerated alternating running strides. Attack = wind up and rake forward with their claws.
Top: short dark haired female in red jacket with wide white stripe, black pants. Middle: dark skinned male sprinter white singlet with diagonal red sash, black shorts. Bottom: red ponytail woman in navy mechanic coveralls with brick red shoulders.
```

### 第 12–14 行　高管

[zombie-executive](zombie-executive-v1.png) · [zombie-executive-banker](zombie-executive-banker-v1.png) · [zombie-executive-hotelier](zombie-executive-hotelier-v1.png)

```text
Three different sinister executive zombies, squared broad formal suit shoulders, long legs, white dead eyes, dark veins. Fast striding, clawed hands. Attack = twist and reach then long claw lunge.
Top: old silver haired male with glasses in dark purple suit, golden tie. Middle: black bun female banker ivory white suit, gold scarf. Bottom: balding moustache hotel manager green tailcoat, gold waistcoat.
```

### 第 15–17 行　胖子

[zombie-fatty](zombie-fatty-v1.png) · [zombie-fatty-dockworker](zombie-fatty-dockworker-v1.png) · [zombie-fatty-trucker](zombie-fatty-trucker-v1.png)

```text
Three different hulking heavy fat zombies with white dead eyes, tiny head sunk between shoulders, huge round belly and giant fists. Heavy stomping strides. Attack = raise fist then slam fist down hard.
Top: bald cook brown shirt, ochre yellow apron. Middle: ginger bearded dockworker orange knit cap blue white striped sleeves, navy denim overalls. Bottom: blond female trucker with twin braids and red black check shirt and cream undershirt.
```

### 第 18–20 行　跃尸、酸液感染者和近战变种人

[zombie-leaper](zombie-leaper-v1.png) · [zombie-acid-spitter](zombie-acid-spitter-v1.png) · [mutant](mutant-v1.png)

```text
Top: agile female leaping zombie short black hair, dark indigo climbing clothes, white shoulder blades, long black claws. Low running poses. Attack = crouch then leap with knees tucked and claws extended.
Middle: gaunt male spitting zombie in ripped brown tank, olive pants, three large vivid chartreuse acid sacs on throat and shoulders. Attack = arch neck back then spit one green orb.
Bottom: massive white mohawk male mutant brawler dark pants, crossed straps and green steel gauntlets. Attack = twist then huge swinging punch.
```

### 第 21–22 行　巨兽与巨人

[zombie-behemoth](zombie-behemoth-v1.png) · [zombie-giant](zombie-giant-v1.png)

```text
Top: powerful ape-like lean infected behemoth, huge rusty red ears and very long arms, dark skin and tawny ridges on back. Walks on knuckles. Attack = rear up then sweep with claw.
Bottom: enormous upright male giant with pale grey layered stone bone plates on shoulders, oversized right stone fist, orange braces and brown pants. Attack = lift giant arm then sweep fist low.
```

## 受击与倒地

除第 3–5 行和第 21–22 行外均采用下列提示词。

```text
Draw a new game sprite sheet matching this supplied animation sheet. Retain exactly the same 3 rows of 3 characters in their original top-to-bottom order, costumes, colors, weapons, proportions and relative sizes. This time show ONLY 3 distinct action frames per character. 3 columns by 3 rows square, 9 sprites. Fully transparent, clean blank gutters between columns and rows with plenty of margin. Full length each figure. All still face RIGHT. Highly detailed handpainted semi-realistic miniature elevated game view, exactly like reference.
Column one: flinch backward after being hit, head recoils, knees buckle, off balance, both feet planted.
Column two: falling backward toward the left, hips on ground, shoulders halfway down and feet to right.
Column three: completely collapsed lying horizontally motionless on ground, head on left boots on right.
These are the new missing frames for the input animations. Keep characters at equal scale. No idle, walking or running poses. No blood, gore, stains, effects, ground, shadows, layout lines, text or numbers. No overlapping or touching figures, generous transparent margins.
```

### 第 3–5 行，含火箭兵近战帧

```text
Draw a new game sprite sheet matching this supplied animation sheet. Retain exactly the same 3 rows of 3 characters in their original top-to-bottom order, costumes, colors, weapons, proportions and relative sizes. This time show ONLY 4 distinct action frames per character. 4 columns by 3 rows landscape, 12 sprites. Fully transparent, clean blank gutters between columns and rows with plenty of margin. Full length each figure. All still face RIGHT. Highly detailed handpainted semi-realistic miniature elevated game view, exactly like reference.
Column one: flinch backward after being hit, head recoils, knees buckle, off balance, both feet planted.
Column two: falling backward toward the left, hips on ground, shoulders halfway down and feet to right.
Column three: completely collapsed lying horizontally motionless on ground, head on left boots on right. Bottom row is a closed cockpit machine. Show its legs buckling and wrecked chassis tipped over for its collapse. Add fourth column: top flamethrower man aims nozzle forward; middle female rocketeer with the launcher slung on her back lunges to right to throw a big bare-hand punch with her steel knuckle gloves, arm fully extended, no muzzle flash; bottom walker firing both cannons.
These are the new missing frames for the input animations. Keep characters at equal scale. No idle, walking or running poses. No blood, gore, stains, effects, ground, shadows, layout lines, text or numbers. No overlapping or touching figures, generous transparent margins.
```

本组另做透明边缘清理。

```text
Remove the entire white/grey background and all drop shadows around each sprite. Keep every one of the 12 separate sprites in this exact 4 column, 3 row layout intact, with clean transparent alpha channel in every gap, and fully transparent canvas. No new elements, no checkerboard. This is a sprite sheet PNG for use directly in a video game. Keep the same full framing, poses, colors and identities.
```

### 第 21–22 行

```text
Draw a new game sprite sheet matching this supplied animation sheet. Retain exactly the same 2 rows of 2 characters in their original top-to-bottom order, costumes, colors, weapons, proportions and relative sizes. This time show ONLY 3 distinct action frames per character. 3 columns by 2 rows landscape, 6 sprites. Fully transparent, clean blank gutters between columns and rows with plenty of margin. Full length each figure. All still face RIGHT. Highly detailed handpainted semi-realistic miniature elevated game view, exactly like reference.
Column one: flinch backward after being hit, head recoils, knees buckle, off balance, both feet planted.
Column two: falling backward toward the left, hips on ground, shoulders halfway down and feet to right.
Column three: completely collapsed lying horizontally motionless on ground, head on left boots on right.
These are the new missing frames for the input animations. Keep characters at equal scale. No idle, walking or running poses. No blood, gore, stains, effects, ground, shadows, layout lines, text or numbers. No overlapping or touching figures, generous transparent margins.
```
