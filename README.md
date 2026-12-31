# Architecte

A Cities: Skylines II code mod for designing your own buildings in the game. Pick a lot size, lay out the
building cell by cell, and Architecte generates a zoned building that grows from level 1 to level 5.

![Custom courtyard blocks at dusk](docs/screenshots/12_hero_courtyard_blocks_dusk.jpg)

## How to use

1. Open the **Zones** menu and choose the **Architecte** tab. Hover the grid and click to pick a plot size (up to
   16 × 12 cells, 128 m × 96 m).
2. Place the plot along a road. The plot editor opens by itself.
3. Paint cells (building, courtyard, garden, plaza, walkway, parking, road) or use **Auto layout**. Choose the
   zone, density, style, massing, minimum/maximum floors and parking. Styles: **Vanilla**, **Metro podium**,
   **Metro terrace**, **Brick (historic)** (old main-street brick with shopfronts; colour: red, brown, dark or
   auto), **Glass (contemporary)** (glass and concrete, podium towers), and three street-row styles:
   **Haussmann (Paris)**, **Altbau (German)** and **Georgian (London)**. Street-row styles stand on the lot sides with
   blank party walls; **Decorate sides** (left, right or both) gives a corner building a full facade on its side street.
   Under **More options**, **Colours** sets the design's own wall, trim and roof colours and the **colour variety**
   between its copies (off, subtle, varied). Single buildings can be recoloured with the game's colour panel or the
   Recolor mod.
4. Press **Build**. The building replaces the plot, starts as a construction site and levels up like any
   growable, with its own shape at each level. It is never abandoned or condemned.

Every building stands on a plot. The Architecte panel's **New building** opens the same size picker, and the
Architecte tile in a service menu (police, fire, health, electricity, education) opens it for that kind of service
building. The Education menu has one tile per level (elementary school, high school, college, university). Police,
fire and clinic designs can have **Service bay** cells beside a Road cell: the station's vehicles park there, two per
cell (fire engines need bays two cells deep), and the number of bays sets the size of the fleet (up to four times
the original building's; vehicles beyond what the building's size gives cost upkeep and workers like a garage
extension). A service building's **Floors** can be set too (Auto keeps the standard height); more floor area means
more capacity, workers and upkeep.
**Place existing** places a saved design: pick it, then place it like a plot (snapping, right-click rotates); each
copy is built right away.

Select a finished building to see its level in the info panel. **Edit design** reopens it in Architecte, and
saving updates every copy. Changing a saved design's zone (or a density that grows in other zones) rebuilds its
placed copies as construction sites of the new zone; use **Save as new** to keep them as they are. **Mixed use**
(shops on the ground floor, homes above) grows in the game's Mixed housing zones. The Architecte button at the top
left opens your design library: share codes, placing copies of saved designs and editing them. Designs are stored in
the save, so your city opens on another PC that has the mod.

Each design is one building type in the game, in the base-game zone of your city's theme (EU or North American). A
design set to **grow naturally** also gets one type per base-game zone of its kind (never region-pack or modded
zones), named with the zone, e.g. "Building 18 (EU Commercial Low)". Asset browsers such as Find It list every level
("Building 18", "Building 18 (L2)" … "(L5)"). Building types your saved cities use stay loaded
(`ModsData/Architecte/variants.txt`).

## Install

Subscribe on Paradox Mods (in game: Paradox Mods → search "Architecte") and enable it in your playset.
Settings: **Options → Architecte**:
- **Driveways and parking spaces**: Road and Parking cells become real lanes, so cars can park on the lot. A
  driveway connects to the street in front. If it doesn't reach the front row but touches the back or a side edge,
  it connects to a road behind or beside the lot instead. Without a road there, that car park stays empty.
- **Decorate lots with props**: trees, benches, lamps and rooftop units from the base game.

Both are on by default and need a game restart after a change.

## Uninstalling

A city saved without the mod keeps grey placeholder buildings where Architecte buildings stood; they come back once
the mod is enabled again. To leave a city clean:
1. Load the city and open **Options → Architecte → Remove all Architecte buildings from this city**. After a
   confirmation it bulldozes every Architecte growable, city service and plot, like the bulldozer does (residents
   and companies move out). It can't be undone, so save under another name first if you might want them back.
   Your designs stay in the library.
2. Save the city, then disable or unsubscribe the mod.

The button only works while a city is loaded.

If something goes wrong, include `Logs/Architecte.log` (in the game's user data folder) in your report.

## Building from source

Linux, .NET SDK at `~/.dotnet`, Node.js for the UI:

```
tools/deploy.sh             # build Release + stage artifacts/deploy/Architecte (touches nothing else)
tools/deploy.sh --install   # copy into the game's local Mods folder (game must be closed)
~/.dotnet/dotnet test tests/Architecte.Core.Tests
```

Developer mode (test harnesses, diagnostics, verbose log) is on only when `ModsData/Architecte/autotest.json`
or `ModsData/Architecte/dev.flag` exists when the game starts.

Publishing: [docs/PUBLISHING.md](docs/PUBLISHING.md). Design notes: `docs/`.

## Credits

- UI module structure and a few helpers adapted from [Road Builder](https://github.com/JadHajjar/RoadBuilder-CSII)
  by JadHajjar (MIT).
- [Harmony](https://github.com/pardeike/Harmony) by Andreas Pardeike (MIT), bundled as `0Harmony.dll`.

Licences: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
