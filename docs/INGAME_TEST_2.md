# In-game test 2: designs, the Architecte panel, save/reload and level-up

Test 2 covers the real feature: buildings generated from designs. Designs come from your library, which
is stored in `ModsData/Architecte/designs/*.json`, and from cities that embed them in their saves. You
can run it straight after test 1, or on its own (the test building isn't needed).

Time needed: about 30 minutes, plus optional waiting for level-ups.

## 0. Install

The lead installs it with `tools/deploy.sh --install`, after asking you, while the game is closed. This
time the UI files are included: `Architecte.mjs`, `Architecte.css` and `images/`.

## 1. Sample designs (no UI needed)

1. Start the game. At the main menu, open **Options → Architecte** and press **Add sample designs**.
   This adds four designs:

   | Design | Style | Zone | Lot |
   |---|---|---|---|
   | Brick apartments | vanilla | residential medium | 3×3 |
   | Podium mixed use | metro-podium | mixed use | 5×3 |
   | Terrace tower | metro-terrace | residential high | 6×4 |
   | Podium office | metro-podium | office high | 6×4 |

2. The **Status** line should say *"Design '…' registered in N zone(s)"*. Check that
   `ModsData/Architecte/designs/` now holds four `sample_*.json` files.
3. Pressing the button is enough to register the designs. Restarting is optional, but it is a good
   extra check that they load from disk: after a restart the Status should say *"4 design(s) registered;
   …"*.

## 2. Watch them grow

1. Load a test city, or start one on a flat map, with plenty of demand.
2. Zone along a long straight road. Zone deep enough for the lots:
   - **residential medium**, 3 cells deep;
   - **residential high**, 4 to 6 cells deep;
   - **mixed use**, 3 cells deep;
   - **office high**, 4 cells deep.

   Do each in both themes if you have them. Architecte designs compete with vanilla buildings at random,
   so zone generously.
3. What you should see:
   - Buildings drawn with Architecte's procedural textures. The facades are made of window bays, with a
     ground floor, a roof, and walkways, parking or garden on the lot.
   - The road side is the building's main front, with shopfronts or entrances on the ground floor.
   - At a distance they should switch to simpler shapes without popping badly. These are the LODs.
4. Click one of them. The info panel name may be a raw ID such as
   `…sample_vanilla_res_med_3x3_EU_Residential_Medium_L1`; that's expected. Check the household or
   worker count against the panel's **Levels** row for that level (section 3).
5. Tall designs: the terrace tower and the office reach about 85–100 m at level 5. If the zone has a
   height limit, they won't grow past it. The log says so (`exceeds zone max height`).

## 3. The Architecte panel

1. In a city, click the Architecte button at the **top left** to open the panel.
2. The **Library** should list the four samples. Select one: the panel shows its lot, layout, style and
   the level strip with height, floors, households, jobs and triangles for each level.
3. Make a new design:
   - Press **New** and pick a lot of 4×3.
   - Set Residential / Medium and the vanilla style.
   - Press **Auto layout**, then **Reseed** a few times. The cell grid should change each time.
   - Paint some cells: parking at the back, a garden on one side.
   - Check the **Warnings** section.
   - Press **Save**.

   A short pause of up to about 2 seconds is normal the first time a style's textures are made.
   **Status** then reports that the design was registered. New lots zoned for residential medium can now
   grow it straight away.
4. Edit the saved design (change the seed or the style) and **Save** again. Buildings of that design that
   are already in the city should switch to the new look within a few seconds.
   - Changing the **lot size** of a saved design only applies after a restart. The status line says so.
5. **Share:** export a share code, then import it. You get a new copy with a new ID. Save it.
6. Delete the copy. It disappears from the list. Its buildings stay until you restart.

## 4. Save and reload

1. With a few Architecte buildings in the city, save it. `Architecte.log` should show
   `Save: embedding N design(s): […]`.
2. Load the same save again. The buildings should look the same.
3. Optional check that saves carry their designs:
   - Quit the game.
   - Move one design's JSON out of `ModsData/Architecte/designs/` to somewhere safe.
   - Start the game and load the save.
   - A dialog should say the city uses design(s) you didn't have and that they were added back. The JSON
     reappears in the folder. Those buildings stay invisible until you **load the save again**; after
     that they are back.

## 5. Level-up

Levelling up takes in-game weeks of good land value. When an Architecte building levels up, it should
become the same design one level higher. Most designs have their own geometry at L1, L3 and L5, so
L2 → L3 and L4 → L5 visibly grow. Each level-up shows in the log as
`Level-up remap: building … '<design>_<zone>' L2 -> L3`. Please tell us if an Architecte building turns
into a vanilla building, or the other way round.

## 6. What to send

- `Logs/Architecte.log`, after quitting the game, and `Player.log` if anything crashed or misbehaved.
- Screenshots: each sample from the road and from behind, one close-up showing texture quality, the
  panel, and a wide view at dusk.
- Anything slow. Boot registration logs one line per design (`generate … ms, assets … ms, prefabs … ms`)
  and one per theme (`atlas … generated in … ms`).

## 7. Log lines to look for

| Line | Meaning |
|---|---|
| `Library: loaded N design(s) from …` | The JSON designs were read at start-up |
| `Zone mapping (BuildingConfig zone/density -> zones): …` | Which game zones each zone and density goes to (please check it looks sensible) |
| `TypicalMaxWorkersPerCell: commercial=… industrial/office=…` | The worker-count assumptions |
| `Theme 'vanilla': atlas 1024px generated in … ms` | Shared textures for each style |
| `Texture …: 1024x1024 format=…` | Whether the textures were compressed (a `DXT5`/`BC3` format) or left as RGBA32 |
| `Design '…' (…): N zone(s), … created; generate … ms, assets … ms, prefabs … ms` | One line per design. Indented lines below it give each zone's floors, height, households, jobs and space multiplier per level |
| `Library registration: N registered, … in … ms` | Total cost at boot |
| `UpdatePrefab …` | An edited design being applied to existing buildings |
| `Save: embedding …` / `Load: save embeds …` | Designs written into a save / read back from one |
| Any `ERROR` or `Exception` line | Please send the log |

## Questions this test answers

1. Do core-generated meshes, using the shared procedural atlas, render correctly: UVs, normals, the tile
   padding at 256 px?
2. Do the LOD chains switch at sensible distances?
3. Does each design reach the right zones in every theme (check the mapping log)? Do mixed-use and
   office designs grow?
4. Do the household and job counts in the info panel match the panel's level strip? The game reads
   `BuildingProperties` residential properties as-is, so they should match exactly.
5. Does `PrefabSystem.UpdatePrefab` safely apply an edited design to buildings already in the city?
6. Does save embedding work, including restoring a missing design from a save?
7. Are boot time and the hitch from the first use of a theme acceptable?
