# Architecte: step-by-step guide

This guide walks through designing and building your first Architecte building in Cities: Skylines II (mod version 1.2.0).
You pick a plot size, place the plot along a road, paint its cells, choose a style, and press Build. The building then
grows from level 1 to level 5 like any zoned building.

![Design a building in 5 steps](screenshots/02_how_it_works.jpg)

The screenshots were taken in game and annotated with `tools/annotate-guide.py` (see the end of this page).

## 1. Open the Architecte tab

![Zones menu and the Architecte tab](guide/01_open_architecte_tab.png)

Open the **Zones** menu in the bottom toolbar (1a) and pick the **Architecte** tab, the last one (1b). The plot size
picker opens on the left.

## 2. Pick a plot size

![The plot size picker](guide/02_pick_plot_size.png)

Hover the grid from the bottom-left corner, which is at the road, and click to pick a size (2). The bottom edge is the
front of the plot, along the road. Plots go up to 16 × 12 cells, and each cell is 8 m.

## 3. Place the plot

![Placing the plot](guide/03_place_plot.png)

The size grid stays open while you place (3a): click another size to switch. **Ctrl + scroll** makes the plot deeper
or shallower and **Alt + scroll** makes it wider or narrower, one cell per notch (3b). Click to place the plot along a
road (it snaps to the road) and right-click to rotate it (3c). The editor opens by itself once the plot is down.

## 4. Paint the layout

![The plot editor: brushes, grid and preview](guide/04_paint_layout.png)

Pick a brush (4a): building, walkway, road, parking, courtyard, garden, plaza, or auto (the eraser). Then paint the
cells (4b). Drag to paint and right-click to clear a cell. At least one building cell must touch the road row. Paint
road cells from the street to parking cells to get a car park. **Auto layout** fills the whole plot for you. The preview
on the right shows the floors, height and jobs or homes at levels 1, 3 and 5.

## 5. Style, floors and colours

![The Style dropdown](guide/05_style.png)

Choose the zone, density and **Style** (5a): Vanilla, Metro podium, Metro terrace, **Brick (historic)**,
**Glass (contemporary)**, **Haussmann (Paris)**, **Altbau (German)** or **Georgian (London)**. Brick also has a colour
choice: auto, red, brown or dark.

The three street-row styles (Haussmann, Altbau, Georgian) fill the lot from side to side with blank party walls, so
neighbouring buildings join into one terrace. For a corner lot, **Decorate sides** puts a full facade on the left, the
right or both sides (as seen from the street): windows, balconies, cornice, dormers, and shopfronts wrapping the corner
for shops. The decorated wall stands 0.65 m in from the lot edge.

![Floors](guide/06_floors.png)

**Floors** sets a range (5b). The minimum is used at level 1, the maximum at level 5, and the levels in between fall
in between. The line below shows the floors at each level.

![More options: growth and colours](guide/07_more_options_colours.png)

**More options** (5c) holds **Growth** (only where you build it, or also grow naturally in matching zones) and
**Colours** (5d). Colours sets the colour variety between copies (off, subtle or varied) and the design's wall, trim and
roof colours. Below that you see each level's numbers and any warnings.

## 6. Build

![The Build button](guide/08_press_build.png)

Press **Build** (6). The building replaces the plot.

![Construction, then the finished building](guide/09_construction_and_built.png)

It starts as a construction site like any growable, then levels up from 1 to 5 with its own shape at each level.
Architecte buildings are never abandoned or condemned.

## 7. The info panel

![Info panel of an Architecte building](guide/10_info_panel.png)

Select the building to see its level and the **Custom building · Architecte · name** line (7). **Edit design** reopens
the design in Architecte. Saving it updates every copy in the city.

## 8. Reuse a design: Place existing and the Library

![Place existing](guide/11_place_existing.png)

On the Architecte panel's **Place existing** tab (8a), click a saved design, then place copies of it like a plot
(8b). Each copy is built at once. Open the panel with the Architecte button at the top left of the screen.

![Library](guide/12_library.png)

The **Library** tab lists your designs (8c): edit, duplicate or delete them. Editing a design changes every placed copy.
**New template** makes a design to place with Place existing. A design set to **Also grow naturally** (step 5) also
gets one building type per base-game zone of its kind, so the game can grow it on zoned lots by itself.

## 9. Recolour one building (optional)

![The colour tab of the info panel](guide/13_recolor_building.png)

To change the colours of a single building, open the info panel's colour tab (9). The screenshot shows the Recolor mod.
Without Recolor, the game's own colour section shows there instead. The design's colours (step 5) apply to every copy.
This changes only the selected building.

## Regenerating the images

The raw captures come from the AutoTest harness (developer mode). Use an `autotest.json` with `"showcase": true`,
`"showcaseStory": "<design id>"` and `"storyGuide": true`. Then run:

```
tools/annotate-guide.py <folder with the *_storyNN_*.png captures>
```

This writes `docs/guide/*.png` and `docs/screenshots/02_how_it_works.jpg`. The 1.2.0 images used a library design
with `"storyStyle": "brick"`, `"storyName": "Brick Corner"`, `"storyCells"` set to an 8 × 6 layout,
`"storyOptions": "color.variety=subtle"` and floors 2–5, on the Benchmark save.
