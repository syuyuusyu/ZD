# 八方向动作图集的制作记录

[回到单位美术索引](unit-sprite-prompts.md) · [游戏使用的图集](../../assets/units/combat-eight.png)

使用内置 ImageGen，以[正背面移动原图](unit-sprite-prompts.md#上下移动与停步)为参考。每组取同一批角色分别制作斜向移动、纵向战斗及斜向战斗。前三列战斗动作依次为准备、出击、受击，后两列为跌倒、落地。重装组多一列，取火箭兵的徒手攻击。下文保留生成时所用的提示词。排版时按透明间隙分格，统一脚底锚点，清理巨兽与巨人的底色残留。兵营及重装组的正背面瞄准与开火帧使用文末的补绘。

## ranger / soldier / sniper

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: female ranger with yellow scarf, ponytail and recurve bow.
Rows 3 and 4: female soldier cobalt helmet and short rifle.
Rows 5 and 6: hooded female sniper long scoped rifle.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Brisk purposeful march with weapons in hand.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: female ranger with yellow scarf, ponytail and recurve bow. Attack: draw bowstring.
Rows 3 and 4: female soldier cobalt helmet and short rifle. Attack: raise rifle.
Rows 5 and 6: hooded female sniper long scoped rifle. Attack: crouch and aim sniper rifle.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: female ranger with yellow scarf, ponytail and recurve bow. Attack: draw bowstring.
Rows 3 and 4: female soldier cobalt helmet and short rifle. Attack: raise rifle.
Rows 5 and 6: hooded female sniper long scoped rifle. Attack: crouch and aim sniper rifle.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## flamethrower / rocketeer / heavy-mech

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: male flamethrower trooper orange tanks on back.
Rows 3 and 4: female rocketeer white shoulder launcher red bandanna.
Rows 5 and 6: yellow two-legged battle mech with twin side cannons, no pilot.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Heavy forceful marching steps.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 6 equal columns by 6 horizontal rows, exactly 36 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: male flamethrower trooper orange tanks on back. Attack: aim nozzle, orange flame jet.
Rows 3 and 4: female rocketeer white shoulder launcher red bandanna. Attack: aim white rocket launcher, fire rocket.
Rows 5 and 6: yellow two-legged battle mech with twin side cannons, no pilot. Attack: brace and fire both cannon barrels.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5. Column 6: rocketeer rows only, throw bare handed punch in facing direction, white launcher stowed. Other rows extra attack. Mech collapses into wreck in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 6 equal columns by 6 horizontal rows, exactly 36 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: male flamethrower trooper orange tanks on back. Attack: aim nozzle, orange flame jet.
Rows 3 and 4: female rocketeer white shoulder launcher red bandanna. Attack: aim white rocket launcher, fire rocket.
Rows 5 and 6: yellow two-legged battle mech with twin side cannons, no pilot. Attack: brace and fire both cannon barrels.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5. Column 6: rocketeer rows only, throw bare handed punch in facing direction, white launcher stowed. Other rows extra attack. Mech collapses into wreck in column 5.
```

## zombie-walker / zombie-walker-florist / zombie-walker-commuter

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: hunched old man in worn worker shirt.
Rows 3 and 4: stooped florist woman with grey apron and headscarf.
Rows 5 and 6: slouching commuter man in tan long coat.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Slow limp, loose swinging arms.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: hunched old man in worn worker shirt. Attack: wind up then lunge with both hands.
Rows 3 and 4: stooped florist woman with grey apron and headscarf. Attack: wind up then lunge with both hands.
Rows 5 and 6: slouching commuter man in tan long coat. Attack: wind up then lunge with both hands.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: hunched old man in worn worker shirt. Attack: wind up then lunge with both hands.
Rows 3 and 4: stooped florist woman with grey apron and headscarf. Attack: wind up then lunge with both hands.
Rows 5 and 6: slouching commuter man in tan long coat. Attack: wind up then lunge with both hands.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## zombie-runner / zombie-runner-sprinter / zombie-runner-mechanic

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: red jacket female runner with white stripe.
Rows 3 and 4: athletic male sprinter in white singlet red sash.
Rows 5 and 6: red ponytail woman mechanic dark blue jumpsuit.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Aggressive full sprint, long powerful stride.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: red jacket female runner with white stripe. Attack: wind up then lunge with both hands.
Rows 3 and 4: athletic male sprinter in white singlet red sash. Attack: wind up then lunge with both hands.
Rows 5 and 6: red ponytail woman mechanic dark blue jumpsuit. Attack: wind up then lunge with both hands.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: red jacket female runner with white stripe. Attack: wind up then lunge with both hands.
Rows 3 and 4: athletic male sprinter in white singlet red sash. Attack: wind up then lunge with both hands.
Rows 5 and 6: red ponytail woman mechanic dark blue jumpsuit. Attack: wind up then lunge with both hands.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## zombie-executive / zombie-executive-banker / zombie-executive-hotelier

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: old silver-haired executive purple suit yellow tie.
Rows 3 and 4: woman banker ivory suit dark hair bun.
Rows 5 and 6: balding hotel manager green tails gold vest.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Fast running with reaching claws.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: old silver-haired executive purple suit yellow tie. Attack: wind up then lunge with both hands.
Rows 3 and 4: woman banker ivory suit dark hair bun. Attack: wind up then lunge with both hands.
Rows 5 and 6: balding hotel manager green tails gold vest. Attack: wind up then lunge with both hands.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: old silver-haired executive purple suit yellow tie. Attack: wind up then lunge with both hands.
Rows 3 and 4: woman banker ivory suit dark hair bun. Attack: wind up then lunge with both hands.
Rows 5 and 6: balding hotel manager green tails gold vest. Attack: wind up then lunge with both hands.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## zombie-fatty / zombie-fatty-dockworker / zombie-fatty-trucker

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: obese bald cook ochre apron.
Rows 3 and 4: obese docker orange cap blue overalls.
Rows 5 and 6: obese blonde woman trucker in red plaid.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Heavy lumbering stagger with swinging fists.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: obese bald cook ochre apron. Attack: wind up then lunge with both hands.
Rows 3 and 4: obese docker orange cap blue overalls. Attack: wind up then lunge with both hands.
Rows 5 and 6: obese blonde woman trucker in red plaid. Attack: wind up then lunge with both hands.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: obese bald cook ochre apron. Attack: wind up then lunge with both hands.
Rows 3 and 4: obese docker orange cap blue overalls. Attack: wind up then lunge with both hands.
Rows 5 and 6: obese blonde woman trucker in red plaid. Attack: wind up then lunge with both hands.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## zombie-leaper / zombie-acid-spitter / mutant

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: crouched dark-haired leaping zombie long black claws.
Rows 3 and 4: gaunt zombie spitter with bright yellow-green acid glands.
Rows 5 and 6: massive white mohawk mutant man, gauntlets.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Athletic forward loping gait.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: crouched dark-haired leaping zombie long black claws. Attack: crouch then leap with claws in air.
Rows 3 and 4: gaunt zombie spitter with bright yellow-green acid glands. Attack: arch torso then spit bright lime acid.
Rows 5 and 6: massive white mohawk mutant man, gauntlets. Attack: wind up then throw giant gauntlet punch.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, portrait, 5 equal columns by 6 horizontal rows, exactly 30 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: crouched dark-haired leaping zombie long black claws. Attack: crouch then leap with claws in air.
Rows 3 and 4: gaunt zombie spitter with bright yellow-green acid glands. Attack: arch torso then spit bright lime acid.
Rows 5 and 6: massive white mohawk mutant man, gauntlets. Attack: wind up then throw giant gauntlet punch.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## zombie-behemoth / zombie-giant

### 斜向移动

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, landscape, 5 equal columns by 4 horizontal rows, exactly 20 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: red-eared behemoth stalks on knuckles with long arms.
Rows 3 and 4: armoured pale stone shoulder giant with huge asymmetric fist.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Same five poses per row in order: 1 stand ready. 2 stride with LEFT foot forward, right arm forward. 3 passing, right knee up. 4 OPPOSITE stride with RIGHT foot forward, left arm forward. 5 passing, left knee up. Strong alternation, natural gait, hold equipment in same hands throughout. Heavy sweeping stride.
```

### 纵向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Retain the straight front/back directions. Replace all walking with attacks and knockdowns. View slightly from above. Exact rectangular grid, landscape, 5 equal columns by 4 horizontal rows, exactly 20 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: red-eared behemoth stalks on knuckles with long arms. Attack: sweep with huge long arm.
Rows 3 and 4: armoured pale stone shoulder giant with huge asymmetric fist. Attack: slam down giant stone fist.
Odd rows: straight DOWN screen toward viewer, directly frontal. Even rows: straight UP screen AWAY from viewer, centered BACK view, NO face. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

### 斜向攻击与倒地

```text
Make an original transparent RGBA sprite animation sheet for an isometric RTS. Use provided character sheet for exact identities and row order. Retain the painterly miniature style, outlined silhouettes, clothing, gear and scale. Redraw ALL poses. Turn all characters 45 degrees toward the RIGHT side of the image so they actually travel DIAGONALLY, see right-facing noses in front rows, backs and rightwards feet in rear rows. No straight-on figures. View slightly from above. Exact rectangular grid, landscape, 5 equal columns by 4 horizontal rows, exactly 20 full-body figures, NO overlaps or cropping. Generous transparent gutters, same spacing between EVERY row and every column, no gridlines, text, numbers, labels, background, ground, shadows, blood or extra objects.
Rows 1 and 2: red-eared behemoth stalks on knuckles with long arms. Attack: sweep with huge long arm.
Rows 3 and 4: armoured pale stone shoulder giant with huge asymmetric fist. Attack: slam down giant stone fist.
Odd rows: diagonal toward LOWER RIGHT, front three-quarter, nose points RIGHT and chest toward viewer. Even rows: diagonal toward UPPER RIGHT, REAR three-quarter, shoulders and back visible, facing AWAY and to RIGHT. Keep that direction for ENTIRE row.
Each row has this identical sequence reading left to right. Column 1 full height attack preparation. Column 2 fully extended attack in facing direction, aggressive strike, small muzzle flash if firearm. Column 3 flinch from impact, arch back arms raised. Column 4 half height collapse, knees buckle, hips fall onto ground. Column 5 lying FULLY FLAT and motionless on ground, foreshortened and seen from above, legs toward original facing direction, head away. No standing in column 5.
```

## 沿屏幕纵轴的瞄准与开火补绘

参考兵营及工程中心远程组的两张正背面移动原图。

```text
Draw a production-ready 2D RTS character sprite sheet on transparent background in the same handpainted, elevated camera angle, same costume, armor and appearance as supplied. Recompose to FOUR columns and SIX rows, portrait layout. Each of six rows shows ONE unit doing four distinct action poses. All centered inside individual invisible cells with wide transparent margins, no text or lines. All weapons fire precisely along the VERTICAL centerline of their cell. This is the camera-axis foreshortening reference. The viewpoint of the target is looking INTO the round black barrel, see a round muzzle hole aimed at the viewer. Draw barrel end-on like a circle, absolutely no sideways weapons or long side-visible barrels. No left, right, profile or diagonal views.
COLUMN 1 front view face visible aiming STRAIGHT AT CAMERA downscreen toward us. COLUMN 2 same direct front view firing DIRECTLY AT CAMERA, round warm muzzle flash in center of chest area, arm recoil. COLUMN 3 rear view back of head visible aiming AWAY from viewer toward TOP OF SCREEN. COLUMN 4 same BACK view shooting upscreen, tiny orange flash emerging just above shoulder. All bodies centered with legs braced. No floor, shadows, smoke, background, guides, overhead symbols or labels.
Row 1 yellow scarf female archer, drawing bowstring then releasing towards viewer, no flash. 
Row 2 female blue helmet soldier, short rifle.
Row 3 hooded woman sniper, long rifle.
Row 4 red firefighter with twin oxygen tanks aiming flamethrower nozzle and projecting a small fiery cone.
Row 5 woman rocket trooper white bazooka red barrel rim.
Row 6 yellow bipedal industrial mech, closed cockpit, two side cannons.
```

## 胖子斜向动作清底

以本组斜向攻击与倒地原图为参考。

```text
Remove all the white background and all the shadows from this game sprite sheet. Actual transparent alpha zero in ALL gaps and margins. Keep the full original canvas, same exact 5 columns by 6 rows, all 30 existing individual poses of the three characters unchanged, same sizes and colors and row order. No text or grid lines or checkerboard.
```
