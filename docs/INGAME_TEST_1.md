# In-game test 1: does a generated building grow?

This test checks the core of the mod before anything else is built on it. The mod makes a simple brick test
building entirely in code (mesh, textures and material) and registers it as a zoned growable for
residential medium zones at levels 1 to 5. The test answers one question: does such a building appear,
look right, and level up?

Time needed: about 15 minutes, plus optional waiting for a level-up.

## 0. Install (the lead does this, with your OK)

1. Close the game.
2. Run `tools/deploy.sh --install`. It refuses to run while the game is open. It copies
   `Architecte.dll` and `Architecte.Core.dll` (plus the UI files, if they're built) to
   `…/Cities Skylines II/Mods/Architecte/`. For this test, `tools/deploy.sh --install --no-ui` is fine.
3. Leave the other mods as they are. If something looks odd, you can retry with the other mods
   disabled in the launcher.

## 1. Start the game and check the options

1. Start the game and wait for the main menu.
2. Open **Options → Architecte** and **tick "Register the test building"** (it is off by default).
3. **Restart the game.** The setting is read at start-up, before any city loads.
4. Open **Options → Architecte** again. **Status** should say something like *"0 design(s) registered;
   test building on; database 300 KiB."* If you already added sample designs (test 2), the design count
   is higher.
   - If the status says *FAILED*, stop here and send `Logs/Architecte.log` (see section 5).
   - The log line `[Architecte] Test building registered: 20 building prefabs in 4 zone(s)` confirms the
     test building. The numbers depend on how many residential medium zones the game has.
5. When you're done with this test, untick the setting again. It is a development check only.

## 2. Zone some land

1. Load a city you don't mind changing (or save a copy first), or start a new one. A fresh flat map is
   best.
2. Build a straight road at least 200 m long.
3. Pick **Residential Medium** zoning (the "row housing" or "medium" type; try each theme you have, EU
   and NA). Paint a strip **2 cells deep** along the road on both sides. The 2-cell depth helps, because
   the test building has a 2×2 lot.
4. Make sure there is demand for medium residential. Unpause and run at speed 3.

Architecte buildings compete with vanilla ones at random, so only some lots will get one. Zone more
strips if you see none after a minute or two.

## 3. What you should see

The test building is a plain box on a 2×2 lot (16 m × 16 m, set in 1 m from the lot edges):

| Level | Storeys | Height |
|---|---|---|
| L1, L2 | 3 | 9.6 m |
| L3, L4 | 4 | 12.8 m |
| L5 | 5 | 16 m |

- Red-brown brick walls, with one window per bay on the upper floors, and a flat grey gravel roof.
- **The front, facing the road, has a red door in the middle of the ground floor and a red band above it.**
  The other three sides have plain brick on the ground floor. Please check this: it tells us the
  building faces the right way.
- Clicking the building opens the normal info panel. Its name may show as a raw ID such as
  `Assets.NAME[Architecte_Test_EU_Residential_Medium_L1]`. That is expected for now.
- At night the windows stay dark. That is also expected: lit windows come later.

Please note anything that doesn't match. These are the likely failures:

| What you see | What it probably means |
|---|---|
| No building ever appears, but vanilla buildings grow | It loses the spawn lottery, or something blocks spawning (the log says which) |
| Invisible building (the lot gets built, you can click it, but there's nothing to see) | The geometry didn't load |
| Building shows but is plain white, grey, black or pink | The texture or material binding is wrong |
| Very shiny or metallic look | The texture-channel guesses are wrong |
| Red door faces away from the road | The orientation needs flipping |
| Building is shifted off its lot, or sunk into the ground | The pivot is wrong |
| Game crashes or freezes | Send `Player.log` and `Logs/Architecte.log` straight away |

## 4. Optional: level-up

Levelling up needs time and land value, often several in-game weeks. If a test building levels up, it
should turn into the **same design** one level higher. L1 → L2 looks identical, L2 → L3 gains a storey,
and L4 → L5 gains another.

The log shows each level-up as a `Level-up remap` line (see below). If an Architecte building turns into
a vanilla building when it levels up, please tell us.

## 5. Logs and screenshots

The logs are in
`~/.local/share/Steam/steamapps/compatdata/949230/pfx/drive_c/users/steamuser/AppData/LocalLow/Colossal Order/Cities Skylines II/Logs/`
(`Architecte.log`). `Player.log` is one folder up. Please send `Architecte.log` after quitting the game,
and `Player.log` if anything went wrong.

**Screenshots.** Press **F12** for a Steam screenshot (Steam shows where it saved it), or use your
desktop's screenshot tool. Please take:

1. A close-up of one test building from the road side, showing the red door.
2. The same building from behind.
3. A wider view showing several of them next to vanilla buildings, in daylight.
4. The info panel of one of them.
5. If it happens, any L3 or L5 one.

**Log lines to look for** in `Architecte.log`, in boot order:

| Line | Meaning |
|---|---|
| `[Architecte] Loading …` | The mod was loaded |
| `[Architecte] onWorldReady …` | Vanilla prefabs were loaded |
| `[Architecte] Material library (N templates): …` | The list of material templates (answers Q1) |
| `[Architecte] Zone prefabs (N): …` | Every zone, with its households, space multiplier and max height (answers Q6) |
| `[Architecte] Vanilla growable '…' surfaces=…` | The vanilla building's material setup (answers Q1 and Q4) |
| `[Architecte] Template … keywords=[…] texture properties: […]` | Whether `ENABLE_VT` is on in the template (answers Q2) |
| `[Architecte] DB: registered private database …` | The asset database is ready |
| `[Architecte] Render Architecte_Test_G1 Mesh: verts=… bounds=…` | Each of the three meshes was created |
| `[Architecte] Test building registered: …` | The test building's prefabs were added |
| `[Architecte] Registration finished in N ms` | Registration time. This must appear **before** the game's own save-loading lines in `Player.log` |
| `[Architecte] ===== Diagnostics after city load =====` | Appears about 30 frames after a city loads. It lists our prefabs with their entity, lot size, geometry size, level, households and `spawnGroup=yes` |
| `[Architecte] Architecte buildings in city: X of Y buildings (L1=… L5=…)` | Repeats every 5 real minutes |
| `[Architecte] Level-up remap: building … L1 -> L2 (game had picked '…')` | A level-up was steered to our own next level |
| Any `ERROR` or `Exception` line | Please send the log |

## 6. Questions this test answers

1. Does a building made at runtime render at all, using our own GeometryAsset and a non-VT
   SurfaceAsset on the vanilla template, saved in our private database? (Section 3: visible or
   invisible.)
2. Which template hash and name do vanilla buildings use? Does `GetMaterialHash("Default")` give the
   same hash? Is `ENABLE_VT` part of the template's keywords? (Log.)
3. Do plain float normals and tangents, without `_TANGENTSPACE_OCTO`, light correctly: shading, shadows,
   no black faces? (Screenshots 1 to 3.)
4. Are the guesses about `_MaskMap` and `_ControlMask` right: no metallic look, no odd tint?
   (Screenshots.)
5. Is the orientation right (the red door faces the road) and is the pivot right (sitting on the lot
   centre, on the ground)? (Screenshots 1 and 2.)
6. What are the residential zone names for each theme, and their `ZonePropertiesData` and max height?
   (Log.)
7. Do our L1 prefabs win lots often enough against vanilla? (Rough share in the "buildings in city"
   line.)
8. Does the level-up steering run before `BuildingConstructionSystem`, and does a building turn into
   its own next level? (`Level-up remap` lines plus what you see.)
9. Does registration finish before a save loads, including with the launcher's "Continue"?
   (Compare the log timings. If you can, also try Continue from the launcher once.)
10. How much disk does the private database use (status line), and is it wiped and rebuilt each boot
    (the `DB: wiped previous generated content` line on the second start)?
11. Does a save containing test buildings load again with the mod enabled? Do the buildings still
    render after save, quit and reload?
